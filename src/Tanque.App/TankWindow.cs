using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Tanque;

/// <summary>A janelinha com os tanques.</summary>
sealed class TankWindow : Window
{
    static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(5), DrawEvery = TimeSpan.FromMilliseconds(500);

    readonly bool _demo;
    readonly IUsageSource _source;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly CancellationTokenSource _stop = new();
    readonly Image _image = new() { Stretch = Stretch.Fill };
    readonly Popup _hover;
    PixelCanvas _canvas = TankArt.Canvas(1);
    WriteableBitmap? _bitmap;
    uint[] _shown = [];
    List<TankView> _all = [], _views = [];
    Config _cfg = Config.Load();
    (List<Spend> Spends, RateLimits? Limits, bool Partial)? _read;
    SettingsWindow? _settings;
    DetailsWindow? _details;
    Meter? _over;
    int _frame;

    public TankWindow(bool demo)
    {
        _demo = demo;
        _source = demo ? new DemoUsage(() => _clock.Elapsed.TotalSeconds) : new ClaudeUsage();
        Title = "Tanque";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; // só para os cantos cortados
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.NearestNeighbor);
        Content = _image;
        _hover = new Popup { PlacementTarget = _image, Placement = PlacementMode.Top, VerticalOffset = -6, StaysOpen = true, IsHitTestVisible = false };

