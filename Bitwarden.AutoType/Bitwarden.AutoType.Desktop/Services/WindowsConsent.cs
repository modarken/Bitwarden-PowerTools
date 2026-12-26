using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Windows.Security.Credentials.UI;

namespace Bitwarden.AutoType.Desktop.Services;

public enum ConsentAnswer
{
    Yes,

    /// <summary>The user closed the question, or gave too many wrong answers.</summary>
    No,

    /// <summary>This Windows has no PIN, fingerprint or face for this user.</summary>
    NotSetUp,

    /// <summary>Windows did not ask or did not answer.</summary>
    Failed,
}

/// <summary>Asks Windows for the PIN, the fingerprint or the face of the user. Tests put an answer in its place.</summary>
public interface IWindowsConsent
{
    /// <param name="owner">The window of ours that the question belongs to.</param>
    /// <param name="message">One sentence that says what the answer allows.</param>
    Task<ConsentAnswer> AskAsync(IntPtr owner, string message);
}

/// <summary>The two calls to Windows, so that the rest can be tested with every answer.</summary>
public interface IConsentCalls
{
    Task<UserConsentVerifierAvailability> CheckAsync(CancellationToken cancellation);

    Task<UserConsentVerificationResult> RequestAsync(IntPtr owner, string message, CancellationToken cancellation);
}

public sealed class WindowsConsentCalls : IConsentCalls
{
    public Task<UserConsentVerifierAvailability> CheckAsync(CancellationToken cancellation) => UserConsentVerifier.CheckAvailabilityAsync().AsTask(cancellation);

    public Task<UserConsentVerificationResult> RequestAsync(IntPtr owner, string message, CancellationToken cancellation)
    {
        // The call that takes a window came with Windows 11.
        return OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
            ? UserConsentVerifierInterop.RequestVerificationForWindowAsync(owner, message).AsTask(cancellation)
            : Task.FromResult(UserConsentVerificationResult.DeviceNotPresent);
    }
}

/// <summary>
/// Whatever Windows does, this comes to an answer: an error, silence or a missing device is never taken for a yes. An
/// answer that comes too late counts for nothing.
/// </summary>
public sealed class WindowsConsent(IConsentCalls calls, TimeProvider clock, ILogger logger) : IWindowsConsent
{
    public static readonly TimeSpan LongestCheck = TimeSpan.FromSeconds(5);

    /// <summary>Time enough to find a finger or a PIN.</summary>
    public static readonly TimeSpan LongestQuestion = TimeSpan.FromSeconds(60);

    public async Task<ConsentAnswer> AskAsync(IntPtr owner, string message)
    {
        try
        {
            var available = await WaitAsync(calls.CheckAsync, LongestCheck);
            if (available != UserConsentVerifierAvailability.Available)
            {
                return available is UserConsentVerifierAvailability.DeviceNotPresent or UserConsentVerifierAvailability.NotConfiguredForUser
                    or UserConsentVerifierAvailability.DisabledByPolicy
                        ? ConsentAnswer.NotSetUp
                        : ConsentAnswer.Failed;
            }

            return await WaitAsync(cancellation => calls.RequestAsync(owner, message, cancellation), LongestQuestion) switch
            {
                UserConsentVerificationResult.Verified => ConsentAnswer.Yes,
                UserConsentVerificationResult.Canceled or UserConsentVerificationResult.RetriesExhausted => ConsentAnswer.No,
                UserConsentVerificationResult.DeviceNotPresent or UserConsentVerificationResult.NotConfiguredForUser
                    or UserConsentVerificationResult.DisabledByPolicy => ConsentAnswer.NotSetUp,
                _ => ConsentAnswer.Failed,
            };
        }
        catch (Exception e)
        {
            logger.LogWarning("Windows did not ask for the PIN: {Reason}", e.GetType().Name);
            return ConsentAnswer.Failed;
        }
    }

    private async Task<T> WaitAsync<T>(Func<CancellationToken, Task<T>> call, TimeSpan longest)
    {
        // Cancelling takes the question from the screen, so that there are never two of them.
        using var cancellation = new CancellationTokenSource();
        try
        {
            return await call(cancellation.Token).WaitAsync(longest, clock);
        }
        catch (TimeoutException)
        {
            await cancellation.CancelAsync();
            throw;
        }
    }
}
