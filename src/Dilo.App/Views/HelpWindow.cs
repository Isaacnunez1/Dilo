using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Dilo.Core.Text;

namespace Dilo.App.Views;

/// <summary>
/// "What can I say?": a few lines that fit where the person is, shown without taking the keyboard. It goes by itself
/// after a while, when it's clicked, or the next time one of Dilo's keys is pressed.
/// </summary>
internal sealed class HelpWindow : Window
{
    private readonly System.Windows.Threading.DispatcherTimer _away = new() { Interval = TimeSpan.FromSeconds(30) };

    public HelpWindow(IReadOnlyList<HelpLine> lines, string commandKey, string dictateKey, Action showDilo)
    {
        Title = "Dilo by Noctera";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        UseLayoutRounding = true;
        Background = (Brush)FindResource("Ink");
        BorderBrush = (Brush)FindResource("Gold");
        BorderThickness = new Thickness(1);

        var page = new StackPanel { Margin = new Thickness(28, 22, 28, 20) };
        page.Children.Add(new TextBlock { Text = "DILO BY NOCTERA", Style = (Style)FindResource("Small"), Foreground = (Brush)FindResource("Gold") });
        page.Children.Add(new TextBlock { Text = "What you can say", Style = (Style)FindResource("H3"), FontSize = 22, Margin = new Thickness(0, 4, 0, 0) });
        page.Children.Add(new TextBlock
        {
            Text = $"Hold {commandKey} and say it your own way. To write, hold {dictateKey} instead.",
            Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 14),
        });
        foreach (var line in lines)
        {
            var text = new TextBlock { Style = (Style)FindResource("BodyText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 9) };
            text.Inlines.Add(new Run(line.Say) { FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Text") });
            text.Inlines.Add(new LineBreak());
            text.Inlines.Add(new Run(line.Does) { FontSize = 12.5 });
            page.Children.Add(text);
        }
        page.Children.Add(new TextBlock
        {
            Text = "If Dilo doesn't get you, say it another way: it learns what you meant. Click here, or press a Dilo key, to close.",
            Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
        });
        var all = new Button { Content = "See everything", Style = (Style)FindResource("LinkButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        all.Click += (_, _) => { Close(); showDilo(); };
        page.Children.Add(all);
        Content = page;
        MouseLeftButtonDown += (_, _) => Close();
        _away.Tick += (_, _) => Close();
        Loaded += (_, _) => _away.Start();
        Closed += (_, _) => _away.Stop();
    }
}
