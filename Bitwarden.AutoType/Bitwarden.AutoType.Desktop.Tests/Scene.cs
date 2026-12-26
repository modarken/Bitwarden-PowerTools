using System.Windows;
using System.Windows.Controls;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>Made-up programs for the pictures of the README. No real program is shown.</summary>
internal static class Scene
{
    public const double Width = 900;
    public const double Height = 560;

    /// <param name="cover">What VaultHand shows in the middle of the window.</param>
    /// <param name="note">What it shows in the corner.</param>
    public static FrameworkElement Create(string title, string headline, string user = "", string password = "", UIElement? cover = null, UIElement? note = null, string[]? keys = null, string caption = "")
    {
        var form = new StackPanel { Width = 420, Margin = new Thickness(0, 32, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center };
        form.Children.Add(Text(headline, "Text.Heading1", new Thickness(0, 0, 0, 12)));
        form.Children.Add(Text("User name", "Text", new Thickness(0, 0, 0, 4)));
        form.Children.Add(Field(user, isActive: password.Length == 0));
        form.Children.Add(Text("Password", "Text", new Thickness(0, 16, 0, 4)));
        form.Children.Add(Field(password, isActive: password.Length > 0));
        return Create(title, form, cover, note, keys, caption);
    }

    public static FrameworkElement Create(string title, UIElement content, UIElement? cover = null, UIElement? note = null, string[]? keys = null, string caption = "")
    {
        var bar = Box(Text(title, "Text", default), "Brush.SurfaceLow", new Thickness(0, 0, 0, 1), new Thickness(16, 8, 16, 8));
        DockPanel.SetDock(bar, Dock.Top);
        var room = new Grid();
        room.Children.Add(content);
        var program = new DockPanel();
        program.Children.Add(bar);
        program.Children.Add(room);
        var window = Box(program, "Brush.Surface", new Thickness(1), default);
        window.Margin = new Thickness(60, 24, 60, 72);

        var scene = new Grid { Width = Width, Height = Height };
        scene.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Bitwarden.AutoType.Desktop;component/Themes/Controls.xaml") });
        scene.Children.Add(window);
        if (cover is not null)
        {
            scene.Children.Add(new Border { Child = cover, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 48) });
        }

        if (note is not null)
        {
            scene.Children.Add(new Border { Child = note, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 24, 84) });
        }

        scene.Children.Add(Caption(keys ?? [], caption));
        return scene;
    }

    /// <summary>A field of a login, as any vault shows it.</summary>
    public static FrameworkElement CreateField(string name, string value)
    {
        var lines = new StackPanel { Width = 560, Margin = new Thickness(24, 20, 24, 24) };
        lines.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Bitwarden.AutoType.Desktop;component/Themes/Controls.xaml") });
        lines.Children.Add(Text("Ledger Desk, main books", "Text.Heading1", new Thickness(0, 0, 0, 16)));
        lines.Children.Add(Text("Text field: name", "Text.Soft", new Thickness(0, 0, 0, 4)));
        lines.Children.Add(Field(name, isActive: false));
        lines.Children.Add(Text("Value", "Text.Soft", new Thickness(0, 16, 0, 4)));
        lines.Children.Add(Field(value, isActive: false));
        return lines;
    }

    private static StackPanel Caption(string[] keys, string text)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Height = 32, Margin = new Thickness(0, 0, 0, 20) };
        foreach (var key in keys)
        {
            var cap = new Border { Child = Text(key, "Key.Text", default), Margin = new Thickness(0, 0, 8, 0) };
            cap.SetResourceReference(FrameworkElement.StyleProperty, "Key");
            line.Children.Add(cap);
        }

        var words = Text(text, "Text.Strong", new Thickness(4, 0, 0, 0));
        words.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(words);
        return line;
    }

    private static Border Field(string text, bool isActive)
    {
        var field = Box(Text(text, "Text", default), "Brush.Surface", isActive ? new Thickness(1, 1, 1, 2) : new Thickness(1), new Thickness(10, 6, 10, 6));
        field.MinHeight = 34;
        field.CornerRadius = new CornerRadius(4);
        field.SetResourceReference(Border.BorderBrushProperty, isActive ? "Brush.Accent" : "Brush.Control");
        return field;
    }

    private static Border Box(UIElement child, string background, Thickness line, Thickness padding)
    {
        var box = new Border { Child = child, BorderThickness = line, Padding = padding };
        box.SetResourceReference(Border.BackgroundProperty, background);
        box.SetResourceReference(Border.BorderBrushProperty, "Brush.Line");
        return box;
    }

    private static TextBlock Text(string text, string style, Thickness margin)
    {
        var block = new TextBlock { Text = text, Margin = margin, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(FrameworkElement.StyleProperty, style);
        return block;
    }
}
