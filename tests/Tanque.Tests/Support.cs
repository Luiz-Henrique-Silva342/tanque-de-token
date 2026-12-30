using System.Runtime.CompilerServices;
using System.Text.Json;

// Os leitores usam variáveis de ambiente do processo; em paralelo, um teste atrapalharia o outro.
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Tanque.Tests;

static class Sandbox
{
    public static readonly string Home = Path.Combine(Path.GetTempPath(), "tanque-testes-" + Environment.ProcessId);

    [ModuleInitializer]
    internal static void Init()
    {
        // Antes de qualquer teste: nada aqui pode ler ou gravar os dados reais da pessoa.
        Environment.SetEnvironmentVariable("USERPROFILE", Home);
        Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(Home, "local"));
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", null);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(Home, true); } catch (IOException) { } };
    }

    /// <summary>Apaga uma pasta da casa de mentira, para um teste não herdar os arquivos do outro.</summary>
    public static void Clean(string folder)
    {
        var d = Path.Combine(Home, folder);
        if (Directory.Exists(d)) Directory.Delete(d, true);
    }

    public static string Json(object line) => line as string ?? JsonSerializer.Serialize(line);

    public static string Write(string path, params object[] lines)
    {
        var full = Path.Combine(Home, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, string.Concat(lines.Select(l => Json(l) + "\n")));
        return full;
    }

    public static string Iso(DateTime utc) => utc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
}
