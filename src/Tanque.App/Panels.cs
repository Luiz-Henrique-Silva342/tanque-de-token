using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tanque;

/// <summary>Peças de tela com as cores do programa.</summary>
static class Ui
{
    public static readonly Brush Back = Freeze(0x2A, 0x24, 0x38), Card = Freeze(0x38, 0x31, 0x4B), Edge = Freeze(0x5B, 0x52, 0x78),
        Dim = Freeze(0xB9, 0xB2, 0xD0), Bar = Freeze(0x7C, 0xE0, 0x9A), Bad = Freeze(0xFF, 0x9A, 0x8C);

    public static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public static TextBlock Say(string text, Brush? color = null, double size = 13, bool bold = false) => new()
    {
        Text = text,
        Foreground = color ?? Brushes.White,
        FontSize = size,
        TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
    };

    public static Border Frame(UIElement content) => new()
    {
        Child = content,
        Background = Back,
        BorderBrush = Edge,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(12, 9, 12, 10),
    };

    /// <summary>Tabela simples: a primeira coluna à esquerda, os números à direita.</summary>
    public static Grid Table(string[] head, IEnumerable<string[]> rows)
    {
        var grid = new Grid();
        for (int i = 0; i < head.Length; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int y = 0;
        void Row(string[] cells, Brush color)
        {
            grid.RowDefinitions.Add(new RowDefinition());
            for (int i = 0; i < cells.Length; i++)
            {
                var cell = Say(cells[i], color);
                cell.HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                cell.Margin = new Thickness(i == 0 ? 0 : 18, 2, 0, 2);
                Grid.SetRow(cell, y);
                Grid.SetColumn(cell, i);
                grid.Children.Add(cell);
            }
            y++;
        }
        Row(head, Dim);
        foreach (var r in rows) Row(r, Brushes.White);
        return grid;
    }

    /// <summary>Explica de onde vem o nível do tanque.</summary>
    public static string Explain(TankView v)
    {
        static string When(DateTime utc) => utc.ToLocalTime().ToString("dd/MM 'às' HH:mm", Text.Br);
        if (v.Loading) return "Lendo os registros...";
        var text = v.Gauge.Level == null
            ? "Não há leitura que ainda valha. Abra o Claude Code no terminal e mande uma mensagem."
            : (v.Gauge.ResetsUtc is { } at ? $"Restam {v.Percent}. Renova em {When(at)}." : "Já renovou.")
                + (v.Gauge.ReadUtc is { } read ? $"\nDo terminal; última mudança em {When(read)}." : "");
        return text + (v.Partial ? "\nAlguns registros não puderam ser lidos agora: o gasto pode ser maior." : "");
    }
}

/// <summary>Quadro que aparece ao passar o mouse.</summary>
static class HoverCard
{
    public static UIElement Build(TankView v)
    {
        string[] Row(string name, Tokens t) => [name, Text.Short(t.Input), Text.Short(t.Output), Text.Short(t.Cache)];
        var panel = new StackPanel { MaxWidth = 330 };
        panel.Children.Add(Ui.Say(v.Name, bold: true, size: 14));
        var table = Ui.Table(["Tokens", "Entrada", "Saída", "Cache"], [Row("Hoje", v.Totals.Today), Row("Últimas 5 h", v.Totals.FiveHours), Row("7 dias", v.Totals.SevenDays)]);
        table.Margin = new Thickness(0, 4, 0, 6);
        panel.Children.Add(table);
        panel.Children.Add(Ui.Say(Ui.Explain(v), Ui.Dim, 12));
        return Ui.Frame(panel);
    }
}

/// <summary>Aviso de tanque baixo. Fecha sozinho e não rouba o teclado.</summary>
sealed class AlertWindow : Window
{
    static readonly List<AlertWindow> Showing = [];

