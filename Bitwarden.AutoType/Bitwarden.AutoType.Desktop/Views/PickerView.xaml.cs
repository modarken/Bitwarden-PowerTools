using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Bitwarden.AutoType.Desktop.Services;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>Shows something only when there is a value: true, a number above zero, or a text that is not empty.</summary>
public sealed class ShownWhenConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is null or false or 0 or "" ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>The name of a piece in the menu "More".</summary>
public sealed class PieceNameConverter : IValueConverter
{
    public static readonly PieceNameConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is Piece { Kind: PieceKind.Field, Field: { } name } ? name : "Previous password";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public partial class PickerView : UserControl
{
    private readonly PickerViewModel _model;

    public PickerView(PickerViewModel model)
    {
        _model = model;
        DataContext = model;
        InitializeComponent();
        model.PropertyChanged += OnModelChanged;
        ShowWords();
    }

    /// <summary>The keyboard always stays in the search. The marked login is not focused, only drawn.</summary>
    public void TakeKeyboard() => Keyboard.Focus(Search);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        e.Handled = _model.Press(e.Key, Keyboard.Modifiers);
    }

    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        e.Handled = _model.IsDeaf || _model.IsMoreOpen;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PickerViewModel.Say))
        {
            ShowWords();
        }
        else if (e.PropertyName == nameof(PickerViewModel.Marked) && _model.Marked is { } marked)
        {
            // The line is there only after the next layout.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => (List.ItemContainerGenerator.ContainerFromItem(marked) as FrameworkElement)?.BringIntoView());
            Speak(marked);
        }
        else if (e.PropertyName == nameof(PickerViewModel.MarkedMore) && _model.MarkedMore < _model.More.Count)
        {
            MoreList.ScrollIntoView(_model.More[_model.MarkedMore]);
        }
    }

    private void ShowWords()
    {
        Say.Inlines.Clear();
        foreach (var part in _model.Say)
        {
            var run = new Run(part.Text);
            if (part.IsStrong)
            {
                run.FontWeight = FontWeights.SemiBold;
                run.SetResourceReference(TextElement.ForegroundProperty, "Brush.Text");
            }

            Say.Inlines.Add(run);
        }
    }

    private void Speak(PickerItem item)
    {
        var words = string.Join(", ", new[] { item.Name, item.User, item.AsksForMasterPassword ? "asks for your master password" : item.Origin }.Where(word => word.Length > 0));
        UIElementAutomationPeer.FromElement(Search)?.RaiseNotificationEvent(AutomationNotificationKind.ItemAdded, AutomationNotificationProcessing.MostRecent, words, "AutoTypeMarked");
    }

    private void Row_Click(object sender, MouseButtonEventArgs e) => _model.Click((PickerItem)((FrameworkElement)sender).DataContext);

    private void Piece_Click(object sender, MouseButtonEventArgs e) => _model.Click((PieceChoice)((FrameworkElement)sender).DataContext);

    private void More_Click(object sender, MouseButtonEventArgs e) => _model.ClickMore((Piece)((FrameworkElement)sender).DataContext);
}
