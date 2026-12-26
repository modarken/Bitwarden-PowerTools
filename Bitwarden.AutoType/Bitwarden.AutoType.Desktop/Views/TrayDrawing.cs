using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Bitwarden.AutoType.Desktop.Services;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>The icon at the clock, drawn on a field of 16 x 16. The shape tells the state too, not only the colour.</summary>
public static class TrayDrawing
{
    private static readonly Color Red = Color.FromRgb(0xD1, 0x34, 0x38);

    public static void Draw(DrawingContext context, TrayMark mark, double size, bool isTaskbarDark)
    {
        var line = new SolidColorBrush(isTaskbarDark ? Colors.White : Color.FromRgb(0x1A, 0x1D, 0x1B));
        context.PushTransform(new ScaleTransform(size / 16, size / 16));
        if (mark == TrayMark.Off)
        {
            var stroke = new LineGeometry(new Point(2.5, 14), new Point(13.5, 2));
            var frame = new RectangleGeometry(new Rect(1.6, 3.6, 12.8, 8.8), 2.2, 2.2).GetWidenedPathGeometry(new Pen(line, 1.2));
            context.PushOpacity(0.85);
            context.DrawGeometry(line, null, new CombinedGeometry(GeometryCombineMode.Exclude, frame, stroke.GetWidenedPathGeometry(new Pen(line, 3.4))));
            context.DrawGeometry(null, new Pen(line, 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, stroke);
            context.Pop();
        }
        else
        {
            var holes = new GeometryGroup { FillRule = FillRule.Nonzero };
            holes.Children.Add(new EllipseGeometry(new Point(4.7, 8), 1.15, 1.15));
            holes.Children.Add(new EllipseGeometry(new Point(7.9, 8), 1.15, 1.15));
            holes.Children.Add(new RectangleGeometry(new Rect(10.4, 5.3, 1.3, 5.4), 0.5, 0.5));
            if (mark != TrayMark.None)
            {
                holes.Children.Add(new EllipseGeometry(new Point(12, 11.9), 4.7, 4.7));
            }

            context.DrawGeometry(line, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(1, 3, 14, 10), 2.6, 2.6), holes));
        }

        if (mark == TrayMark.Waiting)
        {
            var amber = isTaskbarDark ? Color.FromRgb(0xF5, 0xB9, 0x4A) : Color.FromRgb(0xA8, 0x62, 0x00);
            context.DrawEllipse(null, new Pen(new SolidColorBrush(amber), 1.7), new Point(12, 11.9), 2.7, 2.7);
        }
        else if (mark == TrayMark.Attention)
        {
            context.DrawEllipse(new SolidColorBrush(Red), null, new Point(12, 11.9), 3.8, 3.8);
            context.DrawRoundedRectangle(Brushes.White, null, new Rect(11.4, 9.6, 1.2, 2.7), 0.4, 0.4);
            context.DrawEllipse(Brushes.White, null, new Point(12, 13.7), 0.72, 0.72);
        }

        context.Pop();
    }

    public static RenderTargetBitmap Render(int size, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            draw(context);
        }

        var picture = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        return picture;
    }

    /// <summary>For the icon at the clock, which is not a part of WPF.</summary>
    public static System.Drawing.Icon CreateIcon(TrayMark mark, int size, bool isTaskbarDark)
    {
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(Render(size, context => Draw(context, mark, size, isTaskbarDark))) } };
        using var stream = new MemoryStream();
        encoder.Save(stream);
        using var bitmap = new System.Drawing.Bitmap(stream);
        var handle = bitmap.GetHicon();
        try
        {
            // The copy owns its handle, the first one does not.
            return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(handle).Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);
}