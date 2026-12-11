using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LobbyBuddy.Ui;

/// <summary>A bench champion's button: a 44 px icon with rounded corners above the name, and in ARAM Mayhem the win rate.</summary>
internal sealed class BenchTile
{
    private readonly Border _icon;
    private readonly TextBlock _waiting, _name, _rate;
    private readonly Brush _placeholder;

    public BenchTile(FrameworkElement theme)
    {
        _placeholder = (Brush)theme.FindResource("Placeholder");
        // Shown until the icon arrives: a dark tile with a faint person glyph keeps the name in place.
        _waiting = new TextBlock
        {
            Text = "\uE77B", Style = (Style)theme.FindResource("Glyph"), FontSize = 18,
            Foreground = (Brush)theme.FindResource("Text2"), Opacity = 0.6,
        };
        _icon = new Border { Style = (Style)theme.FindResource("BenchIcon"), Background = _placeholder, Child = _waiting };
        _name = new TextBlock { Style = (Style)theme.FindResource("BenchName") };
        _rate = new TextBlock { Style = (Style)theme.FindResource("BenchRate"), Visibility = Visibility.Collapsed };
        var content = new StackPanel();
        content.Children.Add(_icon);
        content.Children.Add(_name);
        content.Children.Add(_rate);
        Button = new Button { Style = (Style)theme.FindResource("BenchTile"), Content = content };
    }

    public Button Button { get; }

    public void SetName(string name) => _name.Text = name;

    /// <summary>The rate line in <paramref name="brush"/> with <paramref name="tooltip"/> on the tile; null text hides both.</summary>
    public void SetRate(string? text, Brush? brush, string? tooltip)
    {
        _rate.Text = text ?? "";
        _rate.Foreground = brush;
        _rate.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        Button.ToolTip = text is null ? null : tooltip;
    }

    /// <summary>The rate line, for tests.</summary>
    internal TextBlock Rate => _rate;

    /// <summary>Draws <paramref name="icon"/> (frozen, shared), or the placeholder when it is null.</summary>
    public void SetIcon(ImageBrush? icon)
    {
        _icon.Background = icon ?? _placeholder;
        _waiting.Visibility = icon is null ? Visibility.Visible : Visibility.Collapsed;
    }
}
