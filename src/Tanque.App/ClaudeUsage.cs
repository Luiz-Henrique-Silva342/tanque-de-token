using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Tanque;

/// <summary>Soma (somente leitura) o que o Claude Code anotou em message.usage, com os subagentes.</summary>
public sealed class ClaudeUsage : IUsageSource
{
    static readonly TimeSpan Recent = TimeSpan.FromHours(1), SweepEvery = TimeSpan.FromMinutes(5);

    readonly string _root = Path.Combine(Env.Or("CLAUDE_CONFIG_DIR", ".claude"), "projects");
    // Fora de "projects": quem escreve é a status line do terminal (scripts/limites.js).
    readonly string _limits = Path.Combine(Env.Or("CLAUDE_CONFIG_DIR", ".claude"), "tanque", "limites.json");
    readonly Dictionary<string, Log> _logs = new();

    // Uma resposta vira várias linhas com o mesmo id, e retomar uma conversa copia as antigas para outro arquivo.
    readonly Dictionary<string, Spend> _byMessage = new();
    DateTime _oldest, _swept;

    public IEnumerable<Spend> Spends => _byMessage.Values;

    /// <summary>Os registros não trazem o limite do plano: vem do que o Claude Code mostrou no terminal.</summary>
    public RateLimits? Limits { get; private set; }

    public bool Partial { get; private set; }
    internal int Files => _logs.Count;

    public void Update(DateTime utcNow)
    {
        Partial = false;
        _oldest = utcNow - Usage.Keep;
        foreach (var old in _byMessage.Where(m => m.Value.Utc < _oldest).Select(m => m.Key).ToList()) _byMessage.Remove(old);
        // Preso neste instante: fica a leitura anterior.
        try { Limits = File.Exists(_limits) ? ParseLimits(File.ReadAllBytes(_limits)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine(e.GetType().Name); }
        if (!Directory.Exists(_root)) return;

        // Sem sinal: se o relógio do Windows voltar, não espera a hora alcançar.
        bool sweep = (utcNow - _swept).Duration() >= SweepEvery;
        if (sweep) _swept = utcNow;
        var used = new HashSet<string>();
        foreach (var dir in new DirectoryInfo(_root).EnumerateDirectories())
            foreach (var file in FilesIn(dir))
            {
                if (file.LastWriteTimeUtc < _oldest) continue;
                used.Add(file.FullName);
                if (!_logs.TryGetValue(file.FullName, out var log)) _logs[file.FullName] = log = new Log(this, file.FullName, dir.Name);
                // Parado e igual na listagem: nem abre. A listagem pode atrasar, então de vez em quando confere todos.
                var listed = (file.Length, file.LastWriteTimeUtc);
                if (listed == log.Listed && !sweep && utcNow - file.LastWriteTimeUtc > Recent) continue;
                // Um arquivo pode estar preso ou ter sumido neste instante: tenta de novo no próximo ciclo.
                try { log.Update(); log.Listed = listed; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Partial = true; Trace.WriteLine(e.GetType().Name); }
            }
        if (!Partial) foreach (var gone in _logs.Keys.Where(k => !used.Contains(k)).ToList()) _logs.Remove(gone);
    }

    // Com fundo: um link de pasta que aponta para cima daria voltas sem fim.
    static readonly EnumerationOptions Everywhere = new() { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true };

    /// <summary>Um projeto que não abre não esconde os outros.</summary>
    List<FileInfo> FilesIn(DirectoryInfo dir)
    {
        try { return [.. dir.EnumerateFiles("*.jsonl", Everywhere)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Partial = true; Trace.WriteLine(e.GetType().Name); return []; }
    }

    static RateLimits? ParseLimits(byte[] json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var e = doc.RootElement;
            if (Js.Utc(e, "utc") is not { } utc) return null;
            RateWindow[] windows = [.. Window(e, "five_hour", RateLimits.Session), .. Window(e, "seven_day", RateLimits.Week)];
            return windows.Length > 0 ? new(utc, windows) : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    static IEnumerable<RateWindow> Window(JsonElement e, string key, TimeSpan length)
    {
        const long year2100 = 4_102_444_800;
        if (!e.TryGetProperty(key, out var w) || w.ValueKind != JsonValueKind.Object) yield break;
        if (!w.TryGetProperty("used_percentage", out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetDouble(out var used)) yield break;
        if (Js.Num(w, "resets_at") is > 0 and < year2100 and var at) yield return new(used, length, DateTimeOffset.FromUnixTimeSeconds(at).UtcDateTime);
    }

    void Add(string id, Spend s)
    {
        if (s.Utc < _oldest) return;
        if (_byMessage.TryGetValue(id, out var had))
        {
            // Cópias parciais da mesma resposta: vale a contagem mais completa.
            var (a, b) = (had.Tokens, s.Tokens);
            s = had with
            {
                Tokens = new(Math.Max(a.Input, b.Input), Math.Max(a.Output, b.Output),
                    Math.Max(a.CacheWrite, b.CacheWrite), Math.Max(a.CacheRead, b.CacheRead)),
            };
        }
        _byMessage[id] = s;
    }

    /// <summary>
    /// O agente troca de pasta durante o trabalho, mas o registro fica na pasta onde a sessão começou,
    /// com o caminho dela no nome (C:\dev\loja vira C--dev-loja). Sobe do caminho atual até achar essa.
    /// </summary>
    internal static string ProjectName(string dir, string cwd)
    {
        cwd = cwd.TrimEnd('\\', '/');
        if (cwd.Length > 1024) return Last(cwd);
        for (var p = cwd; !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
            if (Encode(p).Equals(dir, StringComparison.OrdinalIgnoreCase)) return Last(p);
        return cwd == "" ? dir : Last(cwd);
    }

    static string Last(string path) => Path.GetFileName(path.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : path.TrimEnd('\\', '/');

    static string Encode(string path)
    {
        var s = new StringBuilder(path.Length);
        foreach (var c in path) s.Append(char.IsAsciiLetterOrDigit(c) ? c : '-');
        return s.ToString();
    }

    sealed class Log(ClaudeUsage owner, string path, string dir) : JsonlTail(path)
    {
        public (long, DateTime) Listed;
        string _cwd = "?", _project = "";

        // As mensagens já contadas ficam: o gasto aconteceu, e o id impede de contar de novo.
        protected override void Reset() { }

        protected override void Line(ReadOnlyMemory<byte> line)
        {
            // Filtro barato: a maioria das linhas não interessa.
            if (line.Span.IndexOf("\"usage\""u8) < 0) return;
            using var doc = JsonDocument.Parse(line);
            var e = doc.RootElement;
            if (Js.Str(e, "type") != "assistant" || Js.Utc(e, "timestamp") is not { } at) return;
            if (!e.TryGetProperty("message", out var m) || m.ValueKind != JsonValueKind.Object
                || !m.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) return;
            var id = Js.Str(m, "id");
            if (id == "") id = Js.Str(e, "uuid");
            var tokens = new Tokens(Js.Num(u, "input_tokens"), Js.Num(u, "output_tokens"),
                Js.Num(u, "cache_creation_input_tokens"), Js.Num(u, "cache_read_input_tokens"));
            if (id == "" || tokens.All == 0) return; // avisos de erro do próprio programa vêm zerados

            var cwd = Js.Str(e, "cwd");
            if (cwd != _cwd) (_cwd, _project) = (cwd, Js.Name(ProjectName(dir, cwd)));
            owner.Add(id, new(at, _project, Js.Str(m, "model") is { Length: > 0 } model ? Js.Name(model) : "?", tokens));
        }
    }
}
