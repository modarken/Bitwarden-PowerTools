using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bitwarden.AutoType.Desktop;

/// <summary>One line of a rule: what the title, the program or the class has to be.</summary>
/// <param name="Word">For sentences.</param>
/// <param name="Read">What the picked window has there.</param>
public sealed class RulePart(string label, string word, Func<PickedWindow, string> read, Action changed) : ObservableObject
{
    private string _pattern = "";

    public string Label { get; } = label;

    public string Word { get; } = word;

    public string Pattern
    {
        get => _pattern;
        set
        {
            if (SetProperty(ref _pattern, value))
            {
                Problem = RuleMakerViewModel.FindProblem(value);
                OnPropertyChanged(nameof(Problem));
                changed();
            }
        }
    }

    /// <summary>What is wrong with the pattern, or null.</summary>
    public string? Problem { get; private set; }

    public string? Value => string.IsNullOrWhiteSpace(Pattern) ? null : Pattern;

    public string GetText(PickedWindow window) => read(window);

    /// <summary>Takes exactly what the window has.</summary>
    public void Take(PickedWindow window)
    {
        var text = read(window);
        Pattern = text.Length == 0 ? "" : $"^{Regex.Escape(text)}$";
    }
}

/// <summary>Something that can be put into the sequence with a click.</summary>
public sealed record SequenceWord(string Name, string Text);

/// <summary>What the user has to know about the rule as it is now.</summary>
public sealed record RuleAdvice(Tone Tone, IconKind Icon, string Text, string Strong = "", bool OffersProgram = false);

/// <summary>Writes a rule for the vault. The user pastes it there, because AutoType cannot change the vault.</summary>
public sealed partial class RuleMakerViewModel : ObservableObject
{
    private static readonly TimeSpan LongestSearch = TimeSpan.FromMilliseconds(100);

    /// <summary>The text stands in a field of the vault and never in a web page, so letters can stay as they are.</summary>
    private static readonly JsonSerializerOptions Format = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Func<string, bool> _copy;
    private readonly Action _openHelp;
    private bool _isFilling;

    [ObservableProperty]
    private string _sequence = "";

    /// <summary>The window under the target while the user drags it, then the picked one.</summary>
    [ObservableProperty]
    private PickedWindow? _shown;

    [ObservableProperty]
    private bool _showsExceptions;

    [ObservableProperty]
    private RuleAdvice _advice = null!;

    /// <summary>The text for the vault. Empty while the rule cannot be used.</summary>
    [ObservableProperty]
    private string _value = "";

    [ObservableProperty]
    private bool _wasNameCopied;

    [ObservableProperty]
    private bool _wasValueCopied;

    /// <param name="findWindow">The window under the pointer.</param>
    /// <param name="copy">False when another program does not let go of the clipboard.</param>
    /// <param name="openHelp">Shows all words that a sequence can have.</param>
    public RuleMakerViewModel(Func<PickedWindow?> findWindow, Func<string, bool> copy, Action openHelp)
    {
        (FindWindow, _copy, _openHelp) = (findWindow, copy, openHelp);
        Title = new RulePart("Title is", "title", window => window.Title, Update);
        Program = new RulePart("Program is", "program", window => window.Program, Update);
        Class = new RulePart("Class is", "class", window => window.Class, Update);
        Includes = [Title, Program, Class];
        Excludes =
        [
            new RulePart("Title is", "title", window => window.Title, Update),
            new RulePart("Program is", "program", window => window.Program, Update),
            new RulePart("Class is", "class", window => window.Class, Update),
        ];
        Open(null);
    }

    public static IReadOnlyList<SequenceWord> Words { get; } =
    [
        new("User name", "{USERNAME}"),
        new("Password", "{PASSWORD}"),
        new("One-time code", "{TOTP}"),
        new("Tab", "{TAB}"),
        new("Enter", "{ENTER}"),
        new("Wait", "{DELAY=1000}"),
    ];

    public static string FieldName => Constants.BitwardenCustomFieldName;

    public Func<PickedWindow?> FindWindow { get; }

    public RulePart Title { get; }

    public RulePart Program { get; }

    public RulePart Class { get; }

    public IReadOnlyList<RulePart> Includes { get; }

    public IReadOnlyList<RulePart> Excludes { get; }

    /// <summary>The window that the user dropped the target on.</summary>
    public PickedWindow? Picked { get; private set; }

