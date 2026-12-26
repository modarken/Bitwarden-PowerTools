using System;
using Microsoft.Extensions.Logging;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>What happens with an error that nobody caught. The app goes on.</summary>
public sealed class UnexpectedErrors(ILogger<UnexpectedErrors> logger, TimeProvider? timeProvider = null)
{
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private (string Reason, long At)? _last;

    /// <summary>Has one sentence for the user.</summary>
    public event EventHandler<string>? Occurred;

    public void Handle(Exception exception)
    {
        // An error in drawing comes back with every picture.
        var reason = Describe(exception);
        if (_last is { } last && last.Reason == reason && _timeProvider.GetElapsedTime(last.At) < Pause)
        {
            return;
        }

        _last = (reason, _timeProvider.GetTimestamp());
        logger.LogError("Unexpected error: {Reason}", reason);
        Occurred?.Invoke(this, $"Something went wrong in {AppName.Visible}. It goes on running. If something does not work, start it again.");
    }

    /// <summary>The types and the places in the code. The messages can hold a name, an address or a part of a rule.</summary>
    public static string Describe(Exception exception)
    {
        var inner = exception.GetBaseException();
        var type = inner == exception ? exception.GetType().Name : $"{exception.GetType().Name}, {inner.GetType().Name}";
        return $"{type}{Environment.NewLine}{inner.StackTrace}";
    }
}