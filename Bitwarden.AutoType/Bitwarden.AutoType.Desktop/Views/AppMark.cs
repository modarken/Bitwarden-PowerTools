using System.Windows;
using System.Windows.Media;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>The icon of the program: a key cap with two typed dots and the text cursor, on a field of 32 x 32.</summary>
public sealed class AppMark : FrameworkElement
{
    public double Size { get; init; } = 18;

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override void OnRender(DrawingContext drawingContext) => Draw(drawingContext, Size);

    public static void Draw(DrawingContext context, double size)
    {
        static Brush Paint(byte red, byte green, byte blue) => new SolidColorBrush(Color.FromRgb(red, green, blue));

        context.PushTransform(new ScaleTransform(size / 32, size / 32));
        context.DrawRoundedRectangle(Paint(0x13, 0x4A, 0x33), null, new Rect(2, 3, 28, 27), 7, 7);
        context.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(0x2F, 0x8F, 0x66), Color.FromRgb(0x1F, 0x74, 0x50), 90), null, new Rect(2, 2, 28, 24.5), 7, 7);
        context.DrawEllipse(Brushes.White, null, new Point(10, 14.25), 2.3, 2.3);
        context.DrawEllipse(Brushes.White, null, new Point(16.2, 14.25), 2.3, 2.3);
        context.DrawRoundedRectangle(Brushes.White, null, new Rect(21.3, 8.5, 2.2, 11.5), 1.1, 1.1);
        context.Pop();
    }
}