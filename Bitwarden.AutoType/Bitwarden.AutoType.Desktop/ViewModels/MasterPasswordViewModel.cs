using System;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Bitwarden.AutoType.Desktop;

/// <summary>The box that asks for the master password.</summary>
public sealed partial class MasterPasswordViewModel(MasterPasswordQuestion question) : ObservableObject
{
    private bool _isDone;

    public string Heading => question.Heading;

    public string Text => question.Text;

    [ObservableProperty]
    private bool _isChecking;

    [ObservableProperty]
    private bool _wasWrong;

    /// <summary>The box is over. Null when the user closed it.</summary>
    public event EventHandler<MasterPasswordAnswer?>? Finished;

    public async Task TryAsync(string password)
    {
        if (IsChecking || _isDone)
        {
            return;
        }

        IsChecking = true;
        WasWrong = false;
        MasterPasswordAnswer answer;
        try
        {
            answer = await question.Check(password);
        }
        catch (Exception)
        {
            // Its text could say something about the password.
            answer = MasterPasswordAnswer.CannotCheck;
        }

        IsChecking = false;
        if (answer == MasterPasswordAnswer.Wrong && question.MayTryAgain())
        {
            WasWrong = true;
            return;
        }

        Finish(answer);
    }

    public void Cancel() => Finish(null);

    private void Finish(MasterPasswordAnswer? answer)
    {
        if (!_isDone)
        {
            _isDone = true;
            Finished?.Invoke(this, answer);
        }
    }
}
