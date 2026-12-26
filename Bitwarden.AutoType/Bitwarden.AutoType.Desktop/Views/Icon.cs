using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Bitwarden.AutoType.Desktop.Views;

public enum IconKind
{
    None,
    Attention,
    Box,
    Check,
    Close,
    CloudOff,
    Copy,
    Down,
    Exclamation,
    Exit,
    Home,
    Info,
    Key,
    List,
    Lock,
    Maximize,
    Minimize,
    Pause,
    Search,
    Sync,
    Target,
    Update,
    User,
    Window,
}

/// <summary>A drawing of lines on a field of 24 x 24, in the colour of the text around it.</summary>
public sealed class Icon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(IconKind), typeof(Icon), new FrameworkPropertyMetadata(IconKind.None, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Icon), new FrameworkPropertyMetadata(16d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(
        nameof(Line), typeof(double), typeof(Icon), new FrameworkPropertyMetadata(1.8, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Icon));

    private static readonly Dictionary<IconKind, Geometry> Drawings = [];

    public IconKind Kind { get => (IconKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    /// <summary>How thick the lines are, on the field of 24 x 24.</summary>
    public double Line { get => (double)GetValue(LineProperty); set => SetValue(LineProperty, value); }

    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Kind == IconKind.None)
        {
            return;
        }

        var pen = new Pen(Foreground, Line) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        drawingContext.PushTransform(new ScaleTransform(Size / 24, Size / 24));
        drawingContext.DrawGeometry(null, pen, GetDrawing(Kind));
        drawingContext.Pop();
    }

    private static Geometry GetDrawing(IconKind kind)
    {
        if (!Drawings.TryGetValue(kind, out var drawing))
        {
            drawing = Geometry.Parse(GetPath(kind));
            drawing.Freeze();
            Drawings[kind] = drawing;
        }

        return drawing;
    }

    private static string GetPath(IconKind kind) => kind switch
    {
        IconKind.Attention => "M3 12a9 9 0 1 0 18 0a9 9 0 1 0 -18 0zM12 7.5v5M12 16.2h.01",
        IconKind.Box => "M4 8v11a1.5 1.5 0 0 0 1.5 1.5h13A1.5 1.5 0 0 0 20 19V8M3.5 3.5h17a1 1 0 0 1 1 1v2.5a1 1 0 0 1 -1 1h-17a1 1 0 0 1 -1 -1v-2.5a1 1 0 0 1 1 -1zM10 12h4",
        IconKind.Check => "M20 6 9 17l-5-5",
        IconKind.Close => "M18 6 6 18M6 6l12 12",
        IconKind.CloudOff => "M3 3l18 18M6 8.5A6 6 0 0 0 7 19h10.5M20.5 16.5A4.5 4.5 0 0 0 17 10h-1.3A7 7 0 0 0 10 5.2",
        IconKind.Copy => "M11 9h7a2 2 0 0 1 2 2v7a2 2 0 0 1 -2 2h-7a2 2 0 0 1 -2 -2v-7a2 2 0 0 1 2 -2zM5 15a1.5 1.5 0 0 1-1-1.4V5.5A1.5 1.5 0 0 1 5.5 4h8.1A1.5 1.5 0 0 1 15 5",
        IconKind.Down => "M6 9l6 6 6-6",
        IconKind.Exclamation => "M12 4v9.5M12 19h.01",
        IconKind.Exit => "M14 4h4.5A1.5 1.5 0 0 1 20 5.5v13a1.5 1.5 0 0 1-1.5 1.5H14M10 16l-4-4 4-4M6 12h9",
        IconKind.Home => "M4 11.5 12 4l8 7.5M6 10v9.5h12V10",
        IconKind.Info => "M3 12a9 9 0 1 0 18 0a9 9 0 1 0 -18 0zM12 16.5v-5M12 8h.01",
        IconKind.Key => "M5.5 6h13a2.5 2.5 0 0 1 2.5 2.5v7a2.5 2.5 0 0 1 -2.5 2.5h-13a2.5 2.5 0 0 1 -2.5 -2.5v-7a2.5 2.5 0 0 1 2.5 -2.5zM7 10h.01M11 10h.01M15 10h.01M8 14h8",
        IconKind.List => "M8 6h12M8 12h12M8 18h12M4 6h.01M4 12h.01M4 18h.01",
        IconKind.Lock => "M8 11V8a4 4 0 0 1 8 0v3M7 11h10a2 2 0 0 1 2 2v5.5a2 2 0 0 1 -2 2h-10a2 2 0 0 1 -2 -2v-5.5a2 2 0 0 1 2 -2z",
        IconKind.Maximize => "M7 5.5h10a1.5 1.5 0 0 1 1.5 1.5v10a1.5 1.5 0 0 1 -1.5 1.5h-10a1.5 1.5 0 0 1 -1.5 -1.5v-10a1.5 1.5 0 0 1 1.5 -1.5z",
        IconKind.Minimize => "M5 12h14",
        IconKind.Pause => "M9 7v10M15 7v10",
        IconKind.Search => "M4 11a7 7 0 1 0 14 0a7 7 0 1 0 -14 0zM20 20l-4-4",
        IconKind.Sync => "M20 11a8 8 0 0 0-14.5-3.5L3 10M3 4v6h6M4 13a8 8 0 0 0 14.5 3.5L21 14M21 20v-6h-6",
        IconKind.Target => "M4 12a8 8 0 1 0 16 0a8 8 0 1 0 -16 0zM10 12a2 2 0 1 0 4 0a2 2 0 1 0 -4 0zM12 2v4M12 18v4M2 12h4M18 12h4",
        IconKind.Update => "M12 4v11M7 10.5l5 5 5-5M5 20h14",
        IconKind.User => "M8 8a4 4 0 1 0 8 0a4 4 0 1 0 -8 0zM4.5 20.5a7.5 7.5 0 0 1 15 0",
        IconKind.Window => "M5 4.5h14a2 2 0 0 1 2 2v11a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-11a2 2 0 0 1 2 -2zM3 9h18",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
