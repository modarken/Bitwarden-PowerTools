using System.Windows;
using System.Windows.Controls;

namespace Bitwarden.AutoType.Desktop.Views;

public partial class MasterPasswordView : UserControl
{
    private readonly MasterPasswordViewModel _model;

    public MasterPasswordView(MasterPasswordViewModel model)
    {
        _model = model;
        DataContext = model;
        InitializeComponent();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.IsChecking))
            {
                Password.IsEnabled = Type.IsEnabled = !model.IsChecking;
                if (!model.IsChecking)
                {
                    TakeKeyboard();
                }
            }
        };
    }

    public void TakeKeyboard() => Password.Focus();

    private async void Type_Click(object sender, RoutedEventArgs e)
    {
        var password = Password.Password;
        Password.Clear();
        await _model.TryAsync(password);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _model.Cancel();
}
