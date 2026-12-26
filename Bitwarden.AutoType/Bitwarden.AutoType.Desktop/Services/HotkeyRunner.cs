using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.Core.Crypto;
using Bitwarden.Core.Models;
using Microsoft.Extensions.Logging;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>What the last sync brought.</summary>
/// <param name="AccountKey">Opens the values of the entries. Only in memory.</param>
public sealed record HotkeyVault(IReadOnlyList<CachedAutoTypeEntry> Rules, LoginIndex Index, byte[] AccountKey)
{
    public IReadOnlyList<BrokenRule> BrokenRules { get; init; } = [];

    /// <summary>A rule can stand in an entry that is no login, and the index does not have those.</summary>
    public Cipher? FindCipher(string id) => Index.FindCipher(id) ?? Rules.FirstOrDefault(rule => rule.Cipher.Id == id)?.Cipher;

    /// <summary>Reads a value of an entry.</summary>
    public Func<string, string?> Open(Cipher cipher)
    {
        var key = VaultRules.GetKey(cipher, AccountKey);
        return text => BitwardenCrypto.DecryptEntry(text, key);
    }
}

/// <summary>What the user can change about the hotkey, as it is at this moment.</summary>
public interface IHotkeyOptions
{
    bool IsOn { get; }

    SearchCover Cover { get; }
}

