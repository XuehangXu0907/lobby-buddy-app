using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using LobbyBuddy.Core.Ui;

namespace LobbyBuddy.Ui;

/// <summary>One setting row: a bold title over a grey one-line description, and a green switch on the right.</summary>
internal sealed class SwitchRow
{
    private readonly TextBlock _title, _description;
    private readonly Style _firstRow, _row;

    public SwitchRow(FrameworkElement theme)
    {
        _firstRow = (Style)theme.FindResource("FirstRow");
        _row = (Style)theme.FindResource("Row");
        Switch = new ToggleButton { Style = (Style)theme.FindResource("Switch"), Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(Switch, Dock.Right);
        _title = new TextBlock { Style = (Style)theme.FindResource("RowTitle") };
        _description = new TextBlock { Style = (Style)theme.FindResource("Description") };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_title);
        text.Children.Add(_description);
        var dock = new DockPanel();
        dock.Children.Add(Switch);
        dock.Children.Add(text);
        Root = new Border { Style = _firstRow, Child = dock };
    }

    public Border Root { get; }

    public ToggleButton Switch { get; }

    /// <summary>Shows <paramref name="toggle"/> with its description; a row that is not the first gets the separating line above it.</summary>
    public void Show(Toggle toggle, bool first)
    {
        Root.Style = first ? _firstRow : _row;
        _title.Text = toggle.Text;
        _description.Text = toggle.Description ?? "";
        _description.Visibility = toggle.Description is not null ? Visibility.Visible : Visibility.Collapsed;
        Switch.IsChecked = toggle.On;
    }
}
