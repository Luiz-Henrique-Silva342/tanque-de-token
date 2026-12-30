using static Tanque.Tests.Sandbox;

namespace Tanque.Tests;

public class ClaudeUsageTests
{
    static readonly DateTime Now = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);

    public ClaudeUsageTests() => Clean(".claude");

    static object Msg(string id, DateTime at, long input = 1, long output = 10, long write = 100, long read = 1000,
        string model = "claude-opus", string cwd = @"C:\dev\loja") => new
        {
            type = "assistant",
            timestamp = Iso(at),
            cwd,
            message = new
            {
                id,
                model,
                content = "segredo da conversa",
                usage = new { input_tokens = input, output_tokens = output, cache_creation_input_tokens = write, cache_read_input_tokens = read },
            },
        };

    static ClaudeUsage Read()
    {
        var c = new ClaudeUsage();
        c.Update(Now);
        return c;
    }

    static Tokens Sum(ClaudeUsage c) => c.Spends.Aggregate(new Tokens(), (a, s) => a + s.Tokens);

    [Fact]
    public void Claude_SumsTheFourParts()
    {
        Write(".claude/projects/p/a.jsonl", Msg("m1", Now), Msg("m2", Now));
        Assert.Equal(new Tokens(2, 20, 200, 2000), Sum(Read()));
    }

    [Fact]
    public void Claude_RepeatedMessageId_CountsOnce_EvenAcrossFiles()
    {
        Write(".claude/projects/p/a.jsonl", Msg("m1", Now), Msg("m1", Now), Msg("m1", Now));
        Write(".claude/projects/p/retomada.jsonl", Msg("m1", Now), Msg("m2", Now));
        Assert.Equal(new Tokens(2, 20, 200, 2000), Sum(Read()));
    }

    [Fact]
    public void Claude_RepeatedMessageId_KeepsTheMostCompleteCount()
    {
        Write(".claude/projects/p/a.jsonl", Msg("m1", Now, output: 3), Msg("m1", Now, output: 50), Msg("m1", Now, output: 7));
        Assert.Equal(50, Sum(Read()).Output);
    }

    [Fact]
    public void Claude_IncludesSubagents_InTheSameProject()
    {
        Write(".claude/projects/C--dev-loja/s1.jsonl", Msg("m1", Now));
        Write(".claude/projects/C--dev-loja/s1/subagents/agent-1.jsonl", Msg("m2", Now, model: "claude-haiku", cwd: @"C:\dev\loja\src\css"));
        var c = Read();
        Assert.Equal(20, Sum(c).Output);
        Assert.Equal(["loja"], c.Spends.Select(s => s.Project).Distinct());
        Assert.Equal(["claude-haiku", "claude-opus"], c.Spends.Select(s => s.Model).Order());
    }

    [Theory]
    [InlineData("C--Users-Ana-Meu-projeto-novo", @"C:\Users\Ana\Meu projeto novo\src", "Meu projeto novo")]
    [InlineData("C--Users-Ana-Meu-projeto-novo", @"C:\Users\Ana\Meu projeto novo", "Meu projeto novo")]
    [InlineData("outra-coisa", @"C:\dev\loja\", "loja")]
    [InlineData("outra-coisa", "", "outra-coisa")]
    [InlineData("C--", @"C:\", "C:")]
    public void Claude_ProjectName_IsTheFolderWhereTheSessionStarted(string dir, string cwd, string expected) =>
        Assert.Equal(expected, ClaudeUsage.ProjectName(dir, cwd));

    [Fact]
    public void Claude_WaitsForHalfWrittenLine()
    {
        var line = Json(Msg("m1", Now));
        var file = Write(".claude/projects/p/a.jsonl");
        var c = Read();
        File.AppendAllText(file, line[..^30]);
        c.Update(Now);
        Assert.Empty(c.Spends);
        File.AppendAllText(file, line[^30..] + "\n");
        c.Update(Now);
        Assert.Equal(10, Sum(c).Output);
    }

    [Fact]
    public void Claude_ReadsWhatIsAppended_WhileTheWriterKeepsTheFileOpen()
    {
        var file = Write(".claude/projects/p/a.jsonl", Msg("m1", Now));
        using var fs = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        using var w = new StreamWriter(fs) { AutoFlush = true };
        var c = Read();
        w.Write(Json(Msg("m2", Now)) + "\n");
        c.Update(Now);
        Assert.Equal(20, Sum(c).Output);
    }

    [Fact]
    public void Claude_TruncatedFile_IsReadAgain_WithoutCountingTwice()
    {
        var file = Write(".claude/projects/p/a.jsonl", Msg("m1", Now), Msg("m2", Now));
        var c = Read();
        File.WriteAllText(file, Json(Msg("m1", Now)) + "\n");
        c.Update(Now);
        File.AppendAllText(file, Json(Msg("m3", Now)) + "\n");
        c.Update(Now);
        Assert.Equal(30, Sum(c).Output);
    }

    [Fact]
    public void Claude_BrokenLines_DoNotHideTheOthers()
    {
        Write(".claude/projects/p/a.jsonl", "", "null", "[\"usage\"]", "{\"usage\":", "{\"type\":\"assistant\",\"message\":{\"usage\":3}}",
            "{\"message\":{\"id\":\"x\",\"usage\":{\"output_tokens\":\"muitos\"}}}", Msg("m1", Now));
        Assert.Equal(10, Sum(Read()).Output);
    }

    [Fact]
    public void Claude_LineBiggerThanOneChunk_IsRead()
    {
        Write(".claude/projects/p/a.jsonl", new { type = "user", texto = new string('x', 3_000_000) }, Msg("m1", Now));
        Assert.Equal(10, Sum(Read()).Output);
    }

    [Fact]
    public void Claude_ForgetsOldSpends()
    {
        Write(".claude/projects/p/a.jsonl", Msg("velha", Now.AddDays(-9)), Msg("m1", Now.AddDays(-7)));
        var c = Read();
        Assert.Equal(10, Sum(c).Output);
        c.Update(Now.AddDays(2));
        Assert.Empty(c.Spends);
    }

    [Fact]
    public void Claude_LockedFile_DoesNotHideTheOthers()
    {
        var locked = Write(".claude/projects/p/a.jsonl", Msg("m1", Now));
        Write(".claude/projects/p/b.jsonl", Msg("m2", Now));
        using var fs = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);
        var c = Read();
        Assert.Equal((10, true), (Sum(c).Output, c.Partial));
        fs.Dispose();
        c.Update(Now);
        Assert.Equal((20, false), (Sum(c).Output, c.Partial));
    }

    [Fact]
    public void Claude_NothingInstalled_IsEmpty() => Assert.Empty(Read().Spends);

    // ---- Registros estragados ou plantados

    [Fact]
    public void Claude_AbsurdNumbers_DoNotOverflowTheTotals()
    {
        Write(".claude/projects/p/a.jsonl", Msg("m1", Now, long.MaxValue, long.MaxValue, long.MaxValue, long.MaxValue), Msg("m2", Now, long.MaxValue));
        var spends = Read().Spends.ToList();
        Assert.True(Totals.Of(spends, Now, TimeZoneInfo.Utc).SevenDays.All > 0);
    }

    [Fact]
    public void Claude_HugeNames_AreCut()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Write(".claude/projects/p/a.jsonl", Msg("m1", Now, model: new string('m', 500_000), cwd: string.Concat(Enumerable.Repeat(@"a\", 200_000)) + new string('b', 5000)));
        var s = Assert.Single(Read().Spends);
        Assert.InRange(s.Project.Length, 1, 120);
        Assert.InRange(s.Model.Length, 1, 120);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 5);
    }

    [Fact]
    public void Claude_LineFromTheFuture_IsIgnored()
    {
        Write(".claude/projects/p/a.jsonl", Msg("m1", DateTime.UtcNow.AddYears(500)), Msg("m2", Now));
        Assert.Single(Read().Spends);
    }

    [Fact]
    public async Task Claude_FolderLinkThatLoops_StillEnds()
    {
        var file = Write(".claude/projects/p/a.jsonl", Msg("m1", Now));
        var link = Path.Combine(Path.GetDirectoryName(file)!, "volta");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{Path.GetDirectoryName(file)}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!) p.WaitForExit();
        Assert.True(Directory.Exists(link));
        try
        {
            var c = new ClaudeUsage();
            await Task.Run(() => c.Update(Now)).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Single(c.Spends);
            Assert.InRange(c.Files, 1, 8);
        }
        finally { Directory.Delete(link); } // só o link, não o destino
    }

    [Fact]
    public void Claude_ClockTurnedBack_StillChecksEveryLog()
    {
        var at = DateTime.UtcNow;
        var file = Write(".claude/projects/p/a.jsonl", Msg("m1", at));
        var c = new ClaudeUsage();
        c.Update(at.AddHours(10));
        using var busy = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        c.Update(at.AddHours(2));
        Assert.True(c.Partial); // preso: prova que tentou abrir
    }

    [Fact]
    public void Claude_IdleLog_IsNotOpenedAgain_UntilItChanges()
    {
        var at = DateTime.UtcNow;
        var file = Write(".claude/projects/p/a.jsonl", Msg("m1", at));
        var c = new ClaudeUsage();
        c.Update(at.AddHours(2));
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            c.Update(at.AddHours(2).AddSeconds(5));
            Assert.False(c.Partial); // preso, e mesmo assim nem tentou abrir
        }
        File.AppendAllText(file, Json(Msg("m2", at)) + "\n");
        c.Update(at.AddHours(2).AddSeconds(10));
        Assert.Equal(2, c.Spends.Count());
    }
}
