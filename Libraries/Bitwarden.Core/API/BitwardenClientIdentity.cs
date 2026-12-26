using System.Net.Http.Headers;
using System.Reflection;

namespace Bitwarden.Core.API;

/// <summary>
/// What this program tells a Bitwarden-compatible server about itself.
/// Bitwarden's own clients send these headers with every request, so they are set once, on the shared HTTP client.
/// </summary>
/// <remarks>
/// <para>
/// Servers use <c>Bitwarden-Client-Version</c> to decide whether a client can handle an account's encryption.
/// Vaultwarden 1.38.0 and Bitwarden's own server refuse a sign-in without it ("version_header_missing"), and they
/// refuse accounts with the newer "V2" encryption to clients older than 2026.10.1 (2026.10.2 for desktop device types).
/// </para>
/// <para>
/// This program reads V1 accounts only: AES-CBC with HMAC and a PBKDF2 master key, see <c>BitwardenCrypto</c>.
/// It therefore sends its own version number, which is true and far below that limit. A V1 account may sign in from any
/// version, and a V2 account is refused cleanly instead of being read wrongly. Do not raise the number to get past a
/// refusal; add V2 support to <c>BitwardenCrypto</c> first.
/// </para>
/// </remarks>
public static class BitwardenClientIdentity
{
    public const string ClientNameHeader = "Bitwarden-Client-Name";
    public const string ClientVersionHeader = "Bitwarden-Client-Version";
    public const string DeviceTypeHeader = "Device-Type";

    /// <summary>
    /// "desktop" and device type 6 (WindowsDesktop) belong together: servers derive the kind of client from the type.
    /// See https://github.com/bitwarden/server/blob/main/src/Libraries/Clients/DeviceTypes.cs
    /// </summary>
    public const string ClientName = "desktop";

    /// <inheritdoc cref="ClientName"/>
    public const string DeviceType = "6";

    /// <summary>
    /// The OAuth client id in the sign-in form. It is not a description of the program: a server binds a refresh token to
    /// the id it was issued for, so changing it would sign out every device that was authorized with a password.
    /// </summary>
    public const string OAuthClientId = "browser";

    /// <summary>The oldest version that servers let read a V2 account. This program has to stay below it.</summary>
    public static readonly Version FirstVersionForV2Encryption = new(2026, 10, 1);

    /// <summary>The version of the running program, for example "1.4.1".</summary>
    public static string ClientVersion { get; } = FormatVersion(Assembly.GetEntryAssembly() ?? typeof(BitwardenClientIdentity).Assembly);

    /// <summary>Servers parse the header as a semantic version, which has exactly three numbers.</summary>
    public static string FormatVersion(Assembly assembly)
    {
        return (assembly.GetName().Version ?? new Version(0, 0, 0)).ToString(3);
    }

    public static void ApplyTo(HttpRequestHeaders headers)
    {
        headers.Add(ClientNameHeader, ClientName);
        headers.Add(ClientVersionHeader, ClientVersion);
        headers.Add(DeviceTypeHeader, DeviceType);
    }
}