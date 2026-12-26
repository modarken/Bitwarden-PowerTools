using System;
using System.Linq;
using System.Threading;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.Utilities;
using CommunityToolkit.Mvvm.Input;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>What the user sees and Windows owns: the window and the icon at the clock. Tests put a recorder there.</summary>
public interface IAppView : INotifier
{
    /// <summary>The user closed the window. AutoType goes on.</summary>
    event EventHandler? WindowClosed;

    /// <summary>A click on the icon. True when the window was in front at that moment.</summary>
    event EventHandler<bool>? IconClicked;

    /// <summary>A right click on the icon.</summary>
    event EventHandler? MenuAsked;

    /// <summary>Comes once, before anything is opened.</summary>
    void Use(ShellViewModel shell);

    /// <param name="page">Null for the page that was open last.</param>
    void OpenWindow(PageKind? page);

    void CloseWindow();

    /// <param name="text">What Windows shows when the mouse rests on the icon.</param>
    void ShowMark(TrayMark mark, string text);

    void ShowMenu(TrayMenuViewModel menu);

    /// <summary>Opens an address in the browser, a page of the settings of Windows or a folder.</summary>
    void OpenAddress(string address);

    /// <returns>False when another program does not let go of the clipboard.</returns>
    bool Copy(string text);

    /// <summary>The window under the mouse, while the user drags the target.</summary>
    PickedWindow? FindWindow();
}

/// <summary>What the parts below the window are.</summary>
public sealed record AppParts(
    AutoTypeViewModel AutoType,
    HotkeyService Hotkeys,
    BitwardenService Bitwarden,
    SettingsControlViewModel Account,
    UpdateService Updates,
    AutoTypeSettings Settings,
    Action<AutoTypeSettings> Save)
{
    /// <summary>What went wrong with the file of the remembered logins, or null.</summary>
    public string? PlacesNotice { get; init; }

    /// <summary>What went wrong with the files of the settings, in whole sentences, or null.</summary>
    public string? SettingsProblem { get; init; }

    /// <summary>Where the backup files of older versions are.</summary>
    public string BackupFolder { get; init; } = "";

    /// <summary>Where their copies are.</summary>
    public string BackupCopiesFolder { get; init; } = "";

    /// <summary>The user has read which backup files an installer deleted.</summary>
    public Action ForgetLostBackups { get; init; } = () => { };
}

/// <summary>
/// Brings the parts together: it makes one state out of them, shows it in the window and at the clock, and does what the
/// buttons say. Everything here runs on the thread of the windows.
/// </summary>
public sealed class AppController : IDisposable
{
    public const string RulesHelp = UpdateService.GitHubRepoUrl + "#readme";

    /// <summary>The last success changes with each sync, and the settings are not written each time.</summary>
    private static readonly TimeSpan KeepSuccessEvery = TimeSpan.FromHours(1);

    private static readonly TimeSpan LookAtTheClockEvery = TimeSpan.FromMinutes(1);

    /// <summary>Windows takes no more for the icon.</summary>
    private const int LongestIconText = 127;

    private readonly AppParts _parts;
    private readonly IAppView _view;
    private readonly Action<Action> _runLater;
    private readonly Action _exit;
    private readonly TimeProvider _clock;
    private readonly NoteService _notes;
    private readonly HotkeyNotes _hotkeyNotes;
    private readonly StatusNotifier _notifier;
    private readonly ITimer _timer;
    private readonly AccountViewModel _account;
    private readonly RulesViewModel _rules;
    private AfterAdminRestart? _afterRestart;
    private int _isUpdateQueued;
    private bool _isDisposed;

