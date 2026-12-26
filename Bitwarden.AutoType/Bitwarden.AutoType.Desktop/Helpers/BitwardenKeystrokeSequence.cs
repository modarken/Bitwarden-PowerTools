using System;
using System.Collections.Generic;
using System.Linq;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;
using Bitwarden.Core.Models;

namespace Bitwarden.AutoType.Desktop.Helpers;

/// <summary>A sequence, filled with the values of one login.</summary>
/// <param name="decryptor">Returns null or throws for a value that cannot be read.</param>
public sealed class BitwardenKeystrokeSequence(
    IReadOnlyList<SequencePart> sequence,
    IKeystrokeConfiguration? configuration,
    Cipher cipher,
    Func<string, string?> decryptor,
    TimeProvider? timeProvider = null) : IKeystrokeProvider
{
    public BitwardenKeystrokeSequence(string sequence, IKeystrokeConfiguration? configuration, Cipher cipher, Func<string, string?> decryptor, TimeProvider? timeProvider = null)
        : this(SequenceParser.Parse(sequence), configuration, cipher, decryptor, timeProvider)
    {
    }

    public IKeystrokeConfiguration Configuration { get; } = configuration ?? new DefaultKeystrokeConfiguration();

    public IEnumerable<EmulatedKeystroke> Provide()
    {
        var result = new List<EmulatedKeystroke>();
        var heldModifiers = new HashSet<byte>();
        foreach (var part in sequence)
        {
            result.AddRange(Provide(part, isModifierHeld: heldModifiers.Count > 0));
            if (part is SequencePart.Key { Keystroke: { VirtualKey: byte key } keystroke } && HeldKeys.IsModifier(key))
            {
                _ = keystroke.DirectionType == EmulatedKeystrokeTypes.Down ? heldModifiers.Add(key) : heldModifiers.Remove(key);
            }
        }

        return result;
    }

    private IEnumerable<EmulatedKeystroke> Provide(SequencePart part, bool isModifierHeld)
    {
        return part switch
        {
            SequencePart.Text text => KeystrokeSequence.FromText(text.Value, isModifierHeld),
            SequencePart.Key key => [key.Keystroke],
            SequencePart.Pause pause => [new EmulatedKeystroke { Delay = pause.Time }],
            SequencePart.Login { Value: LoginValue.OneTimeCode } => [ProvideOneTimeCode(Read("one-time code", cipher.Login?.Totp))],
            SequencePart.Login login => KeystrokeSequence.FromText(GetValue(login.Value)),
            SequencePart.Field field => KeystrokeSequence.FromText(GetField(field.Name)),
            SequencePart.ClearField =>
            [
                new EmulatedKeystroke { VirtualKey = (byte)VirtualKeys.Control, DirectionType = EmulatedKeystrokeTypes.Down },
                new EmulatedKeystroke { VirtualKey = (byte)VirtualKeys.A },
                new EmulatedKeystroke { VirtualKey = (byte)VirtualKeys.Control, DirectionType = EmulatedKeystrokeTypes.Up },
                new EmulatedKeystroke { VirtualKey = (byte)VirtualKeys.Delete },
            ],
            SequencePart.NextPress => [],
            { Problem: { } problem } => throw new SequenceException(problem),
            _ => throw new InvalidOperationException(),
        };
    }

    private string GetValue(LoginValue value)
    {
        var (what, cipherText) = value switch
        {
            LoginValue.Name => ("name", cipher.Name),
            LoginValue.UserName => ("username", cipher.Login?.Username),
            LoginValue.Password => ("password", cipher.Login?.Password),
            LoginValue.Url => ("address", cipher.Login?.Uri ?? cipher.Login?.Uris?.FirstOrDefault()?.Uri),
            LoginValue.Notes => ("notes", cipher.Notes),
            LoginValue.PreviousPassword => ("previous password", cipher.PasswordHistory?.Where(old => !string.IsNullOrEmpty(old?.Password)).MaxBy(old => old.LastUsedDate)?.Password),
            _ => throw new ArgumentOutOfRangeException(nameof(value)),
        };

        return Read(what, cipherText);
    }

    private string GetField(string name)
    {
        var field = cipher.Fields?.FirstOrDefault(f => !string.IsNullOrEmpty(f?.Name)
            && string.Equals(Decrypt(f.Name), name, StringComparison.InvariantCultureIgnoreCase));

        return Read($"field \"{name}\"", field?.Value);
    }

    private string Read(string what, string? cipherText)
    {
        if (string.IsNullOrEmpty(cipherText))
        {
            throw new SequenceException($"the login has no {what}");
        }

        // A line break that was copied along would work like Enter, and nobody has asked for that.
        return Decrypt(cipherText)?.TrimEnd('\r', '\n') switch
        {
            null => throw new SequenceException($"the {what} of the login could not be read"),
            "" => throw new SequenceException($"the login has no {what}"),
            var text => text,
        };
    }

    private string? Decrypt(string cipherText)
    {
        try
        {
            return decryptor(cipherText);
        }
        catch (Exception)
        {
            // Not even the form of an encrypted value
            return null;
        }
    }

    private EmulatedKeystroke ProvideOneTimeCode(string secret)
    {
        try
        {
            _ = GetCode(); // shows now whether the secret can be used
        }
        catch (NotSupportedException e)
        {
            throw new SequenceException(e.Message);
        }

        return new EmulatedKeystroke { CreateText = GetCode, GetWait = () => TotpHelper.GetWait(secret, GetTime()) };

        string GetCode() => TotpHelper.GenerateTotpCode(secret, GetTime());

        DateTime GetTime() => (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;
    }
}
