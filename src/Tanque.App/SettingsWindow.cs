using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Tanque;

/// <summary>Quais tanques aparecem. Cada mudança vale na hora.</summary>
sealed class SettingsWindow : Window
{
    public SettingsWindow(Func<Config> get, Func<Config, bool> set)
    {
        Title = "Configurações do Tanque";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        Background = Ui.Back;
        Foreground = Brushes.White;

        var root = new StackPanel { Margin = new Thickness(18, 6, 18, 18) };
        void Add(FrameworkElement e, double top)
        {
            e.Margin = new Thickness(0, top, 0, 0);
            root.Children.Add(e);
        }
        var unsaved = Ui.Say("Não foi possível salvar: a mudança vale só até fechar o Tanque.", Ui.Bad, 12);
        unsaved.Visibility = Visibility.Collapsed;

        foreach (var meter in Enum.GetValues<Meter>())
        {
            var box = new CheckBox
            {
                Content = meter == Meter.Session ? "Mostrar a sessão (5 horas)" : "Mostrar a semana",
                IsChecked = get().Of(meter).Show,
                Foreground = Brushes.White,
                FontSize = 13,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            void Change(bool on) => unsaved.Visibility = set(get().With(meter, get().Of(meter) with { Show = on })) ? Visibility.Collapsed : Visibility.Visible;
            box.Checked += (_, _) => Change(true);
            box.Unchecked += (_, _) => Change(false);
            Add(box, 10);
        }
        Add(Ui.Say("Pelo menos um tanque fica sempre na tela. As porcentagens são as que o Claude Code mostra no terminal, e só mudam quando você o usa por lá.", Ui.Dim, 12), 14);
        Add(unsaved, 12);
        Content = root;
    }
}
