using System.Diagnostics;

namespace Tanque.Tests;

/// <summary>As porcentagens que a status line do Claude Code anota no terminal.</summary>
public class ClaudeLimitsTests
{
    static readonly DateTime Now = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);
    const string Folder = ".claude/tanque", File = Folder + "/limites.json";
    const string Good = """{"utc":"2026-03-10T14:59:00Z","five_hour":{"used_percentage":23,"resets_at":1773165600},"seven_day":{"used_percentage":20.5,"resets_at":1773338400}}""";

    public ClaudeLimitsTests() => Sandbox.Clean(Folder);

    static RateLimits? Read(string json)
    {
        Sandbox.Write(File, json);
        var c = new ClaudeUsage();
        c.Update(Now);
        return c.Limits;
    }

    [Fact]
    public void ReadsBothWindows()
    {
        var l = Read(Good)!;
        Assert.Equal(Now.AddMinutes(-1), l.Utc);
        Assert.Equal([new(23, TimeSpan.FromHours(5), Now.AddHours(3)), new(20.5, TimeSpan.FromDays(7), Now.AddDays(2).AddHours(3))], l.Windows);
    }

    [Fact]
    public void OneMissingWindow_KeepsTheOther() =>
        Assert.Equal(20, Assert.Single(Read("""{"utc":"2026-03-10T14:59:00Z","five_hour":null,"seven_day":{"used_percentage":20,"resets_at":1773338400}}""")!.Windows).UsedPercent);

    [Fact]
    public void WithoutTheFile_ThereIsNoLimit()
    {
        var c = new ClaudeUsage();
        c.Update(Now);
        Assert.Null(c.Limits);
    }

    [Theory]
    [InlineData("{\"utc\":\"\\uD800\"}")]
    [InlineData(""), InlineData("{"), InlineData("[]"), InlineData("null"), InlineData("{\"utc\":\"2026-03-10T14:59:00Z\",\"five_hour\":7}")]
    [InlineData("{\"utc\":\"2026-03-10T14:59:00Z\",\"five_hour\":{\"used_percentage\":\"x\",\"resets_at\":1773165600}}")]
    [InlineData("{\"utc\":\"2026-03-10T14:59:00Z\",\"five_hour\":{\"used_percentage\":20}}")]
    [InlineData("{\"utc\":\"2026-03-10T14:59:00Z\",\"five_hour\":{\"used_percentage\":20,\"resets_at\":99999999999999999}}")]
    public void Nonsense_IsNotALimit(string json) => Assert.Null(Read(json));

    [Fact]
    public void BusyFile_KeepsTheLastReading()
    {
        var path = Sandbox.Write(File, Good);
        var c = new ClaudeUsage();
        c.Update(Now);
        using var busy = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        c.Update(Now.AddSeconds(5));
        Assert.Equal(23, c.Limits!.Windows[0].UsedPercent);
    }

    // ---- Nível

    static Spend At(DateTime utc) => new(utc, "p", "m", new Tokens(0, 10, 0, 0));

    [Fact]
    public void Gauge_AfterRenewing_IsFull_OnlyIfNothingWasSpentSince()
    {
        var l = Read(Good);
        var later = Now.AddHours(4);
        Assert.Equal((1, null), (Gauge.Of([At(Now)], l, Meter.Session, later).Level, Gauge.Of([], l, Meter.Session, later).ResetsUtc));
        // Gastou depois de renovar, sem leitura nova: a sessão é desconhecida, não cheia. A semana segue valendo.
        Assert.Null(Gauge.Of([At(later)], l, Meter.Session, later).Level);
        Assert.Equal(0.795, Gauge.Of([At(later)], l, Meter.Week, later).Level!.Value, 6);
    }

    // ---- O script da status line

    static string Script(string input)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!System.IO.File.Exists(Path.Combine(root!.FullName, "scripts", "limites.js"))) root = root.Parent;
        var copy = Path.Combine(Sandbox.Home, Folder, "limites.js");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        System.IO.File.Copy(Path.Combine(root.FullName, "scripts", "limites.js"), copy, true);
        using var p = Process.Start(new ProcessStartInfo("node", $"\"{copy}\"")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        })!;
        p.StandardInput.Write(input);
        p.StandardInput.Close();
        var said = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return said.Trim();
    }

    static string Input(int five, long resets) =>
        """{"cwd":"C:\\segredo","session_id":"abc","rate_limits":{"five_hour":{"used_percentage":FIVE,"resets_at":RESETS}}}"""
            .Replace("FIVE", $"{five}").Replace("RESETS", $"{resets}");
    static string Saved => System.IO.File.ReadAllText(Path.Combine(Sandbox.Home, File));

    [Fact]
    public void Script_SavesOnlyTheNumbers()
    {
        Assert.Equal("sessão 77%", Script(Input(23, 4000000000)));
        Assert.DoesNotContain("segredo", Saved);
        Assert.DoesNotContain("abc", Saved);
    }

    [Fact]
    public void Script_DoesNotShowAWindowThatAlreadyRenewed_AndSaysWhenItCannotSave()
    {
        Assert.Equal("Tanque", Script(Input(23, 2000)));
        Sandbox.Clean(Folder);
        Directory.CreateDirectory(Path.Combine(Sandbox.Home, File)); // uma pasta no lugar do arquivo
        Assert.Equal("sessão 77% (Tanque: não salvou)", Script(Input(23, 4000000000)));
    }

    [Fact]
    public void Script_StaleOrEmptyTerminal_DoesNotUndoANewerReading()
    {
        Script(Input(23, 2000));
        var before = Saved;
        Script("{}"); // recém-aberto, ainda sem resposta
        Script("lixo");
        Script(Input(20, 2000)); // outra janela aberta, com o número antigo
        Script(Input(99, 1000)); // da sessão anterior
        Assert.Equal(before, Saved);
        Script(Input(2, 3000)); // renovou
        Assert.Contains("\"used_percentage\":2,", Saved);
    }
}
