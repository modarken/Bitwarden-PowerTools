using System;
using System.Security.Cryptography;
using Bitwarden.Core.Crypto;

namespace Bitwarden.AutoType.Desktop.Services;

public enum MasterPasswordAnswer
{
    Right,
    Wrong,

    /// <summary>What the check needs is not here.</summary>
    CannotCheck,
}

/// <summary>What a password is checked against. All of it is in memory since the last sync.</summary>
/// <param name="ProtectedKey">The key of the account, locked with the master password, as the server sent it.</param>
/// <param name="Key">The same key, opened.</param>
public sealed record MasterPasswordFacts(string Email, int Iterations, string ProtectedKey, byte[] Key);

/// <summary>Checks a master password on this PC. Nothing is sent, saved or logged.</summary>
public static class MasterPasswordCheck
{
    /// <summary>Takes a moment by design, so call it away from the thread of the windows.</summary>
    public static MasterPasswordAnswer Check(string password, MasterPasswordFacts? facts)
    {
        if (facts is null || !CanCheck(facts))
        {
            return MasterPasswordAnswer.CannotCheck;
        }

        if (password.Length == 0)
        {
            return MasterPasswordAnswer.Wrong;
        }

        var masterKey = BitwardenCrypto.DeriveMasterKey(password, facts.Email, facts.Iterations);
        byte[]? opened = null;
        try
        {
            opened = BitwardenCrypto.DecryptEncryptionKey(facts.ProtectedKey, masterKey);
            return opened is not null && CryptographicOperations.FixedTimeEquals(opened, facts.Key) ? MasterPasswordAnswer.Right : MasterPasswordAnswer.Wrong;
        }
        catch (CryptographicException)
        {
            // The older form has no check of its own, so a wrong key shows only as text that cannot be read.
            return MasterPasswordAnswer.Wrong;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(masterKey);
            CryptographicOperations.ZeroMemory(opened);
        }
    }

    public static bool CanCheck(MasterPasswordFacts? facts)
    {
        return facts is { Email.Length: > 0, Iterations: > 0, Key.Length: 64 } && CanRead(facts.ProtectedKey);
    }

    /// <summary>The two forms "0.iv|data" and "2.iv|data|mac".</summary>
    private static bool CanRead(string protectedKey)
    {
        if (protectedKey is not ['0' or '2', '.', ..])
        {
            return false;
        }

        var parts = protectedKey[2..].Split('|');
        return parts.Length == (protectedKey[0] == '0' ? 2 : 3) && Array.TrueForAll(parts, part => part.Length > 0 && Convert.TryFromBase64String(part, new byte[part.Length], out _));
    }
}
