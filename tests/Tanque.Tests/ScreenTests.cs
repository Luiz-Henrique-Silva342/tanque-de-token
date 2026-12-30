using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Tanque.Tests;

/// <summary>As telas, montadas sem aparecer na tela de quem roda os testes.</summary>
public class ScreenTests
{
    static readonly DateTime Now = DateTime.UtcNow;

    /// <summary>O WPF só funciona em uma thread STA.</summary>
    static void Sta(Action test)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    static void PumpUntil(Func<bool> done)
    {
        var frame = new DispatcherFrame();
        var limit = DateTime.UtcNow.AddSeconds(10);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) => { if (done() || DateTime.UtcNow > limit) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Assert.True(done());
    }

    static IEnumerable<T> All<T>(object root) where T : DependencyObject =>
        LogicalTreeHelper.GetChildren((DependencyObject)root).OfType<DependencyObject>().SelectMany(c => All<T>(c)).Concat(root is T t ? [t] : []);

    static string Words(object root) => string.Join("\n", All<TextBlock>(root).Select(t => t.Text));

    static TankView View(double? level, Meter meter = Meter.Session, bool loading = false, bool partial = false, params Spend[] spends) =>
        new(meter, new(level, level == null ? null : Now.AddHours(2), Now), Totals.Of(spends, Now, TimeZoneInfo.Local), spends, loading, partial);

    static Spend Spent(string project, string model, long output, double hoursAgo = 0) => new(Now.AddHours(-hoursAgo), project, model, new(0, output, 0, 0));

    // ---- Desenho

    static uint[] Paint(double t, params TankView[] views)
    {
        var c = TankArt.Canvas(views.Length);
        TankArt.Draw(c, views, t);
        return c.Px;
    }

    [Theory]
    [InlineData(0.9, 0xFF4CC46A), InlineData(0.3, 0xFFF2C230), InlineData(0.1, 0xFFE8433F)]
    public void Art_FuelHasTheColorOfTheZone(double level, uint color) => Assert.Contains(color, Paint(0, View(level)));

    [Fact]
    public void Art_OnlyTheRedTankBlinks()
    {
        const uint red = 0xFFE8433F, darkRed = 0xFF9C2230;
        int Count(double t, uint c) => Paint(t, View(0.15)).Count(p => p == c);
        Assert.True(Count(0, red) > Count(0.5, red));
        Assert.True(Count(0.5, darkRed) > Count(0, darkRed));
        Assert.DoesNotContain(0xFF2B8A4Bu, Paint(0.5, View(0.1)));
    }

    [Fact]
    public void Art_HigherLevel_HasMoreFuel()
    {
        int Green(double level) => Paint(0, View(level)).Count(p => p == 0xFF4CC46A);
        Assert.True(Green(1) > Green(0.75) && Green(0.75) > Green(0.51));
    }

    [Fact]
    public void Art_DrawsEveryState_WithoutLeavingTheCanvas()
    {
        foreach (var level in (double?[])[null, 0, 0.001, 0.05, 0.2, 0.5, 0.999, 1])
            for (double t = 0; t < 3; t += 0.25)
                Assert.Equal((TankArt.TankW * 2 + 2) * TankArt.H, Paint(t, View(level), View(level, Meter.Week, loading: level == null)).Length);
    }

    [Fact]
    public void Percent_RoundsDown()
    {
        Assert.Equal(("19%", "20%", "100%", "?"), (View(0.199).Percent, View(0.2).Percent, View(1).Percent, View(null).Percent));
        for (int used = 0; used <= 100; used++) Assert.Equal($"{100 - used}%", View((100 - (double)used) / 100).Percent);
    }

    // ---- Demonstração

    [Fact]
    public void Demo_DrainsAndRefuels()
    {
        double seconds = 0;
        var demo = new DemoUsage(() => seconds);
        double Level() { demo.Update(Now); return Gauge.Of(demo.Spends, demo.Limits, Meter.Session, Now).Level!.Value; }
        Assert.Equal(1, Level(), 3);
        seconds = 57;
        Assert.Equal(0.05, Level(), 3);
        seconds = 61;
        Assert.True(Level() > 0.9);
    }

