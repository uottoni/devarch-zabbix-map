using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace ZabbixMap.UI.Controls;

/// <summary>A drop-down with a search box. Items are shown by ToString(); a null selection is the "(nenhum)" entry.</summary>
public sealed class SearchDropDown : UserControl
{
    const string None = "(nenhum)";

    readonly TextBlock _text = new() { Text = None, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly Flyout _flyout = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };
    IReadOnlyList<object> _items = [];
    object? _selected;

    public TextBox Search { get; } = new() { PlaceholderText = "Buscar (várias palavras filtram juntas)" };
    public ListBox List { get; } = new() { MaxHeight = 280 };
    public Button Button { get; }
    public event Action? SelectionChanged;

    public IReadOnlyList<object> Items
    {
        get => _items;
        set
        {
            _items = value;
            Filter();
        }
    }

    public object? SelectedItem
    {
        get => _selected;
        set
        {
            if (Equals(_selected, value)) return;
            _selected = value;
            _text.Text = value?.ToString() ?? None;
            SelectionChanged?.Invoke();
        }
    }

    public SearchDropDown()
    {
        // Drawn, not a text glyph: the browser font lacks arrow characters.
        var chevron = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,0 L4,4 L8,0"), Stroke = Brushes.DimGray, StrokeThickness = 1.2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(chevron, Dock.Right);
        _flyout.Content = new StackPanel { Spacing = 6, Children = { Search, List } };
        Button = new Button
        {
            Content = new DockPanel { Children = { chevron, _text } },
            Flyout = _flyout,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = Brushes.White,
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6),
            Margin = new Thickness(0),
        };
        Content = Button;
        // The default flyout is narrower than the dialog's fields.
        Styles.Add(new Style(x => x.OfType<FlyoutPresenter>()) { Setters = { new Setter(MaxWidthProperty, 900d) } });
        ScrollViewer.SetHorizontalScrollBarVisibility(List, ScrollBarVisibility.Disabled);

        _flyout.Opened += (_, _) =>
        {
            ((Control)_flyout.Content).Width = Math.Max(320, Button.Bounds.Width - 24);
            Search.Text = "";
            Filter();
            Dispatcher.UIThread.Post(() =>
            {
                Search.Focus();
                if (List.SelectedItem is { } current) List.ScrollIntoView(current);
            });
        };
        Search.TextChanged += (_, _) => Filter();
        Search.AddHandler(KeyDownEvent, OnSearchKey, RoutingStrategies.Tunnel);
        // A click picks; moving with the arrows only highlights.
        List.Tapped += (_, e) =>
        {
            if ((e.Source as Control)?.DataContext is { } item && List.Items.Contains(item)) Pick(item);
        };
    }

    void Filter()
    {
        var words = (Search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var matches = _items.Where(i => words.All(w => i.ToString()!.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        if (words.Length == 0) matches.Insert(0, None);
        List.ItemsSource = matches;
        // Unfiltered, the highlight is on the current choice; filtered, on the first match.
        if (words.Length == 0) List.SelectedItem = _selected ?? None;
        else List.SelectedIndex = matches.Count > 0 ? 0 : -1;
    }

    void OnSearchKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.Up && List.ItemCount > 0)
        {
            List.SelectedIndex = Math.Clamp(List.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, List.ItemCount - 1);
            List.ScrollIntoView(List.SelectedIndex);
        }
        else if (e.Key == Key.Enter)
        {
            if (List.SelectedItem is { } item) Pick(item);
        }
        else return;
        // Enter must not reach the dialog's default button.
        e.Handled = true;
    }

    void Pick(object item)
    {
        SelectedItem = item is string s && s == None ? null : item;
        _flyout.Hide();
    }
}
