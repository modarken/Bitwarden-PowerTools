using Bitwarden.AutoType.Desktop.Services;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

public class UnexpectedErrorsTests
{
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly Lines _log = new();
    private readonly List<string> _shown = [];

    [Fact]
    public void ErrorIsLoggedWithoutItsMessageAndShownInOneSentence()
    {
        Create().Handle(Throw(new InvalidOperationException("secret", new FormatException("secret"))));

        var line = Assert.Single(_log);
        Assert.Contains("InvalidOperationException, FormatException", line);
        Assert.DoesNotContain("secret", line + Assert.Single(_shown));
    }

    [Fact]
    public void PlaceInTheCodeIsLogged()
    {
        Create().Handle(Throw(new InvalidOperationException()));

        Assert.Contains(nameof(Throw), Assert.Single(_log));
    }

    [Fact]
    public void SameErrorIsShownOnceAMinute()
    {
        var errors = Create();
        var error = new InvalidOperationException();
        for (var i = 0; i < 100; i++)
        {
            errors.Handle(error);
        }

        Assert.Single(_shown);
        Assert.Single(_log);

        errors.Handle(new FormatException());
        Assert.Equal(2, _shown.Count);

        _clock.Advance(TimeSpan.FromMinutes(1));
        errors.Handle(new FormatException());
        Assert.Equal(3, _shown.Count);
    }

    private static Exception Throw(Exception exception)
    {
        try
        {
            throw exception;
        }
        catch (Exception e)
        {
            return e;
        }
    }

    private UnexpectedErrors Create()
    {
        var errors = new UnexpectedErrors(_log, _clock);
        errors.Occurred += (_, message) => _shown.Add(message);
        return errors;
    }

    private sealed class Lines : List<string>, ILogger<UnexpectedErrors>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Add($"{formatter(state, exception)} {exception}");
        }
    }
}