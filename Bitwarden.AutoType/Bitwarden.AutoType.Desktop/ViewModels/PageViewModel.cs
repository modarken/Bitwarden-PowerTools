using System;
using Bitwarden.AutoType.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bitwarden.AutoType.Desktop;

/// <summary>What all pages of the window have.</summary>
public abstract class PageViewModel : ObservableObject
{
    protected PageViewModel(AppState state, Action<AppAction> run)
    {
        State = state;
        RunCommand = new RelayCommand<AppAction>(run);
        state.Changed += (_, _) => Refresh();
    }

    public AppState State { get; }

    /// <summary>Does what a button of a state says.</summary>
    public IRelayCommand<AppAction> RunCommand { get; }

    /// <summary>The page is opened, or something it shows has changed.</summary>
    public virtual void Refresh() => OnPropertyChanged(string.Empty);

    /// <summary>The user goes to another page or closes the window.</summary>
    public virtual void Leave()
    {
    }
}