/// <summary>Does what a press of the hotkey asks for, from the look at the window to the last key.</summary>
public sealed class HotkeyRunner(
    ILogger logger,
    AutoTyper typer,
    IWindowInspector windows,
    IPicker picker,
    IUserProof proof,
    PlaceMemory places,
    IHotkeyOptions options,
    Func<HotkeyVault?> getVault,
    TimeProvider? clock = null)
{
    private static readonly DefaultKeystrokeConfiguration Speed = new()
    {
        DelayBetweenKeystrokes = TimeSpan.FromMilliseconds(25),
        PressKeyTime = TimeSpan.FromMilliseconds(15),
    };

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly RecentRuns _recent = new(clock ?? TimeProvider.System);

    /// <summary>What came out of a press. A press that starts nothing on purpose is not told.</summary>
    public event EventHandler<HotkeyResult>? Handled;

    /// <summary>For the end of a sign-in.</summary>
    public void ForgetLastRun() => _recent.Clear();

    public async Task PressAsync()
    {
        // One run at a time, and the list of logins belongs to it.
        using var run = typer.TryStartRun();
        if (run is null)
        {
            picker.BringToFront();
            proof.BringToFront();
            return;
        }

        var target = typer.Desktop.GetForeground();
        var title = typer.Desktop.GetTitle(target);
        HotkeyResult? result;
        try
        {
            result = await RunAsync(target, title);
        }
        catch (Exception e)
        {
            // The text of the exception can hold a part of the login.
            logger.LogError("Auto-type failed: {Reason}", e.GetType().Name);
            result = new HotkeyResult(HotkeyOutcome.Failed, target, title);
        }

        if (result is not null)
        {
            Handled?.Invoke(this, result);
        }
    }

    /// <summary>Null when nothing had to happen.</summary>
    private async Task<HotkeyResult?> RunAsync(TargetWindow target, string title)
    {
        var isOwnWindow = target.ProcessId == Environment.ProcessId;
        if (!options.IsOn || isOwnWindow || windows.Describe(target) is not { } facts)
        {
            return null;
        }

        var vault = getVault();
        var place = Place.Create(facts.Path, facts.Class);
        var decision = HotkeyDecision.Decide(new HotkeySituation
        {
            Elevation = windows.GetElevationNeed(target),
            Index = vault?.Index,
            Title = title,
            Program = facts.Program,
            Cover = options.Cover,
            Rules = [.. (vault?.Rules ?? []).Where(rule => AutoTypeRuleMatcher.IsMatch(rule, title, facts.Program, facts.Class)).Select(rule => CreateRow(rule, vault!.Index))],
            Marks = vault?.Index.FindMarks(title, facts.Path) ?? [],
            Remembered = places.Find(place),
            Recent = _recent.Find(place),
            GetLastUse = id => places.GetLastUse(place, id),
        });

        switch (decision.Step)
        {
            case HotkeyStep.SayAdministrator:
                logger.LogWarning("Auto-type needs administrator rights for the window in front.");
                return new HotkeyResult(HotkeyOutcome.NeedsAdministrator, target, title);
            case HotkeyStep.SayNoLogins:
                return new HotkeyResult(HotkeyOutcome.NoLogins, target, title);
            case HotkeyStep.SayNoMatch:
                return new HotkeyResult(HotkeyOutcome.NoMatch, target, title);
            case HotkeyStep.Type:
                return await AskAndTypeAsync(vault!, new PickerChoice(decision.Row!, Piece.All), decision.Press, place, facts.Program, target, title);
            case HotkeyStep.Choose:
                var request = decision.Request! with { GetCodeTime = login => GetCodeTime(vault!, login) };
                return await picker.ChooseAsync(request, target) is { } choice ? await AskAndTypeAsync(vault!, choice, 0, place, facts.Program, target, title) : null;
            default:
                return null;
        }
    }

    private static PickerRow CreateRow(CachedAutoTypeEntry rule, LoginIndex index)
    {
        var id = rule.Cipher.Id ?? "";
        var login = index.Find(id) ?? new LoginInfo(id, rule.Field.Name ?? "", rule.Field.UserName ?? "")
        {
            AsksForMasterPassword = rule.Cipher.Reprompt == 1,
            HasPassword = false,
        };
        return new PickerRow(login, LoginOrigin.Rule, rule.Field.Sequence ?? "");
    }

    private async Task<HotkeyResult?> AskAndTypeAsync(HotkeyVault vault, PickerChoice choice, int press, Place? place, string program, TargetWindow target, string title)
    {
        var login = choice.Row.Login;

        // The next piece of the same sign-in does not ask once more.
        var answeredAt = login.AsksForMasterPassword ? _recent.FindAnswer(place, login.Id) : null;
        if (login.AsksForMasterPassword ? answeredAt is null : choice.Row.IsNewHere)
        {
            var answer = await proof.AskAsync(new ProofRequest(login.Name, program, title, login.AsksForMasterPassword), target);
            if (answer != Proof.Given)
            {
                return answer switch
                {
                    Proof.CannotCheck => new HotkeyResult(HotkeyOutcome.CannotCheckMasterPassword, target, title) { Login = login.Name },
                    Proof.MustWait => new HotkeyResult(HotkeyOutcome.TooManyWrongAnswers, target, title) { Login = login.Name, Wait = proof.Wait },
                    _ => null,
                };
            }

            // Signed out, or another account, while the question was open.
            if (getVault()?.FindCipher(login.Id) is null)
            {
                return new HotkeyResult(HotkeyOutcome.NoLogins, target, title);
            }

            answeredAt = login.AsksForMasterPassword ? _clock.GetTimestamp() : null;
        }

        return await TypeAsync(vault, choice, press, place, target, title, answeredAt);
    }

    private async Task<HotkeyResult> TypeAsync(HotkeyVault vault, PickerChoice choice, int press, Place? place, TargetWindow target, string title, long? answeredAt)
    {
        var (row, piece) = choice;
        var presses = piece.Kind == PieceKind.All ? SequenceParser.ParsePresses(row.Sequence) : [[GetPart(piece)]];
        var result = new HotkeyResult(HotkeyOutcome.Typed, target, title) { Login = row.Login.Name };
        if (presses[press].Count == 0)
        {
            return result with { Outcome = HotkeyOutcome.Stopped, Typing = new TypingResult(TypingEnd.RuleNotUsable, HasTyped: false, "the rule has no keys") };
        }

        var cipher = vault.FindCipher(row.Login.Id) ?? throw new InvalidOperationException();
        var typing = await typer.TypeAsync(target, title, new BitwardenKeystrokeSequence(presses[press], Speed, cipher, vault.Open(cipher), _clock),
            wait => Handled?.Invoke(this, result with { Outcome = HotkeyOutcome.WaitingForCode, Wait = wait }));
        if (typing.End != TypingEnd.Typed)
        {
            logger.LogWarning("Auto-type stopped: {Reason}", typing.End);
            return result with { Outcome = HotkeyOutcome.Stopped, Typing = typing };
        }

        int? next = press + 1 < presses.Count ? press + 1 : null;
        _recent.Note(place, new RecentRun(row.Login.Id, piece, row.Sequence, next, title, answeredAt));
        var isNew = Remember(vault, row, piece, next is null, place, title);
        return result with { Typing = typing, NewPlace = isNew ? place : null, LoginId = row.Login.Id };
    }

    /// <summary>True when the user should hear that the login is known here from now on, and that Enter comes next time.</summary>
    private bool Remember(HotkeyVault vault, PickerRow row, Piece piece, bool isAtEnd, Place? place, string title)
    {
        if (place is null)
        {
            return false;
        }

        if (row.Origin == LoginOrigin.Rule)
        {
            places.NoteUse(place, row.Login.Id);
            return false;
        }

        var wasAll = piece.Kind == PieceKind.All && isAtEnd;
        places.Remember(place, row.Login.Id, title, wasAll);
        return wasAll && row.IsFirstTime && vault.Index.GetSequence(row.Login) != row.Sequence;
    }

    private static SequencePart GetPart(Piece piece) => piece.Kind switch
    {
        PieceKind.UserName => new SequencePart.Login(LoginValue.UserName),
        PieceKind.Password => new SequencePart.Login(LoginValue.Password),
        PieceKind.Code => new SequencePart.Login(LoginValue.OneTimeCode),
        PieceKind.PreviousPassword => new SequencePart.Login(LoginValue.PreviousPassword),
        PieceKind.Field => new SequencePart.Field(piece.Field!),
        _ => throw new ArgumentOutOfRangeException(nameof(piece)),
    };

    private TimeSpan? GetCodeTime(HotkeyVault vault, LoginInfo login)
    {
        try
        {
            return vault.FindCipher(login.Id) is { Login.Totp: { } secret } cipher && vault.Open(cipher)(secret) is { } opened
                ? TotpHelper.GetTimeLeft(opened, _clock.GetUtcNow().UtcDateTime)
                : null;
        }
        catch (Exception)
        {
            // Typing says later what is wrong with the code.
            return null;
        }
    }
}
