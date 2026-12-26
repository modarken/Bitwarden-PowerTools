using System;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Services;

public enum Proof
{
    Given,

    /// <summary>The user closed the question. Nothing is typed, and nobody has to be told.</summary>
    Refused,

    /// <summary>The master password cannot be checked at the moment.</summary>
    CannotCheck,

    /// <summary>There were too many wrong answers a moment ago.</summary>
    MustWait,
}

/// <param name="Login">The name of the login.</param>
/// <param name="Program">The name of the program that it goes into.</param>
/// <param name="Title">The title of its window.</param>
/// <param name="IsMarked">The login has the mark "ask for master password again" in Bitwarden. Otherwise it is new in this program.</param>
public sealed record ProofRequest(string Login, string Program, string Title, bool IsMarked);

/// <summary>Finds out whether the one at the keyboard is the owner of the logins. Tests put an answer in its place.</summary>
public interface IUserProof
{
    /// <summary>After <see cref="Proof.MustWait"/>: how long.</summary>
    TimeSpan Wait { get; }

    Task<Proof> AskAsync(ProofRequest request, TargetWindow target);

    /// <summary>For another press of the hotkey while the question is open.</summary>
    void BringToFront();
}

/// <summary>What the box for the master password shows.</summary>
/// <param name="Check">Checks an answer. The box stays open after a wrong one, until <see cref="MayTryAgain"/> says no.</param>
public sealed record MasterPasswordQuestion(string Heading, string Text, Func<string, Task<MasterPasswordAnswer>> Check, Func<bool> MayTryAgain);

/// <summary>The box for the master password, and the window that a question of Windows belongs to.</summary>
public interface IProofScreen
{
    /// <summary>The last answer, or null when the user closed the box.</summary>
    Task<MasterPasswordAnswer?> AskMasterPasswordAsync(MasterPasswordQuestion question, TargetWindow target);

    /// <summary>Runs something while a window of ours is in front, and passes on its handle.</summary>
    Task<T> WithOwnerAsync<T>(TargetWindow target, Func<IntPtr, Task<T>> ask);

    void BringToFront();
}

/// <summary>
/// The two questions before typing. A login marked in Bitwarden asks for the master password, because the mark names it. A
/// login that is new in a program asks Windows, and where Windows cannot do that, the master password as well.
/// </summary>
public sealed class UserProof(IWindowsConsent windows, IProofScreen screen, Func<MasterPasswordFacts?> getFacts, TimeProvider clock) : IUserProof
{
    public const int MostWrongAnswers = 3;
    public static readonly TimeSpan WaitAfterWrongAnswers = TimeSpan.FromSeconds(30);

    private long? _blocked;

    public TimeSpan Wait => _blocked is { } since && clock.GetElapsedTime(since) is var elapsed && elapsed < WaitAfterWrongAnswers ? WaitAfterWrongAnswers - elapsed : TimeSpan.Zero;

    public async Task<Proof> AskAsync(ProofRequest request, TargetWindow target)
    {
        var goal = $"{AppName.Visible} types “{request.Login}” into the program {request.Program} for the first time.";
        if (!request.IsMarked)
        {
            var message = $"{AppName.Visible} wants to type “{request.Login}” into the program {request.Program} for the first time.";
            switch (await screen.WithOwnerAsync(target, owner => windows.AskAsync(owner, message)))
            {
                case ConsentAnswer.Yes:
                    return Proof.Given;
                case ConsentAnswer.No:
                    return Proof.Refused;
                case ConsentAnswer.NotSetUp:
                    goal += " Your Windows has no PIN or fingerprint set up, so please type your master password.";
                    break;
                default:
                    goal += " Windows did not ask for your PIN or fingerprint, so please type your master password.";
                    break;
            }
        }

        if (Wait > TimeSpan.Zero)
        {
            return Proof.MustWait;
        }

        if (!MasterPasswordCheck.CanCheck(getFacts()))
        {
            return Proof.CannotCheck;
        }

        var wrong = 0;
        var question = request.IsMarked
            ? new MasterPasswordQuestion("Type your master password",
                $"You marked “{request.Login}” in Bitwarden, so that it asks each time. It goes into {HotkeyNotes.Quote(request.Title, "this window")}.", CheckAsync, () => wrong < MostWrongAnswers)
            : new MasterPasswordQuestion("Is it you?", goal, CheckAsync, () => wrong < MostWrongAnswers);
        return await screen.AskMasterPasswordAsync(question, target) switch
        {
            MasterPasswordAnswer.Right => Proof.Given,
            MasterPasswordAnswer.CannotCheck => Proof.CannotCheck,
            _ => Wait > TimeSpan.Zero ? Proof.MustWait : Proof.Refused,
        };

        async Task<MasterPasswordAnswer> CheckAsync(string password)
        {
            // The answer is worked out from what is here now, because a sync can come in between.
            var facts = getFacts();
            var answer = await Task.Run(() => MasterPasswordCheck.Check(password, facts));
            if (answer == MasterPasswordAnswer.Wrong && ++wrong >= MostWrongAnswers)
            {
                _blocked = clock.GetTimestamp();
            }

            return answer;
        }
    }

    public void BringToFront() => screen.BringToFront();
}