    /// <param name="runLater">Runs something on the thread of the windows, after what runs there now.</param>
    /// <param name="exit">Ends the program.</param>
    public AppController(AppParts parts, IAppView view, INoteScreen noteScreen, AdminRestart restart, Action<Action> runLater, Action exit, TimeProvider clock)
    {
        (_parts, _view, _runLater, _exit, _clock) = (parts, view, runLater, exit, clock);
        State = new AppState(clock, ReadSituation());
        _notes = new NoteService(noteScreen, view, clock, runLater);
        _hotkeyNotes = new HotkeyNotes(_notes, parts.AutoType.Places, restart, () => parts.Bitwarden.Status, Run, clock);
        _notifier = new StatusNotifier(view, clock, Run, runLater);

        Home = new HomeViewModel(State, Run, () => parts.Updates.Status, () => parts.AutoType.Places.Places.Count > 0 || parts.AutoType.Vault?.Rules.Count > 0, Turn);
        _account = new AccountViewModel(State, Run, parts.Account, question => Shell!.Question = question);
        _rules = new RulesViewModel(State, Run, () => parts.AutoType.Vault, parts.AutoType.Places, parts.Settings,
            new RuleMakerViewModel(view.FindWindow, view.Copy, () => view.OpenAddress(RulesHelp)));
        Shell = new ShellViewModel(State,
        [
            new(PageKind.Home, "Home", IconKind.Home, null, Home),
            new(PageKind.Logins, "Logins", IconKind.List, "Logins",
                new LoginsViewModel(State, Run, () => parts.AutoType.Vault, parts.AutoType.Places, parts.Settings, parts.Save, ShowAsRule, parts.PlacesNotice)),
            new(PageKind.Account, "Account", IconKind.User, null, _account),
            new(PageKind.Hotkey, "Hotkey", IconKind.Key, "Hotkey", new HotkeyViewModel(State, Run, new HotkeyChoice(parts.Hotkeys))),
            new(PageKind.Rules, "Rules", IconKind.Target, null, _rules),
            new(PageKind.About, "About and updates", IconKind.Info, "About and updates", new AboutViewModel(State, Run, parts.Updates, view.OpenAddress, exit)),
        ]);
        view.Use(Shell);

        view.WindowClosed += OnWindowClosed;
        view.IconClicked += OnIconClicked;
        view.MenuAsked += OnMenuAsked;
        parts.Bitwarden.StatusChanged += OnSyncChanged;
        parts.AutoType.VaultChanged += OnChanged;
        parts.AutoType.HotkeyHandled += OnHotkeyHandled;
        parts.Hotkeys.OnActiveChanged += OnHotkeyChanged;
        parts.Updates.StatusChanged += OnChanged;
        parts.Updates.NewVersionFound += OnNewVersion;
        _timer = clock.CreateTimer(_ => runLater(RefreshTimes), null, LookAtTheClockEvery, LookAtTheClockEvery);
        Update();
    }

    public AppState State { get; }

    public HomeViewModel Home { get; }

    public ShellViewModel Shell { get; }

    /// <param name="isRestart">By an update or as administrator.</param>
    /// <param name="sinceSignIn">Since the sign-in to Windows. Null when Windows does not say.</param>
    public void Start(bool isRestart, TimeSpan? sinceSignIn)
    {
        if (_parts.SettingsProblem is { } problem)
        {
            _view.Notify("Something is wrong with your settings", problem, OpenWindow);
        }

        var isFirstStart = !_parts.Settings.WasStartedOnce;
        if (isFirstStart)
        {
            _parts.Settings.WasStartedOnce = true;
            _parts.Save(_parts.Settings);
        }

        if (StartWindow.Opens(isFirstStart, State.Status.Condition != AppCondition.NotSignedIn, isRestart, sinceSignIn))
        {
            _view.OpenWindow(PageKind.Home);
        }
    }

    /// <summary>The program was started again as administrator, because the user wanted to type into such a window.</summary>
    /// <param name="isAnotherUser">With the password of somebody else, whose settings are other ones.</param>
    /// <param name="getPlace">Where the user works.</param>
    public void SayAfterAdminRestart(bool isAnotherUser, Func<ScreenPlace> getPlace)
    {
        _afterRestart = new AfterAdminRestart(_notes, isAnotherUser, getPlace, _exit);
        _afterRestart.OnStatus(_parts.Bitwarden.Status);
    }

    /// <summary>For a second start of the program.</summary>
    public void OpenWindow() => _view.OpenWindow(PageToLookAt);

    /// <summary>An error that nobody caught. The program goes on.</summary>
    public void SayProblem(string text) => _view.Notify("Something went wrong", text, () => { });

