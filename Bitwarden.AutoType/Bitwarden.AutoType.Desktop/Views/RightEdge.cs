using System.Windows;
using System.Windows.Controls.Primitives;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>Opens a list below its box, or above it where there is no room, so that both end at the same place on the right.</summary>
public static class RightEdge
{
    public static readonly DependencyProperty IsSharedProperty =
        DependencyProperty.RegisterAttached("IsShared", typeof(bool), typeof(RightEdge), new PropertyMetadata(false, OnChanged));

    public static bool GetIsShared(DependencyObject popup) => (bool)popup.GetValue(IsSharedProperty);

    public static void SetIsShared(DependencyObject popup, bool value) => popup.SetValue(IsSharedProperty, value);

    private static void OnChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is Popup popup && e.NewValue is true)
        {
            popup.Placement = PlacementMode.Custom;
            popup.CustomPopupPlacementCallback = (list, box, _) =>
            [
                new CustomPopupPlacement(new Point(box.Width - list.Width, box.Height), PopupPrimaryAxis.Horizontal),
                new CustomPopupPlacement(new Point(box.Width - list.Width, -list.Height), PopupPrimaryAxis.Horizontal),
            ];
        }
    }
}