    public AlertWindow(Window owner, TankView v, int at)
    {
        Title = "Aviso do Tanque";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        var panel = new StackPanel { MaxWidth = 280 };
        panel.Children.Add(Ui.Say(at == 5 ? $"{v.Name}: tanque quase vazio" : $"{v.Name}: tanque na reserva", Ui.Bad, 15, true));
        panel.Children.Add(Ui.Say($"Restam {v.Percent}."));
        panel.Children.Add(Ui.Say("Clique para fechar.", Ui.Dim, 12));
        Content = Ui.Frame(panel);
        MouseLeftButtonUp += (_, _) => Close();
        Loaded += (_, _) =>
        {
            Left = Math.Max(SystemParameters.VirtualScreenLeft, owner.Left + owner.Width - ActualWidth);
            // Dois avisos ao mesmo tempo ficam empilhados, não um em cima do outro.
            double used = Showing.Sum(w => w.ActualHeight + 8), above = owner.Top - used - ActualHeight - 8;
            Top = above >= SystemParameters.VirtualScreenTop ? above : owner.Top + owner.Height + 8 + used;
            Showing.Add(this);
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        timer.Tick += (_, _) => Close();
        timer.Start();
        Closed += (_, _) => { timer.Stop(); Showing.Remove(this); };
    }
}

/// <summary>Gasto por projeto e por modelo.</summary>
sealed class DetailsWindow : Window
{
    readonly Func<TankView?> _view;
    readonly StackPanel _lists = new();
    int _period = 2;
    (int, DateTime, Totals?, bool)? _shown;

    public DetailsWindow(Func<TankView?> view)
    {
        _view = view;
        Title = "Gastos do Claude";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height * 0.85;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        Background = Ui.Back;
        Foreground = Brushes.White;

        var periods = new StackPanel { Orientation = Orientation.Horizontal };
        string[] names = ["Hoje", "Últimas 5 h", "7 dias"];
        for (int i = 0; i < names.Length; i++)
        {
            int p = i;
            var radio = new RadioButton
            {
                Content = names[i],
                IsChecked = p == _period,
                Foreground = Brushes.White,
                FontSize = 13,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 18, 0),
            };
            radio.Checked += (_, _) => { _period = p; Refresh(); };
            periods.Children.Add(radio);
        }
        var root = new StackPanel { Margin = new Thickness(18, 14, 18, 18) };
        root.Children.Add(periods);
        root.Children.Add(_lists);
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Refresh();
    }

    /// <summary>Só refaz a lista se os números mudaram, para não atrapalhar quem está lendo.</summary>
    public void Refresh()
    {
        var now = DateTime.UtcNow;
        var today = DateTime.Today;
        var view = _view();
        var key = (_period, today, view?.Totals, view?.Loading ?? true);
        if (key == _shown) return;
        _shown = key;
        _lists.Children.Clear();
        var spends = (view?.Spends ?? []).Where(s => _period switch
        {
            0 => s.Utc.ToLocalTime().Date == today,
            1 => s.Utc > now.AddHours(-5),
            _ => s.Utc > now.AddDays(-7),
        }).ToList();
        if (spends.Count == 0)
        {
            var none = Ui.Say(key.Item4 ? "Lendo os registros..." : "Nenhum gasto neste período.", Ui.Dim);
            none.Margin = new Thickness(0, 14, 0, 0);
            _lists.Children.Add(none);
            return;
        }
        Add("Por projeto", Totals.Group(spends, s => s.Project));
        Add("Por modelo", Totals.Group(spends, s => s.Model));
    }

    void Add(string title, List<(string Name, Tokens Tokens)> groups)
    {
        var heading = Ui.Say(title, size: 15, bold: true);
        heading.Margin = new Thickness(0, 16, 0, 2);
        _lists.Children.Add(heading);
        double all = groups.Sum(g => g.Tokens.All);
        foreach (var (name, t) in groups)
        {
            double share = all == 0 ? 0 : t.All / all;
            var row = new DockPanel { Margin = new Thickness(0, 7, 0, 3) };
            var total = Ui.Say($"{Text.Short(t.All)}  ({share.ToString("0%", Text.Br)})");
            DockPanel.SetDock(total, Dock.Right);
            row.Children.Add(total);
            var label = Ui.Say(name);
            label.TextWrapping = TextWrapping.NoWrap;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(label);
            _lists.Children.Add(row);

            var bar = new Grid { Height = 6, Background = Ui.Card };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - share, GridUnitType.Star) });
            bar.Children.Add(new Border { Background = Ui.Bar });
            AutomationProperties.SetName(bar, $"{name}: {share.ToString("0%", Text.Br)}");
            _lists.Children.Add(bar);
            _lists.Children.Add(Ui.Say($"entrada {Text.Short(t.Input)} · saída {Text.Short(t.Output)} · cache {Text.Short(t.Cache)}", Ui.Dim, 12));
        }
    }
}
