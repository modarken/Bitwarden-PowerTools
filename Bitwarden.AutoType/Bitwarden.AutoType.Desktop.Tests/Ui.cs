using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Bitwarden.AutoType.Desktop.Helpers;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>
/// One thread for everything that is drawn. It belongs to a desktop of its own that nobody sees, so that no window of a
/// test can come up on the screen or take the keyboard. Nothing is drawn with the graphics card.
/// </summary>
public static class Ui
{
    private static readonly Lazy<Dispatcher> Thread = new(Start);
    private static readonly TaskCompletionSource<Dispatcher> Ready = new();

    /// <summary>Kept, because Windows calls it.</summary>
    private static readonly ThreadBody Body = Work;
    private static readonly string DesktopName = $"autotype-tests-{Environment.ProcessId}";
    private static ThemeService? _themes;

    /// <summary>One test at a time: a window of another one would take the keyboard while this one lets its windows settle.</summary>
    private static readonly Lock Turn = new();

    /// <summary>The name of the desktop that nobody sees, for a program that a test starts.</summary>
    public static string GetDesktop()
    {
        _ = Thread.Value;
        return DesktopName;
    }

    public static void Run(Action action) => Run(() =>
    {
        action();
        return true;
    });

    public static T Run<T>(Func<T> action)
    {
        if (Thread.Value.CheckAccess())
        {
            return action();
        }

        lock (Turn)
        {
            return Thread.Value.Invoke(action);
        }
    }

    /// <summary>Lets the windows do what they have put off.</summary>
    public static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    public static void Use(Look look) => _themes!.Use(look);

    /// <summary>
    /// Draws a view in memory, in both looks, and checks that no text reaches over its edge. The pictures are kept only
    /// when AUTOTYPE_PICTURES names a folder.
    /// </summary>
    /// <param name="then">What happens in the view before the picture. It returns what lies in a window of its own above it.</param>
    public static void Draw(string name, Func<FrameworkElement> create, double? width = null, double? height = null, double scale = 1.5, Func<FrameworkElement, FrameworkElement?>? then = null)
    {
        Run(() =>
        {
            foreach (var look in new[] { Look.Light, Look.Dark })
            {
                Use(look);
                var view = create();
                var sheet = new Border { Child = new System.Windows.Documents.AdornerDecorator { Child = view }, UseLayoutRounding = true };
                System.Windows.Documents.TextElement.SetFontFamily(sheet, new FontFamily("Segoe UI Variable Text, Segoe UI"));
                System.Windows.Documents.TextElement.SetFontSize(sheet, 14);
                TextOptions.SetTextFormattingMode(sheet, TextFormattingMode.Display);
                sheet.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Brush.Text");
                sheet.SetResourceReference(Border.BackgroundProperty, "Brush.Background");
                var room = new Size(width ?? double.PositiveInfinity, height ?? double.PositiveInfinity);
                using var source = new HwndSource(new HwndSourceParameters("picture") { WindowStyle = 0 }) { RootVisual = sheet };
                for (var i = 0; i < 2; i++)
                {
                    sheet.Measure(room);
                    sheet.Arrange(new Rect(0, 0, width ?? sheet.DesiredSize.Width, height ?? sheet.DesiredSize.Height));
                    Settle();
                }

                FrameworkElement? above = null;
                if (then is not null)
                {
                    ShowFocus(true);
                    above = then(view);
                    Settle();
                    ShowFocus(false);
                }

                CheckText(sheet, sheet, $"{name}, {look}");
                CheckColors(sheet, look, name);
                CheckButtons(sheet, name);
                if (Environment.GetEnvironmentVariable("AUTOTYPE_PICTURES") is { Length: > 0 } folder)
                {
                    Save(sheet, above, scale, Path.Combine(folder, $"{name}-{look}.png".ToLowerInvariant()));
                    if (scale > 1)
                    {
                        Save(sheet, above, 1, Path.Combine(folder, $"{name}-{look}-100.png".ToLowerInvariant()));
                    }
                }
            }
        });
    }

