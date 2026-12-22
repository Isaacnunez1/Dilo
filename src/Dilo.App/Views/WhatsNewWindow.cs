using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Dilo.App.Views;

/// <summary>
/// After an update: a small window that says, in a few short lines, what the new version brings.
/// It doesn't take the keyboard, so it never interrupts what's being typed.
/// </summary>
internal sealed class WhatsNewWindow : Window
{
    public WhatsNewWindow(string version, IReadOnlyList<string> lines, Action showDilo)
    {
        Title = "Dilo by Noctera";
        Width = 470;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowActivated = false;
        Topmost = true;
        UseLayoutRounding = true;
        Background = (Brush)FindResource("Ink");
        try { Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/Dilo.ico")); }
        catch (Exception e) when (e is System.IO.IOException or NotSupportedException or UriFormatException) { }

        var page = new StackPanel { Margin = new Thickness(30, 24, 30, 24) };
        page.Children.Add(new TextBlock { Text = "DILO BY NOCTERA", Style = (Style)FindResource("Small"), Foreground = (Brush)FindResource("Gold") });
        page.Children.Add(new TextBlock { Text = "What's new", Style = (Style)FindResource("H3"), FontSize = 22, Margin = new Thickness(0, 4, 0, 0) });
        page.Children.Add(new TextBlock { Text = $"Dilo updated itself to version {version}.", Style = (Style)FindResource("Small"), Margin = new Thickness(0, 2, 0, 14) });
        foreach (var line in lines)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = "•", Foreground = (Brush)FindResource("Gold"), Style = (Style)FindResource("BodyText") });
            var text = new TextBlock { Style = (Style)FindResource("BodyText"), TextWrapping = TextWrapping.Wrap };
            // "Title: what it does" — the title stands out, so the list can be skimmed.
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon is > 0 and < 44)
            {
                text.Inlines.Add(new Run(line[..colon] + ".") { FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Text") });
                var rest = line[(colon + 2)..];
                // A capital for the first letter, also behind an opening quote.
                var first = 0;
                while (first < rest.Length && !char.IsLetterOrDigit(rest[first])) first++;
                if (first < rest.Length && first <= 1) rest = rest[..first] + char.ToUpperInvariant(rest[first]) + rest[(first + 1)..];
                text.Inlines.Add(new Run(" " + rest));
            }
            else text.Text = line;
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            page.Children.Add(row);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var ok = new Button { Content = "Got it", Style = (Style)FindResource("GoldButton"), MinWidth = 110, IsDefault = true, IsCancel = true };
        ok.Click += (_, _) => Close();
        var open = new Button { Content = "Open Dilo", Style = (Style)FindResource("GhostButton"), Margin = new Thickness(10, 0, 0, 0) };
        open.Click += (_, _) => { Close(); showDilo(); };
        buttons.Children.Add(ok);
        buttons.Children.Add(open);
        page.Children.Add(buttons);
        Content = page;
    }
}