        SourceInitialized += (_, _) => { Compute(); ApplyScale(); Place(); };
        DpiChanged += (_, _) => ApplyScale();
        MouseLeftButtonDown += (_, e) => Press(e);
        MouseMove += (_, e) => Hover(At(e));
        MouseLeave += (_, _) => Hover(null);
        MouseWheel += (_, e) => SetScale(_cfg.Scale + Math.Sign(e.Delta));
        MouseRightButtonUp += (_, e) => { e.Handled = true; Hover(null); BuildMenu().IsOpen = true; };
        EventHandler displays = (_, _) => Dispatcher.BeginInvoke(Fit);
        SystemEvents.DisplaySettingsChanged += displays;
        Closed += (_, _) => { SystemEvents.DisplaySettingsChanged -= displays; _hover.IsOpen = false; _stop.Cancel(); };

        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = DrawEvery };
        timer.Tick += (_, _) => { _frame++; Draw(); };
        timer.Start();
        _ = Task.Run(Poll);
    }

    // ---- Dados

    async Task Poll()
    {
        while (!_stop.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            // Com problema, tenta de novo no próximo ciclo.
            bool failed = false;
            try { _source.Update(now); }
            catch (Exception e) { failed = true; Trace.WriteLine(e.GetType().Name); }
            var read = (_source.Spends.ToList(), _source.Limits, failed || _source.Partial);
            _ = Dispatcher.BeginInvoke(() => { _read = read; Compute(); Warn(); });
            try { await Task.Delay(_demo ? DrawEvery : ReadEvery, _stop.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    void Compute()
    {
        var now = DateTime.UtcNow;
        var (spends, limits, partial) = _read ?? ([], null, false);
        var totals = Totals.Of(spends, now, TimeZoneInfo.Local);
        _all = [.. Enum.GetValues<Meter>().Select(m => new TankView(m, Gauge.Of(spends, limits, m, now), totals, spends, _read == null, partial))];
        _views = [.. _all.Where(v => _cfg.Shows(v.Meter))];
        Title = "Tanque: " + string.Join(", ", _views.Select(v => $"{v.Name} {v.Percent}"));

        var size = TankArt.Canvas(_views.Count);
        if (_bitmap == null || size.W != _canvas.W)
        {
            _canvas = size;
            _shown = [];
            _image.Source = _bitmap = new WriteableBitmap(size.W, size.H, 96, 96, PixelFormats.Bgra32, null);
            if (IsLoaded)
            {
                // Um tanque a mais cresce para a esquerda, para não sair da tela.
                double right = Left + Width;
                ApplyScale();
                Left = right - Width;
                Fit();
            }
        }
        Draw();
        if (_hover.IsOpen) ShowHover();
        _details?.Refresh();
    }

    void Warn()
    {
        foreach (var view in _all)
        {
            var tank = _cfg.Of(view.Meter);
            var (fire, warned) = Alerts.Next(view.Gauge.Level, tank.Warned);
            if (warned != tank.Warned) { _cfg = _cfg.With(view.Meter, tank with { Warned = warned }); Save(); }
            if (fire is { } at && _cfg.Shows(view.Meter)) new AlertWindow(this, view, at).Show();
        }
    }

    void Draw()
    {
        if (_bitmap == null || _views.Count == 0) return;
        // Conta quadros, não o relógio: um atraso do Windows não atrapalha o piscar.
        TankArt.Draw(_canvas, _views, _frame * DrawEvery.TotalSeconds, SystemParameters.ClientAreaAnimation);
        if (_canvas.Px.AsSpan().SequenceEqual(_shown)) return;
        _shown = [.. _canvas.Px];
        _bitmap.WritePixels(new Int32Rect(0, 0, _canvas.W, _canvas.H), _canvas.Px, _canvas.W * 4, 0);
    }

    // ---- Mouse

    TankView? At(MouseEventArgs e)
    {
        if (_views.Count == 0 || _image.ActualWidth == 0) return null;
        int i = (int)(e.GetPosition(_image).X / _image.ActualWidth * _views.Count);
        return _views[Math.Clamp(i, 0, _views.Count - 1)];
    }

    void Press(MouseButtonEventArgs e)
    {
        var tank = At(e);
        Hover(null);
        var (l, t) = (Left, Top);
        if (e.ButtonState == MouseButtonState.Pressed) DragMove(); // só volta quando a pessoa solta
        if (Math.Abs(Left - l) + Math.Abs(Top - t) > 3) Save();
        else if (tank != null) OpenDetails();
    }

    void Hover(TankView? v)
    {
        if (v?.Meter == _over && _hover.IsOpen == (v != null)) return;
        _over = v?.Meter;
        if (v == null) _hover.IsOpen = false;
        else ShowHover();
    }

    void ShowHover()
    {
        if (_views.FirstOrDefault(v => v.Meter == _over) is not { } view) { _hover.IsOpen = false; return; }
        _hover.Child = HoverCard.Build(view);
        _hover.HorizontalOffset = _image.ActualWidth / _views.Count * _views.IndexOf(view);
        _hover.IsOpen = true;
    }

    void OpenDetails()
    {
        if (_details != null) { _details.Activate(); return; }
        _details = new DetailsWindow(() => _all.FirstOrDefault());
        _details.Closed += (_, _) => _details = null;
        _details.Show();
        _details.Activate();
    }

    public void OpenSettings()
    {
        if (_settings != null) { _settings.Activate(); return; }
        _settings = new SettingsWindow(() => _cfg, c => { _cfg = c; bool saved = Save(); Compute(); return saved; });
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
        _settings.Activate();
    }

    ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        MenuItem Add(string text, Action act)
        {
            var m = new MenuItem { Header = text };
            m.Click += (_, _) => act();
            menu.Items.Add(m);
            return m;
        }
        Add("Configurações...", OpenSettings);
        // Uma política do Windows ou o antivírus pode bloquear esta parte do registro.
        bool? on = Allowed(() => Startup.CurrentUser.Enabled);
        var start = Add("Iniciar com o Windows", () =>
        {
            if (Allowed(() => Startup.CurrentUser.Enabled = on != true) == null)
                MessageBox.Show("O Windows não deixou mudar o início automático.", "Tanque", MessageBoxButton.OK, MessageBoxImage.Warning);
        });
        start.IsChecked = on == true;
        start.IsEnabled = !_demo && on != null; // a demonstração não mexe no seu Windows
        menu.Items.Add(new Separator());
        Add("Sair", Close);
        return menu;
    }

    static bool? Allowed(Func<bool> registry)
    {
        try { return registry(); }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { return null; }
    }

    // ---- Tamanho e lugar

    void SetScale(int s)
    {
        s = Math.Clamp(s, 1, Config.MaxScale);
        if (s == _cfg.Scale) return;
        // Mantém o canto inferior direito parado ao mudar de tamanho.
        double r = Left + Width, b = Top + Height;
        _cfg = _cfg with { Scale = s };
        ApplyScale();
        Left = Math.Max(SystemParameters.VirtualScreenLeft, r - Width);
        Top = Math.Max(SystemParameters.VirtualScreenTop, b - Height);
        Save();
    }

    void ApplyScale()
    {
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (_cfg.Scale == 0) _cfg = _cfg with { Scale = Math.Clamp((int)Math.Round(2 * dpi), 1, Config.MaxScale) };
        // Múltiplo inteiro de pixels físicos, para a pixel art não borrar.
        Width = _canvas.W * _cfg.Scale / dpi;
        Height = _canvas.H * _cfg.Scale / dpi;
    }

    void Place()
    {
        var wa = SystemParameters.WorkArea;
        (Left, Top) = (_cfg.Left ?? wa.Right - Width - 16, _cfg.Top ?? wa.Bottom - Height - 16);
        Fit();
    }

    /// <summary>Traz a janela de volta se ela ficou fora dos monitores: sem ela, não há onde clicar.</summary>
    void Fit()
    {
        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        Left = Math.Clamp(Left, vl, Math.Max(vl, vl + SystemParameters.VirtualScreenWidth - Width));
        Top = Math.Clamp(Top, vt, Math.Max(vt, vt + SystemParameters.VirtualScreenHeight - Height));
        // Monitores de tamanhos diferentes deixam vãos dentro da área total.
        if (MonitorFromWindow(new WindowInteropHelper(this).Handle, 0) != 0) return;
        var wa = SystemParameters.WorkArea;
        (Left, Top) = (wa.Right - Width - 16, wa.Bottom - Height - 16);
    }

    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    bool Save()
    {
        if (_demo) return true; // a demonstração não mexe nas suas configurações
        if (IsLoaded) _cfg = _cfg with { Left = Left, Top = Top };
        return _cfg.Save();
    }
}
