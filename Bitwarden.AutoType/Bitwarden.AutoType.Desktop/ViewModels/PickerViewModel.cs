using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Bitwarden.AutoType.Desktop;

/// <summary>A line above some logins.</summary>
public sealed record PickerHeading(string Text);

/// <summary>A login in the list.</summary>
/// <param name="number">The key that types it, or null while the search has text.</param>
public sealed partial class PickerItem(PickerRow row, int? number) : ObservableObject
{
    public PickerRow Row => row;

    public int? Number => number;

    public string Name => row.Login.Name;

    public string User => row.Login.User;

    public bool AsksForMasterPassword => row.Login.AsksForMasterPassword;

    public string Origin => row.IsJustTyped ? "just now" : row.Origin switch
    {
        LoginOrigin.Rule => "your rule",
        LoginOrigin.Bitwarden => "from Bitwarden",
        LoginOrigin.Remembered => "remembered",
        LoginOrigin.Guess => "guess",
        _ => "",
    };

    [ObservableProperty]
    private bool _isMarked;
}

/// <summary>One of the choices below the list. Null as a piece stands for "More".</summary>
public sealed record PieceChoice(string Text, string Keys, Piece? Piece, bool IsChosen);

/// <summary>A few words of the line that says what will be typed.</summary>
public sealed record SayPart(string Text, bool IsStrong);

/// <summary>The list after the hotkey: which logins it shows and what each key does.</summary>
public sealed partial class PickerViewModel : ObservableObject
{
    /// <summary>Whoever is just typing does not mean the list.</summary>
    public static readonly TimeSpan DeafFor = TimeSpan.FromMilliseconds(250);

    private const int MostFound = 50;

    private readonly PickerRequest _request;
    private readonly TimeProvider _clock;
    private readonly long _opened;
    private List<PickerItem> _items = [];
    private bool _isDone;

    [ObservableProperty]
    private string _filter = "";

    [ObservableProperty]
    private PickerItem? _marked;

    [ObservableProperty]
    private Piece _piece;

    /// <summary>The menu with the names of the fields is open.</summary>
    [ObservableProperty]
    private bool _isMoreOpen;

    /// <summary>"More" is chosen, but its menu is not open.</summary>
    [ObservableProperty]
    private bool _isMoreChosen;

    [ObservableProperty]
    private int _markedMore;

    public PickerViewModel(PickerRequest request, TimeProvider clock)
    {
        _request = request;
        _clock = clock;
        _opened = clock.GetTimestamp();
        _piece = request.Piece;
        Fill();
    }

    /// <summary>The list is over. Null when nothing was picked.</summary>
    public event EventHandler<PickerChoice?>? Finished;

    public string Title => _request.Title.Length == 0 ? "A window without a title" : _request.Title;

    public string Program => _request.Program;

    public string SearchHint => $"Search {_request.SearchedWords}";

    /// <summary>Headings and logins, from top to bottom.</summary>
    public ObservableCollection<object> Lines { get; } = [];

    /// <summary>Said in place of the logins when there are none.</summary>
    [ObservableProperty]
    private string? _emptyText;

    [ObservableProperty]
    private IReadOnlyList<PieceChoice> _pieces = [];

    [ObservableProperty]
    private IReadOnlyList<SayPart> _say = [];

    /// <summary>The pieces behind "More".</summary>
    [ObservableProperty]
    private IReadOnlyList<Piece> _more = [];

    public string EscapeText => IsMoreOpen ? "back" : Filter.Length > 0 ? "clear search" : "close";

    public bool IsDeaf => _clock.GetElapsedTime(_opened) < DeafFor;

    partial void OnFilterChanged(string value) => Fill();

    partial void OnIsMoreOpenChanged(bool value)
    {
        MarkedMore = 0;
        Describe();
    }

