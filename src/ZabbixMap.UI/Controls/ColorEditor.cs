using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace ZabbixMap.UI.Controls;

/// <summary>Picks a color as Zabbix stores it (RRGGBB): ready-made swatches, red/green/blue sliders or the typed code.</summary>
public sealed class ColorEditor : UserControl
{
    static readonly string[] Palette =
        ["000000", "666666", "AAAAAA", "DD0000", "FF6600", "FFAA00", "FFDD00", "00CC00", "2E9E3F", "00AAAA", "2F7DE1", "0000DD", "7777FF", "8E44AD", "E91E63", "795548"];

    readonly Border _swatch = new() { Width = 28, Height = 16, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2) };
    readonly TextBlock _label = new() { VerticalAlignment = VerticalAlignment.Center };
    bool _updating;
    string _color = "";

    public TextBox Hex { get; } = new() { MaxLength = 7, PlaceholderText = "RRGGBB" };
    public Slider Red { get; } = Channel();
    public Slider Green { get; } = Channel();
    public Slider Blue { get; } = Channel();
    public Button Button { get; }

    static Slider Channel() => new() { Minimum = 0, Maximum = 255, TickFrequency = 1, IsSnapToTickEnabled = true };

    /// <summary>Left as given until the user picks something, so an unusual stored value survives an untouched dialog.</summary>
    public string Color
    {
        get => _color;
        set => Apply(value, null);
    }

    public ColorEditor()
    {
        var swatches = new WrapPanel { Width = 8 * 30 };
        foreach (var hex in Palette)
        {
            var swatch = new Button { Width = 26, Height = 22, Margin = new Thickness(2), Padding = new Thickness(0), Background = Brush.Parse("#" + hex), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Tag = hex };
            swatch.Classes.Add("swatch");
            ToolTip.SetTip(swatch, "#" + hex);
            swatch.Click += (_, _) => Apply(hex, null);
            swatches.Children.Add(swatch);
        }
        var panel = new StackPanel { Spacing = 4, Width = 8 * 30, Children = { swatches } };
        foreach (var (name, slider) in new[] { ("R", Red), ("G", Green), ("B", Blue) })
        {
            var caption = new TextBlock { Text = name, Width = 14, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(caption, Dock.Left);
            panel.Children.Add(new DockPanel { Children = { caption, slider } });
            slider.PropertyChanged += (_, e) =>
            {
                if (e.Property == RangeBase.ValueProperty && !_updating)
                    Apply($"{(int)Red.Value:X2}{(int)Green.Value:X2}{(int)Blue.Value:X2}", Red);
            };
        }
        panel.Children.Add(Hex);
        Hex.TextChanged += (_, _) =>
        {
            var typed = (Hex.Text ?? "").Trim().TrimStart('#');
            if (!_updating && Parse(typed) != null) Apply(typed.ToUpperInvariant(), Hex);
        };

        Button = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _swatch, _label } },
            Flyout = new Flyout { Placement = PlacementMode.TopEdgeAlignedLeft, Content = panel },
            Margin = new Thickness(0),
        };
        Content = Button;
    }

    static Avalonia.Media.Color? Parse(string hex) =>
        hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? Avalonia.Media.Color.FromUInt32(0xFF000000 | rgb)
            : null;

    /// <summary>Shows the color everywhere except in the control it came from, which the user is still editing.</summary>
    void Apply(string hex, Control? source)
    {
        _color = hex;
        var color = Parse(hex);
        _label.Text = hex == "" ? "Padrão" : "#" + hex;
        _swatch.Background = color is { } c ? new SolidColorBrush(c) : Brushes.Transparent;
        _updating = true;
        if (source != Hex) Hex.Text = hex;
        if (source != Red && color is { } value)
        {
            Red.Value = value.R;
            Green.Value = value.G;
            Blue.Value = value.B;
        }
        _updating = false;
    }
}
