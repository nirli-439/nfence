using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NFence;

public static class Dialogs
{
    /// <summary>Small modal text prompt. Returns null when cancelled.</summary>
    public static string? Prompt(string title, string label, string initial)
    {
        var box = new TextBox { Text = initial, Margin = new Thickness(0, 8, 0, 14), Padding = new Thickness(4, 3, 4, 3), FontSize = 13 };
        var ok = new Button { Content = "OK", Width = 84, IsDefault = true, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(0, 3, 0, 3) };
        var cancel = new Button { Content = "Cancel", Width = 84, IsCancel = true, Padding = new Thickness(0, 3, 0, 3) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, FontSize = 13 });
        panel.Children.Add(box);
        panel.Children.Add(buttons);

        var win = new Window
        {
            Title = title,
            Content = panel,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Topmost = true,
            ShowInTaskbar = false,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
        };
        ok.Click += (_, _) => win.DialogResult = true;
        win.Loaded += (_, _) => { win.Activate(); box.Focus(); box.SelectAll(); Keyboard.Focus(box); };
        return win.ShowDialog() == true ? box.Text.Trim() : null;
    }
}