    /// <summary>Returns false when the key belongs to the search.</summary>
    public bool Press(Key key, ModifierKeys modifiers)
    {
        if (IsDeaf || _isDone)
        {
            return true;
        }

        if (IsMoreOpen)
        {
            PressInMore(key);
            return true;
        }

        switch (key, modifiers)
        {
            case (Key.Escape, ModifierKeys.None):
                if (Filter.Length > 0)
                {
                    Filter = "";
                }
                else
                {
                    Finish(null);
                }

                return true;
            case (Key.Up, ModifierKeys.None):
                Move(-1);
                return true;
            case (Key.Down, ModifierKeys.None):
                Move(1);
                return true;
            case (Key.Enter, ModifierKeys.None):
                Choose(Marked);
                return true;
            case (Key.Enter, ModifierKeys.Control):
                Choose(Marked, Piece.All);
                return true;
            case (Key.U, ModifierKeys.Control):
                Choose(Marked, Piece.UserName);
                return true;
            case (Key.P, ModifierKeys.Control):
                Choose(Marked, Piece.Password);
                return true;
            case (Key.T, ModifierKeys.Control):
                Choose(Marked, Piece.Code);
                return true;
            case (Key.Left, ModifierKeys.None) when Filter.Length == 0:
                MovePiece(-1);
                return true;
            case (Key.Right, ModifierKeys.None) when Filter.Length == 0:
                MovePiece(1);
                return true;
            case (Key.Tab, _):
                // There is nothing else in this window that needs the keyboard.
                return true;
            case (>= Key.D1 and <= Key.D9 or >= Key.NumPad1 and <= Key.NumPad9, ModifierKeys.None) when Filter.Length == 0:
                var number = key >= Key.NumPad1 ? key - Key.NumPad0 : key - Key.D0;
                if (_items.FirstOrDefault(item => item.Number == number) is not { } item)
                {
                    return false;
                }

                Choose(item);
                return true;
            default:
                return false;
        }
    }

    /// <summary>A click on a login does the same as its number.</summary>
    public void Click(PickerItem item)
    {
        if (!IsDeaf)
        {
            Choose(item);
        }
    }

    public void Click(PieceChoice choice)
    {
        if (choice.Piece is { } piece)
        {
            SetPiece(piece);
        }
        else
        {
            IsMoreChosen = true;
            IsMoreOpen = true;
        }
    }

    public void ClickMore(Piece piece)
    {
        if (!IsDeaf)
        {
            Choose(Marked, piece);
        }
    }

    /// <summary>The user went to another window, so nothing is typed.</summary>
    public void Leave() => Finish(null);

    private void PressInMore(Key key)
    {
        switch (key)
        {
            case Key.Escape or Key.Left:
                IsMoreOpen = false;
                break;
            case Key.Up:
                MarkedMore = Math.Max(0, MarkedMore - 1);
                break;
            case Key.Down:
                MarkedMore = Math.Min(More.Count - 1, MarkedMore + 1);
                break;
            case Key.Enter:
                Choose(Marked, More[MarkedMore]);
                break;
        }
    }

    private void Fill()
    {
        if (Filter.Trim().Length == 0)
        {
            var number = 0;
            PickerItem Create(PickerRow row) => new(row, ++number <= 9 ? number : null);
            var known = _request.Known.Select(Create).ToList();
            var guesses = _request.Guesses.Select(Create).ToList();
            var others = known.SkipWhile(item => item.Row.IsJustTyped).ToList();
            Show([("Just typed here", known[..^others.Count]), (_request.KnownHeading, others), ("Guesses from the name of the window", guesses)]);
            EmptyText = _items.Count > 0 ? null : "No login seems to belong to this window. Type a few letters of its name.";
        }
        else
        {
            var found = Find(Filter).ToList();
            var heading = found.Count > MostFound ? $"{_request.SearchedHeading}, the first {MostFound} of {found.Count}" : _request.SearchedHeading;
            Show([(heading, found.Take(MostFound).Select(row => new PickerItem(row, null)).ToList())]);
            EmptyText = _items.Count > 0 ? null
                : $"None of {_request.NoneOfWords} has “{Filter.Trim()}” in its name, user name or address."
                    + (_request.HasUnreadableLogins ? " Logins of an organization are not in this list yet." : "");
        }

        OnPropertyChanged(nameof(EscapeText));
    }

    private void Show(IEnumerable<(string Heading, List<PickerItem> Items)> groups)
    {
        Lines.Clear();
        _items = [];
        foreach (var (heading, items) in groups.Where(group => group.Items.Count > 0))
        {
            Lines.Add(new PickerHeading(heading));
            items.ForEach(Lines.Add);
            _items.AddRange(items);
        }

        Mark(_items.FirstOrDefault());
    }

    /// <summary>Every word has to be there. Names that begin with the text come first.</summary>
    private IEnumerable<PickerRow> Find(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Has(string value, string word) => value.Contains(word, StringComparison.CurrentCultureIgnoreCase);
        return _request.Searched
            .Where(row => words.All(word => Has(row.Login.Name, word) || Has(row.Login.User, word) || row.Login.Hosts.Any(host => Has(host, word))))
            .OrderBy(row => row.Login.Name.StartsWith(words[0], StringComparison.CurrentCultureIgnoreCase) ? 0 : Has(row.Login.Name, words[0]) ? 1 : 2)
            .ThenBy(row => row.Login.Name, StringComparer.CurrentCultureIgnoreCase);
    }

