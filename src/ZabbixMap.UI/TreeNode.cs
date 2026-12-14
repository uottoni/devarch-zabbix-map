using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ZabbixMap.UI;

public enum TreeNodeKind { Section, Map, Group, Host, Problem }

public sealed partial class TreeNode(TreeNodeKind kind, string title, string id = "") : ObservableObject
{
    public TreeNodeKind Kind { get; } = kind;
    public string Id { get; } = id;
    public ObservableCollection<TreeNode> Children { get; } = [];

    [ObservableProperty] string _title = title;
    [ObservableProperty] IBrush _dot = Brushes.Transparent;
    [ObservableProperty] bool _isExpanded;
    [ObservableProperty] string _glyph = "";
    [ObservableProperty] Thickness _indent;

    partial void OnIsExpandedChanged(bool value) => UpdateGlyph();

    /// <summary>Row indent and expander for the flattened, virtualized list.</summary>
    public void Place(int depth)
    {
        Indent = new Thickness(depth * 16, 0, 0, 0);
        UpdateGlyph();
    }

    void UpdateGlyph() => Glyph = Children.Count == 0 ? "" : IsExpanded ? "-" : "+";
}
