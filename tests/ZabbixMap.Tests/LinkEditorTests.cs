using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using ZabbixMap.Core;
using ZabbixMap.UI.Controls;

namespace ZabbixMap.Tests;

public class LinkEditorTests
{
    const string Label = "RATE: {?last(/R/net.if.speed[1])}\nRX: {?last(/R/net.if.in[1])}\nTX: {?last(/R/net.if.out[1])}";

    [Fact]
    public void TrafficLines_AreReadAndReplaced_KeepingTheRestOfTheLabel()
    {
        Assert.Equal(("R", "net.if.in[1]"), LabelResolver.TrafficItem(Label, "Rx"));
        Assert.Null(LabelResolver.TrafficItem("texto livre", "Rx"));
        Assert.Equal(Label.Replace("in[1]", "in[2]"), LabelResolver.SetTrafficLine(Label, "Rx", "{?last(/R/net.if.in[2])}"));
        Assert.Equal(Label[..Label.LastIndexOf('\n')], LabelResolver.SetTrafficLine(Label, "Tx", null));
        Assert.Equal("Fibra\nRx: {m}", LabelResolver.SetTrafficLine("Fibra", "Rx", "{m}"));
        Assert.Equal("", LabelResolver.SetTrafficLine("", "Tx", null));
    }

    [AvaloniaFact]
    public async Task LinkDialog_StartsWithTheItemsOfTheLabel_AndKeepsTheOtherLines()
    {
        var link = UiTests.Network().Map!.Links[0];
        link.Label = Label;
        var owner = new Window { Width = 900, Height = 800 };
        owner.Show();
        var items = new[]
        {
            ("R", new ItemInfo("1", "Entrada ether1", "net.if.in[1]", "0", "bps")),
            ("R", new ItemInfo("1", "Entrada ether2", "net.if.in[2]", "0", "bps")),
            ("R", new ItemInfo("1", "Saída ether1", "net.if.out[1]", "0", "bps")),
        };
        var result = ZabbixMap.UI.Dialogs.LinkAsync(owner, link, items, expressionMacros: true);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(owner.OwnedWindows);
        var pickers = dialog.GetVisualDescendants().OfType<SearchDropDown>().ToList();
        Assert.Equal(["R: Entrada ether1", "R: Saída ether1"], pickers.Select(p => p.SelectedItem!.ToString()));
        var labelBox = dialog.GetVisualDescendants().OfType<TextBox>().Single(t => t.AcceptsReturn);
        Assert.Equal(Label, labelBox.Text);

        pickers[0].SelectedItem = pickers[0].Items[1];
        if (Environment.GetEnvironmentVariable("ZABBIXMAP_LINK_SHOT") is { } path)
        {
            pickers[0].Button.Flyout!.ShowAt(pickers[0].Button);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(pickers[0].SelectedItem, pickers[0].List.SelectedItem);
            dialog.CaptureRenderedFrame()!.Save(path, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            pickers[0].Button.Flyout!.Hide();
            var color = dialog.GetVisualDescendants().OfType<ColorEditor>().Single();
            color.Button.Flyout!.ShowAt(color.Button);
            Dispatcher.UIThread.RunJobs();
            dialog.CaptureRenderedFrame()!.Save(path + ".cor.png", new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            color.Button.Flyout!.Hide();
        }
        dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK")).RaiseEvent(new(Button.ClickEvent));

        Assert.True(await result);
        Assert.Equal(Label.Replace("in[1]", "in[2]"), link.Label);
        Assert.Equal("000000", link.Color);
    }

    static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void SearchDropDown_FiltersByWords_AndPicksWithEnter()
    {
        var picker = new SearchDropDown { Items = ["ASBR: ether1 in", "ASBR: ether2 in", "Core: ether2 in"] };
        var window = new Window { Content = picker, Width = 600, Height = 500 };
        window.Show();
        var changes = 0;
        picker.SelectionChanged += () => changes++;

        picker.Button.Flyout!.ShowAt(picker.Button);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(4, picker.List.ItemCount);
        picker.Search.Focus();
        window.KeyTextInput("core ETHER2");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Core: ether2 in"], picker.List.Items.Cast<object>());

        Press(window, PhysicalKey.Enter);
        Assert.Equal("Core: ether2 in", picker.SelectedItem);
        Assert.Equal(1, changes);
        Assert.False(picker.Button.Flyout.IsOpen);
    }

    [AvaloniaFact]
    public void SearchDropDown_PicksWithOneClick_AndCanBeCleared()
    {
        var picker = new SearchDropDown { Items = ["a", "b"] };
        var window = new Window { Content = picker, Width = 600, Height = 500 };
        window.Show();

        void Choose(string text)
        {
            picker.Button.Flyout!.ShowAt(picker.Button);
            Dispatcher.UIThread.RunJobs();
            var host = TopLevel.GetTopLevel(picker.List)!;
            host.UpdateLayout();
            var row = picker.List.GetVisualDescendants().OfType<ListBoxItem>().Single(i => Equals(i.DataContext, text));
            var point = row.TranslatePoint(new(20, row.Bounds.Height / 2), host)!.Value;
            host.MouseDown(point, MouseButton.Left);
            host.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        Choose("b");
        Assert.Equal("b", picker.SelectedItem);
        Choose("(nenhum)");
        Assert.Null(picker.SelectedItem);
    }

    [AvaloniaFact]
    public void ColorEditor_SyncsCodeAndSliders()
    {
        var editor = new ColorEditor { Color = "00CC00" };
        new Window { Content = editor }.Show();
        Assert.Equal(0xCC, editor.Green.Value);

        editor.Red.Value = 255;
        Assert.Equal("FFCC00", editor.Color);
        Assert.Equal("FFCC00", editor.Hex.Text);

        editor.Hex.Text = "#2f7de1";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("2F7DE1", editor.Color);
        Assert.Equal(0x2F, editor.Red.Value);

        // Half-typed codes are ignored.
        editor.Hex.Text = "2F7";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("2F7DE1", editor.Color);
    }
}
