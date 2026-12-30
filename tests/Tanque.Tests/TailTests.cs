using static Tanque.Tests.Sandbox;

namespace Tanque.Tests;

public class TailTests
{
    sealed class Tail(string path) : JsonlTail(path)
    {
        public readonly List<string> Lines = [];
        public int Memory => Held;
        protected override void Reset() => Lines.Clear();
        protected override void Line(ReadOnlyMemory<byte> line)
        {
            var s = System.Text.Encoding.UTF8.GetString(line.Span);
            if (s == "ruim") throw new ArgumentOutOfRangeException(nameof(line));
            Lines.Add(s.Length > 20 ? s.Length.ToString() : s);
        }
    }

    [Fact]
    public void Tail_UnexpectedError_LosesOnlyThatLine()
    {
        var t = new Tail(Write("cauda.jsonl", "a", "ruim", "b", "c"));
        t.Update();
        Assert.Equal(["a", "b", "c"], t.Lines);
    }

    [Fact]
    public void Tail_LongLinesAcrossChunks_ArriveWhole()
    {
        var file = Write("longa.jsonl", "a", new string('x', 5_000_000), "b", new string('y', 1 << 20));
        File.AppendAllText(file, "meia");
        var t = new Tail(file);
        t.Update();
        File.AppendAllText(file, " linha\n");
        t.Update();
        Assert.Equal(["a", "5000000", "b", "1048576", "meia linha"], t.Lines);
    }

    [Fact]
    public void Tail_DoesNotKeepLongConversationLinesInMemory()
    {
        var t = new Tail(Write("memoria.jsonl", new string('x', 3_000_000), "b"));
        t.Update();
        Assert.Equal(["3000000", "b"], t.Lines);
        Assert.InRange(t.Memory, 0, 1 << 16);
    }

    [Fact]
    public void Tail_EndlessLine_IsSkipped_AndReadingGoesOnAfterIt()
    {
        var file = Write("semfim.jsonl", "a");
        using (var fs = new FileStream(file, FileMode.Append)) fs.Write(new byte[JsonlTail.MostLine + 10]);
        var t = new Tail(file);
        t.Update();
        Assert.InRange(t.Memory, 0, 1 << 16);
        File.AppendAllText(file, "fim da gigante\nb\n");
        t.Update();
        Assert.Equal(["a", "b"], t.Lines);
    }

    [Fact]
    public void Startup_TurnsOnAndOff_AndClearsTheTaskManagerBlock()
    {
        var name = @"Software\TanqueTestes-" + Environment.ProcessId;
        using var root = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(name);
        try
        {
            var s = new Startup(root, @"C:\com espaço\Tanque.exe");
            Assert.False(s.Enabled);
            s.Enabled = true;
            Assert.True(s.Enabled);
            using (var run = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) Assert.Equal("\"C:\\com espaço\\Tanque.exe\"", run!.GetValue("Tanque"));
            using (var no = root.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run")) no.SetValue("Tanque", new byte[] { 3, 0 });
            Assert.False(s.Enabled);
            s.Enabled = true;
            Assert.True(s.Enabled);
            s.Enabled = false;
            Assert.False(s.Enabled);
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(name); }
    }
}
