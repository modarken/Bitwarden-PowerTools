using System;
using System.Threading;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>Where notes appear. Tests put a recorder in its place.</summary>
public interface INoteScreen
{
    /// <summary>The user closed the note, with a button or without one.</summary>
    event EventHandler<NoteButton?>? Answered;

    /// <summary>False when something covers the note.</summary>
    bool IsOnTop { get; }

    /// <summary>The mouse is over the note, or it has the keyboard.</summary>
    bool IsInUse { get; }

    /// <summary>Shows it in place of the one before, without taking the keyboard.</summary>
    void Show(Note note, ScreenPlace place);

    void TakeKeyboard();

    void Close();
}

/// <summary>Shows a message of Windows near the clock.</summary>
public interface INotifier
{
    void Notify(string title, string text, Action onClick);
}

/// <summary>
/// One note at a time. A normal one goes after eight seconds. When the user presses the hotkey again and the answer is
/// the same, the note that is open gets the keyboard instead of a second one.
/// </summary>
public sealed class NoteService
{
    public static readonly TimeSpan ShownFor = TimeSpan.FromSeconds(8);

    /// <summary>A window needs a moment until it is drawn.</summary>
    public static readonly TimeSpan LookAfter = TimeSpan.FromMilliseconds(400);

    private readonly INoteScreen _screen;
    private readonly INotifier _notifier;
    private readonly TimeProvider _clock;
    private readonly Action<Action> _runLater;
    private Note? _open;
    private ITimer? _end;
    private ITimer? _look;

    /// <param name="runLater">Runs something on the thread of the windows. A timer needs it.</param>
    public NoteService(INoteScreen screen, INotifier notifier, TimeProvider clock, Action<Action> runLater)
    {
        _screen = screen;
        _notifier = notifier;
        _clock = clock;
        _runLater = runLater;
        _screen.Answered += (_, button) =>
        {
            Forget();
            button?.Run?.Invoke();
        };
    }

    public void Show(Note note, ScreenPlace place)
    {
        if (_open?.SaysTheSameAs(note) == true)
        {
            _screen.TakeKeyboard();
        }
        else
        {
            ShowNew(note, place);
        }

        note = _open!;
        if (note.Fallback is { } fallback)
        {
            _look?.Dispose();
            _look = After(LookAfter, note, () =>
            {
                if (!_screen.IsOnTop)
                {
                    _notifier.Notify(note.Title, fallback, () => ShowNew(note, new ScreenPlace(IntPtr.Zero, IsAtClock: true)));
                }
            });
        }
    }

    public void Close()
    {
        Forget();
        _screen.Close();
    }

    private void ShowNew(Note note, ScreenPlace place)
    {
        Forget();
        _open = note;
        _screen.Show(note, place);
        if (!note.IsStrong)
        {
            _end = After(ShownFor, note, CloseWhenUnused);
        }
    }

    private void CloseWhenUnused()
    {
        if (_screen.IsInUse)
        {
            _end = After(ShownFor, _open!, CloseWhenUnused);
            return;
        }

        Close();
    }

    /// <summary>Does nothing when the note is gone by then.</summary>
    private ITimer After(TimeSpan time, Note note, Action action)
    {
        return _clock.CreateTimer(_ => _runLater(() =>
        {
            if (ReferenceEquals(_open, note))
            {
                action();
            }
        }), null, time, Timeout.InfiniteTimeSpan);
    }

    private void Forget()
    {
        _open = null;
        _end?.Dispose();
        _look?.Dispose();
    }
}
