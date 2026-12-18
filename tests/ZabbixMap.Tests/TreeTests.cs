using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using ZabbixMap.UI;

namespace ZabbixMap.Tests;

public class TreeTests
{
    // The whole icon area (the +/- and the status dot) must react, not only the pixels of the glyph.
    [AvaloniaTheory]
    [InlineData(0.05, 0.1)]
    [InlineData(0.5, 0.5)]
    [InlineData(0.95, 0.9)]
    public async Task OneClickAnywhereOnTheIcon_ExpandsAndCollapses(double x, double y)
    {
        var window = new MainWindow();
        window.View.Notify = (_, _) => { };
        window.Show();
        await window.View.AttachAsync(UiTests.Network());
        Dispatcher.UIThread.RunJobs();
        var tree = window.View.FindControl<ListBox>("Tree")!;
        var node = tree.Items.OfType<TreeNode>().Single(n => n.Title.StartsWith("Problemas"));
        Assert.False(node.IsExpanded);

        void Click()
        {
            window.UpdateLayout();
            var icon = tree.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "Expander" && c.DataContext == node);
            var point = icon.TranslatePoint(new Point(icon.Bounds.Width * x, icon.Bounds.Height * y), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        Click();
        Assert.True(node.IsExpanded);
        // Straight away, as fast as a double click: it must toggle back, not be undone by the double-tap handler.
        Click();
        Assert.False(node.IsExpanded);
    }
}