    private void Move(int by)
    {
        if (Marked is { } marked)
        {
            Mark(_items[Math.Clamp(_items.IndexOf(marked) + by, 0, _items.Count - 1)]);
        }
    }

    private void Mark(PickerItem? item)
    {
        if (Marked is { } before)
        {
            before.IsMarked = false;
        }

        if (item is not null)
        {
            item.IsMarked = true;
            More = [.. item.Row.Login.FieldNames.Select(name => new Piece(PieceKind.Field, name)), .. item.Row.Login.HasPreviousPassword ? [Piece.PreviousPassword] : Array.Empty<Piece>()];
            if (!Piece.IsIn(item.Row.Login))
            {
                Piece = Piece.All;
            }
        }

        IsMoreOpen = false;
        IsMoreChosen = false;
        Marked = item;
        Describe();
    }

    private void MovePiece(int by)
    {
        if (Pieces.Count == 0)
        {
            return;
        }

        var now = Pieces.TakeWhile(piece => !piece.IsChosen).Count();
        var next = Pieces[Math.Clamp(now + by, 0, Pieces.Count - 1)];
        if (next.Piece is { } piece)
        {
            SetPiece(piece);
        }
        else
        {
            IsMoreChosen = true;
            Describe();
        }
    }

    private void SetPiece(Piece piece)
    {
        IsMoreOpen = false;
        IsMoreChosen = false;
        Piece = piece;
        Describe();
    }

    private void Choose(PickerItem? item, Piece? piece = null)
    {
        if (item is null)
        {
            return;
        }

        if (piece is null && IsMoreChosen)
        {
            Mark(item);
            IsMoreChosen = true;
            IsMoreOpen = true;
            return;
        }

        var wanted = piece ?? Piece;
        if (!wanted.IsIn(item.Row.Login))
        {
            // The mark moves there and the line below says what would be typed instead. Nothing else is typed silently.
            Mark(item);
            return;
        }

        Finish(new PickerChoice(item.Row, wanted));
    }

    private void Finish(PickerChoice? choice)
    {
        if (!_isDone)
        {
            _isDone = true;
            Finished?.Invoke(this, choice);
        }
    }

    /// <summary>Brings the choices and the last line up to date.</summary>
    private void Describe()
    {
        OnPropertyChanged(nameof(EscapeText));
        if (Marked?.Row is not { } row)
        {
            Pieces = [];
            Say = [new SayPart(Filter.Length > 0 ? "Clear the search to see the logins for this window." : "Nothing is typed until you pick a login.", false)];
            return;
        }

        bool Is(Piece piece) => Piece == piece && !IsMoreChosen;
        string Keys(Piece piece, string keys) => Is(piece) ? "Enter" : keys;
        var pieces = new List<PieceChoice> { new("All", Keys(Piece.All, "Ctrl Enter"), Piece.All, Is(Piece.All)) };
        void Add(Piece piece, string text, string keys)
        {
            if (piece.IsIn(row.Login))
            {
                pieces.Add(new PieceChoice(text, Keys(piece, keys), piece, Is(piece)));
            }
        }

        Add(Piece.UserName, "User name", "Ctrl U");
        Add(Piece.Password, "Password", "Ctrl P");
        Add(Piece.Code, "Code", "Ctrl T");
        if (More.Count > 0)
        {
            pieces.Add(new PieceChoice("More", IsMoreChosen ? "Enter" : "", null, IsMoreChosen));
        }

        Pieces = pieces;
        Say = IsMoreChosen ? [new SayPart("Only names are shown here, never the contents.", false)] : [.. DescribeTyping(row)];
    }

    private IEnumerable<SayPart> DescribeTyping(PickerRow row)
    {
        var parts = Piece == Piece.All ? SequenceSummary.Describe(row.Sequence) : [Piece.Words];
        if (parts.Count == 0)
        {
            yield return new SayPart("Types nothing, because the rule has no keys.", false);
            yield break;
        }

        yield return new SayPart("Types ", false);
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                yield return new SayPart(" then ", false);
            }

            yield return new SayPart(parts[i], true);
        }

        yield return new SayPart(".", false);
        if (Piece != Piece.All)
        {
            yield return new SayPart(" No Enter.", false);
        }
        else if (row.IsFirstTime && !SequenceParser.HasEnter(row.Sequence))
        {
            yield return new SayPart(" No Enter, because it is the first time here.", false);
        }

        if (Piece == Piece.Code && _request.GetCodeTime?.Invoke(row.Login) is { } left)
        {
            yield return new SayPart($" It is valid for {(int)left.TotalSeconds} more seconds.", false);
        }
    }
}
