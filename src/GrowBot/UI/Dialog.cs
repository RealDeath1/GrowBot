using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>A GrowBot window on top of the main one: heading, content, and buttons at the bottom right.</summary>
internal class Dialog : Window
{
    protected Dialog(string title)
    {
        (Title, Icon, Background) = (title, Ui.AppIcon, C.Surface);
        (SizeToContent, CanResize, ShowInTaskbar) = (SizeToContent.WidthAndHeight, false, false);
        (CanMinimize, CanMaximize) = (false, false);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
    }

    protected void Fill(string heading, string? below, Control body, Control buttons, Control? besideHeading = null)
    {
        Control head = Ui.Label(heading, 22, bold: true);
        if (besideHeading is not null) head = Ui.Sides(head, besideHeading);
        var top = Ui.Column(6, head);
        if (below is not null) top.Children.Add(Ui.Wrapped(below, 12.5, width: 760));
        Content = new Border
        {
            Padding = new Thickness(24, 20),
            Child = Ui.Rows("Auto,*,Auto", top, body.Margin(0, 16, 0, 20), buttons),
        };
    }

    protected static StackPanel Buttons(params Control[] buttons) => Ui.Row(8, buttons).Right();

    /// <summary>A small window with a message. True when the first button was pressed.</summary>
    public static async Task<bool> Ask(Window owner, string heading, string text, string yes, string? no = "Cancel", bool danger = false)
    {
        var d = new Dialog(AppInfo.Name);
        var buttons = Buttons();
        if (no is not null) buttons.Children.Add(Ui.Button(no, () => d.Close(false), "quiet"));
        buttons.Children.Add(Ui.Button(yes, () => d.Close(true), danger ? "halt" : "go"));
        d.Fill(heading, null, Ui.Wrapped(text, 13, width: 420), buttons);
        d.MinWidth = 340;
        return await d.ShowDialog<bool?>(owner) == true;
    }

    public static Task Tell(Window owner, string heading, string text) => Ask(owner, heading, text, "OK", no: null);
}

/// <summary>A table of settings: name, control, and a hint.</summary>
internal sealed class Form : Grid
{
    public Form() => ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*");

    public TextBlock Add(string name, Control control, string hint)
    {
        var row = RowDefinitions.Count;
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var label = Ui.Label(name).Margin(0, 7, 16, 7);
        control.Margin = new Thickness(0, 4, 14, 4);
        var note = Ui.Wrapped(hint, 11.5, C.Faint, 380);
        note.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        foreach (var (c, col) in new (Control, int)[] { (label, 0), (control, 1), (note, 2) })
        {
            SetRow(c, row);
            SetColumn(c, col);
            Children.Add(c);
        }
        return note;
    }
}