    /// <summary>The login whose rule is corrected, or null for a new rule.</summary>
    public string? Login { get; private set; }

    public string Headline => Login is null ? "Make a rule" : "Correct a rule";

    public string Introduction => Login switch
    {
        null => "Make it here, then paste it into the login in your vault.",
        "" => "Correct it here, then paste it over the old one in your vault.",
        _ => $"Correct it here, then paste it over the old one of “{Login}” in your vault.",
    };

    public string PasteText => Login is null ? "Add a text field to the login with this name and value." : "Replace the value of the field with this name.";

    public bool CanCopy => Value.Length > 0;

    /// <summary>The green button is only for a rule without anything left to do.</summary>
    public bool IsDone => CanCopy && Advice.Tone != Tone.Amber;

    /// <param name="rule">Null for an empty one.</param>
    /// <param name="login">The name of the login when its rule is corrected.</param>
    public void Open(AutoTypeCustomField? rule, string? login = null)
    {
        _isFilling = true;
        (Login, Picked, Shown) = (login, null, null);
        var isOld = rule is not null && !AutoTypeRuleMatcher.UsesCombinedRules(rule);
        Title.Pattern = (isOld && rule!.Type is null or TargetTypes.Title ? rule?.Target : null) ?? rule?.Title ?? "";
        Program.Pattern = (isOld && rule!.Type == TargetTypes.Process ? rule.Target : rule?.Process) ?? "";
        Class.Pattern = (isOld && rule!.Type == TargetTypes.Class ? rule.Target : rule?.Class) ?? "";
        (Excludes[0].Pattern, Excludes[1].Pattern, Excludes[2].Pattern) = (rule?.ExcludeTitle ?? "", rule?.ExcludeProcess ?? "", rule?.ExcludeClass ?? "");
        Sequence = string.IsNullOrWhiteSpace(rule?.Sequence) ? Constants.BitwardenDefaultSequence : rule.Sequence;
        ShowsExceptions = Excludes.Any(part => part.Value is not null);
        _isFilling = false;
        OnPropertyChanged(string.Empty);
        Update();
    }

    /// <summary>The target was dropped. Over nothing useful, everything stays as it was.</summary>
    public void Pick(PickedWindow? window)
    {
        if (window is null)
        {
            Shown = Picked;
            return;
        }

        _isFilling = true;
        (Picked, Shown) = (window, window);

        // The title of a rule in the vault was chosen by the user. Only what is missing comes from the window.
        if (Login is null)
        {
            Title.Take(window);
            Program.Take(window);
        }
        else if (Program.Value is null)
        {
            Program.Take(window);
        }

        _isFilling = false;
        Update();
        TakeCommand.NotifyCanExecuteChanged();
    }

    public AutoTypeCustomField CreateRule() => new()
    {
        Title = Title.Value,
        Process = Program.Value,
        Class = Class.Value,
        ExcludeTitle = Excludes[0].Value,
        ExcludeProcess = Excludes[1].Value,
        ExcludeClass = Excludes[2].Value,
        Sequence = Sequence,
    };