    public static IEnumerable<T> Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (var below in Find<T>(child))
            {
                yield return below;
            }
        }
    }

    public static IEnumerable<string> Texts(DependencyObject root) => Find<TextBlock>(root).Where(text => text.IsVisible).Select(text => text.Text);

    private static void CheckText(FrameworkElement sheet, DependencyObject root, string name)
    {
        var whole = new Rect(-0.5, -0.5, sheet.ActualWidth + 1, sheet.ActualHeight + 1);
        foreach (var text in Find<TextBlock>(root).Where(text => text.IsVisible && text.ActualWidth > 0))
        {
            var isScrolled = false;
            for (DependencyObject? parent = text; parent is not null; parent = VisualTreeHelper.GetParent(parent))
            {
                isScrolled |= parent is ScrollViewer { ScrollableHeight: > 0 };
            }

            var bounds = text.TransformToAncestor(sheet).TransformBounds(new Rect(text.RenderSize));
            Xunit.Assert.True(isScrolled || whole.Contains(bounds), $"“{text.Text}” reaches over the edge in {name}: {bounds}");
            Xunit.Assert.True(isScrolled || text.TextTrimming != TextTrimming.None || text.DesiredSize.Height <= text.ActualHeight + text.Margin.Top + text.Margin.Bottom + 1, $"“{text.Text}” is cut off in {name}.");
        }
    }

    /// <summary>A button without words and without a name is one that should not be there.</summary>
    private static void CheckButtons(DependencyObject root, string name)
    {
        foreach (var button in Find<Button>(root).Where(button => button.IsVisible))
        {
            var isNamed = Texts(button).Any(text => text.Length > 0) || System.Windows.Automation.AutomationProperties.GetName(button).Length > 0;
            Xunit.Assert.True(isNamed, $"There is an empty button in {name}.");
        }
    }

    /// <summary>A control of WPF that brings its own black text is easy to miss in the light look.</summary>
    private static void CheckColors(DependencyObject root, Look look, string name)
    {
        var colors = ThemeService.Load(look).Values.OfType<SolidColorBrush>().Select(brush => brush.Color).ToHashSet();
        foreach (var text in Find<TextBlock>(root).Where(text => text.IsVisible && text.ActualWidth > 0))
        {
            Xunit.Assert.True(text.Foreground is SolidColorBrush brush && colors.Contains(brush.Color), $"“{text.Text}” has a color of its own in {name}, {look}: {text.Foreground}.");
        }
    }

    /// <summary>WPF draws the frame only after a key was pressed, and there is no keyboard on this desktop.</summary>
    private static void ShowFocus(bool isAlways)
    {
        typeof(System.Windows.Input.KeyboardNavigation).GetProperty("AlwaysShowFocusVisual", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.SetValue(null, isAlways);
    }

    private static void Save(FrameworkElement sheet, FrameworkElement? above, double scale, string file)
    {
        var picture = new RenderTargetBitmap((int)Math.Ceiling(sheet.ActualWidth * scale), (int)Math.Ceiling(sheet.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(sheet);
        if (above is not null)
        {
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawRectangle(new VisualBrush(above) { Stretch = Stretch.None }, null, new Rect(sheet.PointFromScreen(above.PointToScreen(default)), above.RenderSize));
            }

            picture.Render(visual);
        }

        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    /// <summary>
    /// A thread of .NET for windows owns a hidden window from the start, and Windows then refuses another desktop. So the
    /// thread is made by Windows and gets everything afterwards.
    /// </summary>
    private static Dispatcher Start()
    {
        if (CreateThread(IntPtr.Zero, 0, Body, IntPtr.Zero, 0, out _) == IntPtr.Zero)
        {
            throw new System.ComponentModel.Win32Exception();
        }

        return Ready.Task.GetAwaiter().GetResult();
    }

    private static uint Work(IntPtr nothing)
    {
        try
        {
            const uint AllRights = 0x01FF;
            var desktop = CreateDesktop(DesktopName, null, IntPtr.Zero, 0, AllRights, IntPtr.Zero);
            if (desktop == IntPtr.Zero || !SetThreadDesktop(desktop))
            {
                throw new System.ComponentModel.Win32Exception();
            }

            Marshal.ThrowExceptionForHR(OleInitialize(IntPtr.Zero));
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            _themes = new ThemeService(application.Resources);
            _themes.Use(Look.Light);
            Ready.SetResult(Dispatcher.CurrentDispatcher);
        }
        catch (Exception e)
        {
            Ready.SetException(e);
            return 1;
        }

        Dispatcher.Run();
        return 0;
    }

    private delegate uint ThreadBody(IntPtr argument);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateThread(IntPtr security, nuint stack, ThreadBody body, IntPtr argument, uint flags, out uint id);

    [DllImport("ole32.dll")]
    private static extern int OleInitialize(IntPtr reserved);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, string? device, IntPtr mode, uint flags, uint access, IntPtr security);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadDesktop(IntPtr desktop);
}
