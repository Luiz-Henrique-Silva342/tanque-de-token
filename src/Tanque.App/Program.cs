using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Tanque;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // Modos de verificação: --totais escreve os números; --foto arquivo.png desenha exemplos sem abrir janela.
        if (args.Contains("--totais")) { PrintTotals(); return; }
        int photo = Array.IndexOf(args, "--foto");
        if (photo >= 0 && photo + 1 < args.Length) { Photo(args[photo + 1]); return; }

        bool demo = args.Contains("--demo");
        using var mutex = new Mutex(true, "TanqueDeTokens" + (demo ? "Demo" : ""), out bool first);
        if (!first) return;
        // Uma janela deste tamanho não precisa da placa de vídeo, que custaria memória e tempo.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var window = new TankWindow(demo);
        // O instalador usa este sinal para fechar o programa antes de atualizar.
        using var exit = new EventWaitHandle(false, EventResetMode.AutoReset, demo ? null : @"Local\Tanque.Exit");
        ThreadPool.RegisterWaitForSingleObject(exit, (_, _) => window.Dispatcher.BeginInvoke(window.Close), null, Timeout.Infinite, true);
        if (args.Contains("--config")) window.ContentRendered += (_, _) => window.OpenSettings();
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, e) => { e.Handled = true; Report(e.Exception); };
        app.Run(window);
    }

    static bool _reported;

    /// <summary>Um erro inesperado não some com o tanque. Avisa uma vez e anota só o tipo e o lugar, sem dados.</summary>
    static void Report(Exception error)
    {
        if (_reported) return;
        _reported = true;
        var file = Path.Combine(Env.LocalAppData, "Tanque", "erro.txt");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, $"{DateTime.Now:s} {error.GetType().FullName}\n{error.StackTrace}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        MessageBox.Show($"O Tanque teve um erro e pode mostrar números antigos. Feche e abra de novo.\n\nDetalhes em {file}", "Tanque", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    static void PrintTotals()
    {
        // Um programa de janela não tem console próprio; assim os acentos saem certos quando redirecionado.
        using var o = new StreamWriter(Console.OpenStandardOutput());
        var now = DateTime.UtcNow;
        var source = new ClaudeUsage();
        source.Update(now);
        var spends = source.Spends.ToList();
        var t = Totals.Of(spends, now, TimeZoneInfo.Local);
        foreach (var meter in Enum.GetValues<Meter>())
        {
            var v = new TankView(meter, Gauge.Of(spends, source.Limits, meter, now), t, spends);
            o.WriteLine($"{v.Name}: {v.Percent}");
        }
        foreach (var (name, x) in new[] { ("hoje", t.Today), ("5 h", t.FiveHours), ("7 dias", t.SevenDays) })
            o.WriteLine($"  {name}: entrada {x.Input}, saída {x.Output}, cache gravado {x.CacheWrite}, cache lido {x.CacheRead}, total {x.All}");
    }

    static void Photo(string file)
    {
        var now = DateTime.UtcNow;
        TankView View(Meter meter, double? level, double hours = 0, bool loading = false) =>
            new(meter, new(level, hours > 0 ? now.AddHours(hours) : null, now), new(default, default, default), [], loading);
        TankView[] views =
        [
            View(Meter.Session, 0.65, 2), View(Meter.Week, 0.79, 50), View(Meter.Session, 0.38, 1), View(Meter.Week, 0.12, 50),
            View(Meter.Session, 0.03, 1), View(Meter.Session, 1), View(Meter.Session, null), View(Meter.Week, null, loading: true),
        ];
        var c = TankArt.Canvas(views.Length);
        TankArt.Draw(c, views, 0.2);
        var bmp = BitmapSource.Create(c.W, c.H, 96, 96, PixelFormats.Bgra32, null, c.Px, c.W * 4);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(new TransformedBitmap(bmp, new ScaleTransform(4, 4))));
        using var fs = File.Create(file);
        png.Save(fs);
    }
}