    /// <summary>What is wrong with a pattern, or null.</summary>
    /// <param name="saysDetails">For a mistake that has no sentence of its own: what .NET says about it, in English and with the pattern.</param>
    internal static string? FindProblem(string? pattern, bool saysDetails = true)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return null;
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.IgnoreCase);
            return null;
        }
        catch (RegexParseException e)
        {
            return e.Error switch
            {
                RegexParseError.InsufficientClosingParentheses => "has an open bracket. Close it with ) or remove it.",
                RegexParseError.InsufficientOpeningParentheses => "has a ) without an open bracket. Remove it, or write \\) for the character itself.",
                RegexParseError.UnterminatedBracket => "has an open bracket. Close it with ] or remove it.",
                RegexParseError.QuantifierAfterNothing or RegexParseError.NestedQuantifiersNotParenthesized => "has a *, + or ? in a wrong place. Write \\*, \\+ or \\? for the character itself.",
                RegexParseError.UnescapedEndingBackslash => "ends with a \\. Write \\\\ for the character itself.",
                _ => saysDetails ? $"cannot be read. {e.Message}" : "has a mistake.",
            };
        }
    }

    partial void OnSequenceChanged(string value) => Update();

    [RelayCommand(CanExecute = nameof(CanTake))]
    private void Take(RulePart part) => part.Take(Picked!);

    private bool CanTake(RulePart part) => Picked is not null;

    [RelayCommand]
    private void AddProgram() => Program.Take(Picked!);

    [RelayCommand]
    private void CopyName()
    {
        (WasNameCopied, WasValueCopied) = (_copy(FieldName), false);
    }

    [RelayCommand]
    private void CopyValue()
    {
        (WasNameCopied, WasValueCopied) = (false, _copy(Value));
    }

    [RelayCommand]
    private void OpenHelp() => _openHelp();

    private void Update()
    {
        if (_isFilling)
        {
            return;
        }

        (Advice, var canUse) = Judge();
        Value = canUse ? Write(CreateRule()) : "";
        WasValueCopied = false;
        OnPropertyChanged(nameof(CanCopy));
        OnPropertyChanged(nameof(IsDone));
    }

    /// <summary>With a space between two parts, so that a narrow field breaks the line there.</summary>
    private static string Write(AutoTypeCustomField rule)
    {
        var parts = JsonSerializer.SerializeToNode(rule, Format)!.AsObject().Select(part => $"{JsonSerializer.Serialize(part.Key)}:{part.Value!.ToJsonString(Format)}");
        return $"{{{string.Join(", ", parts)}}}";
    }

    private (RuleAdvice Advice, bool CanUse) Judge()
    {
        if (Includes.Concat(Excludes).FirstOrDefault(part => part.Problem is not null) is { } wrong)
        {
            var isException = Excludes.Contains(wrong);
            return (new RuleAdvice(Tone.Red, IconKind.Attention, $"This rule cannot be used yet. The {wrong.Word} pattern{(isException ? " of the exception" : "")} {wrong.Problem}"), false);
        }

        if (AutoTypeAuthoringValidator.ValidateSequence(Sequence) is { IsValid: false } sequence)
        {
            return (new RuleAdvice(Tone.Red, IconKind.Attention, $"This rule cannot be used yet. {(sequence.Problems.Count == 0 ? "Say what it has to type." : sequence.Summary)}"), false);
        }

        if (Includes.All(part => part.Value is null))
        {
            return (Picked is null
                ? new RuleAdvice(Tone.Quiet, IconKind.Info, "Pick a window first. Then the rule is written for you.")
                : new RuleAdvice(Tone.Red, IconKind.Attention, "This rule cannot be used yet. It needs a title, a program or a class."), false);
        }

        if (Program.Value is null && Class.Value is null)
        {
            var name = RuleText.Read(Title.Pattern) is var (text, isWhole, isPlain) && isPlain && isWhole ? $"call itself {HotkeyNotes.Quote(text)}" : "choose such a title";
            return (new RuleAdvice(Tone.Amber, IconKind.Attention, $"Any web page can {name} and would get this login.{(Picked is null ? " Pick the window, or type the name of the program." : "")}",
                "This rule looks only at the window title. ", OffersProgram: Picked is not null), true);
        }

        if (Picked is null)
        {
            return (new RuleAdvice(Tone.Quiet, IconKind.Info, "The rule can be used. Pick a window to see whether it fits."), true);
        }

        var others = Includes.Where(part => !Fits(part, orEmpty: true)).Select(part => part.Word).ToList();
        var exceptions = Excludes.Where(part => Fits(part, orEmpty: false)).Select(part => part.Word).ToList();
        if (others.Count > 0)
        {
            return (new RuleAdvice(Tone.Amber, IconKind.Attention, $"The rule does not fit the window you picked. The {Join(others)} {(others.Count == 1 ? "is" : "are")} different."), true);
        }

        return exceptions.Count > 0
            ? (new RuleAdvice(Tone.Amber, IconKind.Attention, $"The rule does not fit the window you picked. The exception for the {Join(exceptions)} leaves it out."), true)
            : (new RuleAdvice(Tone.Good, IconKind.Check, "The rule fits the window you picked."), true);
    }

    private bool Fits(RulePart part, bool orEmpty)
    {
        try
        {
            return part.Value is null ? orEmpty : Regex.IsMatch(part.GetText(Picked!), part.Value, RegexOptions.IgnoreCase, LongestSearch);
        }
        catch (RegexMatchTimeoutException)
        {
            // The hotkey leaves such a rule out too.
            return !orEmpty;
        }
    }

    private static string Join(List<string> words) => words.Count == 1 ? words[0] : $"{string.Join(", ", words.SkipLast(1))} and {words[^1]}";
}
