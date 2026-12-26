namespace Bitwarden.Core.Crypto;

/// <summary>
/// The server says how the master password is turned into a key. A low number of iterations makes the result easy to
/// guess, so there is a limit below which nothing derived from the password is sent.
/// </summary>
public static class KeyDerivationLimits
{
    /// <summary>
    /// The limit of Bitwarden's own clients before a sign-in: PBKDF2KdfConfig.PRELOGIN_ITERATIONS_MIN in
    /// https://github.com/bitwarden/clients/blob/6fdd01bf2bdcee11012e77942ebdff66062b3296/libs/legacy-crypto/src/models/kdf-config.ts
    /// and PBKDF2_MIN_ITERATIONS in
    /// https://github.com/bitwarden/sdk-internal/blob/1de9a6a8fa3a2839601cf5b0789cde2611406f2b/crates/bitwarden-crypto/src/keys/kdf.rs
    /// </summary>
    public const int MinPbkdf2Iterations = 5000;
}