    public void Run(AppAction action)
    {
        switch (action)
        {
            case AppAction.TurnOn:
                Turn(true);
                break;
            case AppAction.GetLogins:
                _ = _parts.AutoType.Refresh();
                break;
            case AppAction.SignIn:
                _account.OpenSignIn();
                _view.OpenWindow(PageKind.Account);
                break;
            case AppAction.ShowQuestion or AppAction.OpenAccount:
                _view.OpenWindow(PageKind.Account);
                break;
            case AppAction.ChooseHotkey:
                _view.OpenWindow(PageKind.Hotkey);
                break;
            case AppAction.ChangeSearch:
                _view.OpenWindow(PageKind.Logins);
                break;
            case AppAction.ShowRules:
                _view.OpenWindow(PageKind.Rules);
                break;
            case AppAction.MakeRule:
                _rules.Open(null);
                _view.OpenWindow(PageKind.Rules);
                break;
            case AppAction.LookForUpdate:
                _ = _parts.Updates.LookAsync();
                _view.OpenWindow(PageKind.About);
                break;
            case AppAction.ShowUpdate:
                _view.OpenWindow(PageKind.About);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, null);
        }
    }

    public void Dispose()
    {
        _isDisposed = true;
        _view.WindowClosed -= OnWindowClosed;
        _view.IconClicked -= OnIconClicked;
        _view.MenuAsked -= OnMenuAsked;
        _parts.Bitwarden.StatusChanged -= OnSyncChanged;
        _parts.AutoType.VaultChanged -= OnChanged;
        _parts.AutoType.HotkeyHandled -= OnHotkeyHandled;
        _parts.Hotkeys.OnActiveChanged -= OnHotkeyChanged;
        _parts.Updates.StatusChanged -= OnChanged;
        _parts.Updates.NewVersionFound -= OnNewVersion;
        _timer.Dispose();
        _notifier.Dispose();
        KeepLastSuccess(_parts.Bitwarden.Status, isEnd: true);
    }

    /// <summary>The card stays on Home until the user has read it. The message of Windows comes once.</summary>
    /// <param name="copies">What became of the files in the folder of the program.</param>
    public void TellAboutBackups(BackupCopyResult copies)
    {
        var settings = _parts.Settings;
        var isNew = copies.Copied.Count > 0;
        if (isNew)
        {
            settings.CopiedBackups = [.. settings.CopiedBackups.Union(copies.Copied, StringComparer.OrdinalIgnoreCase)];
            settings.WereBackupNewsRead = false;
            _parts.Save(settings);
        }

        var isBad = copies.HasFailed || copies.Lost.Count > 0;
        settings.HadBackups |= copies.HasCopies || isBad || copies.Readable > 0;
        if (!settings.HadBackups || (settings.WereBackupNewsRead && !isBad))
        {
            return;
        }

        var folder = copies.HasFailed ? _parts.BackupFolder
            : copies.HasCopies ? _parts.BackupCopiesFolder
            : copies.Readable > 0 ? copies.ReadableFolder
            : _parts.BackupFolder;
        Home.Backups = new BackupNews(OldBackups.Describe(copies, _parts.BackupFolder, _parts.BackupCopiesFolder),
            new RelayCommand(() => _view.OpenAddress(folder)),
            new RelayCommand(() => _view.OpenAddress($"{UpdateService.GitHubRepoUrl}#backups")),
            new RelayCommand(() =>
            {
                Home.Backups = null;
                if (copies.Lost.Count > 0)
                {
                    _parts.ForgetLostBackups();
                }

                settings.WereBackupNewsRead = true;
                _parts.Save(settings);
            }));
        if (isNew || isBad || !settings.WereBackupNewsTold)
        {
            settings.WereBackupNewsTold = true;
            _parts.Save(settings);
            const string ReadMore = " Click here to read what to do now.";
            var readable = OldBackups.DescribeReadable(copies);
            var text = copies.HasFailed ? "Not every old file could be copied to a safe place."
                : copies.Lost.Count > 0 ? "Some old backup files got no copy and are gone."
                : copies.HasCopies && readable is not null ? "The encrypted ones are in your documents."
                : copies.HasCopies ? $"Copies of your old files are in {_parts.BackupCopiesFolder}."
                : readable is null && (copies.Originals > 0 || copies.HasOthers) ? "Your files stay where they are."
                : "";

            // Windows shows no more than 255 characters, so the files that anybody can read come first.
            text = readable is null ? (text + ReadMore).TrimStart() : $"{readable} {text}".TrimEnd();
            _view.Notify($"{AppName.Visible} makes no backups any more", text, () => _view.OpenWindow(PageKind.Home));
        }
    }

    /// <summary>While something is wrong, the window opens where it says so.</summary>
    private PageKind? PageToLookAt => State.Status.Mark is TrayMark.Waiting or TrayMark.Attention ? PageKind.Home : null;

    private void Turn(bool isOn)
    {
        _parts.AutoType.IsAutoTypeEnabled = isOn;
        QueueUpdate();
    }

    private void ShowAsRule(AutoTypeCustomField rule)
    {
        _rules.Open(rule);
        Shell.Go(PageKind.Rules);
    }

    private void OnChanged(object? sender, EventArgs e) => QueueUpdate();

    private void OnHotkeyChanged(object? sender, bool isActive) => QueueUpdate();

    private void OnSyncChanged(object? sender, SyncStatus status) => QueueUpdate();

    /// <summary>These come on any thread and often several at once, for example while the hotkey is registered again.</summary>
    private void QueueUpdate()
    {
        if (Interlocked.Exchange(ref _isUpdateQueued, 1) == 0)
        {
            _runLater(Update);
        }
    }

    private void Update()
    {
        _isUpdateQueued = 0;
        if (_isDisposed)
        {
            return;
        }

        KeepLastSuccess(_parts.Bitwarden.Status);
        State.Set(ReadSituation());
        var text = $"{AppName.Visible}: {State.Status.Short}";
        _view.ShowMark(State.Status.Mark, text.Length <= LongestIconText ? text : text[..(LongestIconText - 1)] + "…");
        _notifier.Update(State.Status, State.Situation);
        _afterRestart?.OnStatus(State.Situation.Sync);
    }

    private void RefreshTimes()
    {
        if (!_isDisposed)
        {
            State.Refresh();
        }
    }

    private AppSituation ReadSituation()
    {
        var (sync, vault, hotkeys) = (_parts.Bitwarden.Status, _parts.AutoType.Vault, _parts.Hotkeys);
        return new AppSituation
        {
            Sync = sync,
            WasSignInCleared = _parts.Account.BitwardenClientConfiguration?.authorization_invalidated == true,
            IsOn = _parts.AutoType.IsAutoTypeEnabled,
            IsHotkeyTaken = hotkeys is { IsEnabled: true, IsActive: false } && !TestCopy.IsActive,
            Hotkey = HotkeyText.Say(hotkeys.GetHotkey()),
            Logins = vault?.Index.Logins.Count,
            OrganizationLogins = vault?.Index.OrganizationLogins ?? 0,
            VaultNotice = vault is null ? null : _parts.AutoType.VaultNotice,
            LastSuccess = sync.LastSuccess ?? _parts.Settings.LastSuccess,
        };
    }

    /// <summary>So that the next start can still say since when the server gives no answer.</summary>
    private void KeepLastSuccess(SyncStatus sync, bool isEnd = false)
    {
        var (settings, account) = (_parts.Settings, _parts.Account.BitwardenClientConfiguration);
        if (sync.State == SyncState.NotConfigured && account is { authorization_invalidated: false } && !account.HasUsableAuthorization())
        {
            // The user signed out. Somebody else may sign in next.
            if (settings.LastSuccess is not null)
            {
                settings.LastSuccess = null;
                _parts.Save(settings);
            }
        }
        else if (sync.LastSuccess is { } success && success != settings.LastSuccess
            && (isEnd || sync.State != SyncState.Connected || settings.LastSuccess is not { } kept || (success - kept).Duration() >= KeepSuccessEvery))
        {
            settings.LastSuccess = success;
            _parts.Save(settings);
        }
    }

    private void OnHotkeyHandled(object? sender, HotkeyResult result) => _runLater(() =>
    {
        if (_isDisposed)
        {
            return;
        }

        if (LastPress.Create(result, _clock.GetUtcNow()) is { } press)
        {
            Home.LastPress = press;
        }

        _hotkeyNotes.Show(result);
    });

    private void OnNewVersion(object? sender, string version) => _runLater(() =>
        _view.Notify($"Version {version} is there", "Click here to see what is new. Nothing is installed until you say so.", () => Run(AppAction.ShowUpdate)));

    private void OnIconClicked(object? sender, bool wasInFront)
    {
        if (wasInFront)
        {
            _view.CloseWindow();
        }
        else
        {
            _view.OpenWindow(PageToLookAt);
        }
    }

    private void OnMenuAsked(object? sender, EventArgs e)
    {
        _view.ShowMenu(new TrayMenuViewModel(State.Status, State.Situation.IsOn, OpenWindow, Turn, Run, _exit));
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_parts.Settings.WasClosedOnce)
        {
            return;
        }

        _parts.Settings.WasClosedOnce = true;
        _parts.Save(_parts.Settings);
        _notes.Show(new Note(Tone.Good, IconKind.Check, $"{AppName.Visible} keeps running",
            "You find it here at the clock. If the icon is hidden, click the small arrow and drag it to the taskbar.",
            [new NoteButton("Got it", IsMain: true), new NoteButton($"Exit {AppName.Visible}", _exit)]), new ScreenPlace(IntPtr.Zero, IsAtClock: true));
    }
}