    // ---- Quadros e janelas

    [Fact]
    public void Hover_ShowsTokens_AndWhereTheLevelCameFrom() => Sta(() =>
    {
        var text = Words(HoverCard.Build(View(0.65, spends: Spent("loja", "opus", 1500))));
        Assert.Contains("1,5 mil", text);
        Assert.Contains("Restam 65%", text);
        Assert.DoesNotContain("não puderam ser lidos", text);
        Assert.Contains("Não há leitura", Words(HoverCard.Build(View(null))));
        Assert.Contains("Lendo", Words(HoverCard.Build(View(null, loading: true))));
        Assert.Contains("não puderam ser lidos", Words(HoverCard.Build(View(0.5, partial: true))));
    });

    [Fact]
    public void Details_GroupByProjectAndModel_InTheChosenPeriod() => Sta(() =>
    {
        var view = View(0.5, spends: [Spent("loja", "opus", 3000), Spent("site", "haiku", 1000, hoursAgo: 30)]);
        var w = new DetailsWindow(() => view);
        try
        {
            var text = Words(w);
            foreach (var expected in (string[])["loja", "site", "opus", "haiku", "(75%)", "(25%)"]) Assert.Contains(expected, text);
            All<RadioButton>(w).Single(r => (string)r.Content == "Últimas 5 h").IsChecked = true;
            Assert.DoesNotContain("site", Words(w));
            Assert.Contains("(100%)", Words(w));
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Details_WithoutSpending_SaySo() => Sta(() =>
    {
        TankView? view = null;
        var w = new DetailsWindow(() => view);
        try
        {
            Assert.Contains("Lendo", Words(w));
            view = View(0.5);
            w.Refresh();
            Assert.Contains("Nenhum gasto", Words(w));
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Settings_ApplyAtOnce_AndSayWhenTheyWereNotSaved() => Sta(() =>
    {
        var cfg = new Config();
        bool saves = true;
        var w = new SettingsWindow(() => cfg, c => { cfg = c; return saves; });
        try
        {
            var week = All<CheckBox>(w).Last();
            week.IsChecked = false;
            Assert.Equal((true, false), (cfg.Session.Show, cfg.Week.Show));
            var warning = All<TextBlock>(w).Single(t => t.Text.StartsWith("Não foi possível salvar"));
            Assert.Equal(Visibility.Collapsed, warning.Visibility);
            saves = false;
            week.IsChecked = true;
            Assert.True(cfg.Week.Show);
            Assert.Equal(Visibility.Visible, warning.Visibility);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Alert_SaysWhichTank_AndHowMuchIsLeft() => Sta(() =>
    {
        foreach (var (at, words) in new[] { (20, "na reserva"), (5, "quase vazio") })
        {
            var w = new AlertWindow(new Window(), View(at / 100.0, Meter.Week), at);
            var text = Words(w);
            w.Close();
            Assert.Contains("Semana: tanque " + words, text);
            Assert.Contains($"Restam {at}%", text);
        }
    });

    [Fact]
    public void Tank_ShowsBothMeters_AndTheWheelResizesFromTheCorner() => Sta(() =>
    {
        Sandbox.Clean("local");
        var w = new TankWindow(demo: true);
        try
        {
            new WindowInteropHelper(w).EnsureHandle(); // monta sem mostrar
            Assert.Equal("Tanque: Sessão ?, Semana ?", w.Title);
            PumpUntil(() => w.Title.Count(c => c == '%') == 2);
            void Wheel(int delta) => w.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.MouseWheelEvent });
            Wheel(-120);
            double width = w.Width, right = w.Left + w.Width, bottom = w.Top + w.Height;
            Wheel(120);
            Assert.True(w.Width > width);
            Assert.Equal((right, bottom), (w.Left + w.Width, w.Top + w.Height));
            Assert.False(File.Exists(Path.Combine(Sandbox.Home, "local", "Tanque", "config.json"))); // a demonstração não grava
        }
        finally { w.Close(); }
    });
}
