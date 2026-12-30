using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Tanque;

/// <summary>O que cada tanque mede.</summary>
public enum Meter { Session, Week }

/// <summary>Tokens gastos. As quatro partes não se sobrepõem: Input é só a entrada que não veio do cache.</summary>
public readonly record struct Tokens(long Input, long Output, long CacheWrite, long CacheRead)
{
    public long Fresh => Input + Output;
    public long Cache => CacheWrite + CacheRead;
    public long All => Fresh + Cache;

    public static Tokens operator +(Tokens a, Tokens b) =>
        new(a.Input + b.Input, a.Output + b.Output, a.CacheWrite + b.CacheWrite, a.CacheRead + b.CacheRead);
}

/// <summary>Um gasto. Guarda só números, a hora (UTC), o nome da pasta do projeto e o modelo; nunca o texto da conversa.</summary>
public record Spend(DateTime Utc, string Project, string Model, Tokens Tokens);

/// <summary>Uma janela de limite informada pelo próprio Claude.</summary>
public record RateWindow(double UsedPercent, TimeSpan Length, DateTime ResetsUtc);

/// <summary>Limites reais, com a hora (UTC) em que foram anotados.</summary>
public record RateLimits(DateTime Utc, IReadOnlyList<RateWindow> Windows)
{
    public static readonly TimeSpan Session = TimeSpan.FromHours(5), Week = TimeSpan.FromDays(7);
}

public interface IUsageSource
{
    /// <summary>Lê só o que foi acrescentado e esquece o que tem mais de <see cref="Usage.Keep"/>.</summary>
    void Update(DateTime utcNow);

    /// <summary>Gastos sem repetição, em qualquer ordem.</summary>
    IEnumerable<Spend> Spends { get; }

    /// <summary>Limites mais recentes, ou nulo se ainda não houve leitura.</summary>
    RateLimits? Limits { get; }

    /// <summary>Algum registro não pôde ser lido agora: os gastos podem estar faltando.</summary>
    bool Partial { get; }
}

static class Usage
{
    /// <summary>Uma folga além dos 7 dias mostrados.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(8);
}

static class Env
{
    // Pelas variáveis de ambiente, para os testes poderem apontar para pastas de mentira.
    public static string Home => Environment.GetEnvironmentVariable("USERPROFILE") ?? "";
    public static string LocalAppData => Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "";
    public static string Or(string variable, params string[] fallback) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } v ? v : Path.Combine([Home, .. fallback]);
}

static class Js
{
    public static string Str(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    // Bem acima de qualquer contagem ou horário real, e longe de estourar as somas.
    const long Most = 1_000_000_000_000;

    /// <summary>Nome para mostrar na tela: um absurdo de comprido travaria a janela.</summary>
    public static string Name(string s) => s.Length <= 120 ? s : s[..119] + "…";

    public static long Num(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? Math.Clamp(n, 0, Most) : 0;

    /// <summary>Uma hora no futuro (com folga para o relógio) é registro estragado: nunca sairia dos totais.</summary>
    public static DateTime? Utc(JsonElement e, string key) =>
        DateTimeOffset.TryParse(Str(e, key), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var t) && t.UtcDateTime < DateTime.UtcNow.AddDays(1) ? t.UtcDateTime : null;
}

/// <summary>Lê um .jsonl do começo e, depois, só o que foi acrescentado.</summary>
abstract class JsonlTail(string path)
{
    const int Chunk = 1 << 20, MostHeld = 1 << 16;
    /// <summary>Nenhuma linha de verdade chega perto: acima disto, é arquivo estragado e a linha é ignorada.</summary>
    internal const int MostLine = 1 << 26;
    long _pos;
    bool _skipping;
    // Começo da última linha, que pode estar pela metade: espera o resto chegar.
    readonly MemoryStream _rest = new();

    /// <summary>Quanto de texto pode ficar na memória entre uma leitura e outra.</summary>
    internal int Held => _rest.Capacity;

    /// <summary>O arquivo encolheu: será relido do começo.</summary>
    protected abstract void Reset();
    /// <summary>O conteúdo só vale durante a chamada.</summary>
    protected abstract void Line(ReadOnlyMemory<byte> line);

    public void Update()
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
        if (fs.Length < _pos)
        {
            _pos = 0;
            _skipping = false;
            _rest.SetLength(0);
            Reset();
        }
        fs.Position = _pos;
        // Em pedaços: a primeira leitura pode ter centenas de megabytes.
        var buffer = new byte[Math.Min(Chunk, fs.Length - _pos)];
        while (fs.Length > _pos)
        {
            int n = fs.Read(buffer, 0, (int)Math.Min(buffer.Length, fs.Length - _pos));
            if (n == 0) return;
            _pos += n;
            Split(buffer.AsMemory(0, n));
        }
    }

    void Split(ReadOnlyMemory<byte> data)
    {
        for (int nl; (nl = data.Span.IndexOf((byte)'\n')) >= 0; data = data[(nl + 1)..])
        {
            if (_skipping) { _skipping = false; continue; }
            var line = data[..nl];
            if (_rest.Length > 0)
            {
                _rest.Write(line.Span);
                line = _rest.GetBuffer().AsMemory(0, (int)_rest.Length);
            }
            // Uma linha estranha não pode esconder o resto do registro.
            try { Line(line); }
            catch (Exception e) when (e is not OutOfMemoryException) { Trace.WriteLine(e.GetType().Name); }
            finally { Forget(); }
        }
        if (_skipping) return;
        if (_rest.Length + data.Length > MostLine) { _skipping = true; Forget(); }
        else _rest.Write(data.Span);
    }

    /// <summary>Uma linha enorme é conversa: não fica guardada depois de lida.</summary>
    void Forget()
    {
        _rest.SetLength(0);
        if (_rest.Capacity > MostHeld) _rest.Capacity = 0;
    }
}
