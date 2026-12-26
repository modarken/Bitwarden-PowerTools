using System;
using System.Globalization;
using System.Linq;
using Bitwarden.Core.API;

namespace Bitwarden.AutoType.Desktop.Services;

/// <param name="Facts">What the user has to compare, one fact on each line. Empty when there is nothing to compare.</param>
/// <param name="Advice">When to say yes.</param>
/// <param name="AcceptLabel">The button for yes. The other one is always "No".</param>
public sealed record ServerQuestionInfo(string Title, string Text, string Facts, string Advice, string AcceptLabel);

/// <summary>The words for each question about the server.</summary>
public static class ServerQuestionText
{
    public static ServerQuestionInfo Describe(ServerQuestion question, DateTimeOffset now)
    {
        return question switch
        {
            CertificateQuestion { Certificate: var certificate } => DescribeCertificate(certificate, now),
            PlainHttpQuestion http => new ServerQuestionInfo(
                "Use this server without encryption?",
                $"The address of {http.Server} starts with http, not https. Anybody on the way to the server can read your sign-in and use it. {AppName.Visible} sends nothing to it until you agree.",
                string.Empty,
                "Say yes only if you trust the whole network between this PC and the server. It is better to set up https on the server.",
                "Yes, Use http"),
            WeakerKeyQuestion weaker => new ServerQuestionInfo(
                "Did you lower the protection of your master password?",
                "The server asks for a weaker key setting for this account than before. A false server does this to find out your master password.",
                $"Before: {Number(weaker.KnownIterations)} iterations\nNow: {Number(weaker.AskedIterations)} iterations",
                "Say yes only if you changed the key setting (KDF iterations) of your account yourself.",
                "Yes, I Lowered It"),
            _ => throw new ArgumentOutOfRangeException(nameof(question)),
        };
    }

    public static string DescribeTrusted(TrustedCertificate certificate)
    {
        return $"For {certificate.Server} {AppName.Visible} accepts one certificate that Windows does not trust. SHA-256 fingerprint: {FormatFingerprint(certificate.Sha256)}";
    }

    private static ServerQuestionInfo DescribeCertificate(ServerCertificate certificate, DateTimeOffset now)
    {
        var problem = certificate switch
        {
            _ when certificate.NotAfter < now => "It has expired.",
            _ when certificate.NotBefore > now => "It is not valid yet.",
            { IsForAnotherName: true } => "It was issued for another address.",
            _ => "Windows does not know who issued it.",
        };

        var facts = string.Join('\n',
            $"Issued to: {certificate.Name}",
            $"Issued by: {certificate.Issuer}",
            $"Valid: {Date(certificate.NotBefore)} to {Date(certificate.NotAfter)}",
            $"SHA-256 fingerprint: {FormatFingerprint(certificate.Sha256)}");

        var advice = certificate.WasTrustedByWindows
            ? "Until now this server had a certificate that Windows trusts. Say yes only if you put this one there yourself, and not in a foreign network."
            : "Say yes only if this is your own server and its certificate has this fingerprint. Otherwise somebody may be pretending to be your server.";

        return certificate.ReplacesTrusted
            ? new ServerQuestionInfo(
                "The certificate of your server has changed. Trust the new one?",
                $"{certificate.Server} shows another certificate than the one you accepted, and Windows does not trust it. {problem} {AppName.Visible} sends nothing to it until you agree.",
                facts,
                advice,
                "Yes, Trust the New One")
            : new ServerQuestionInfo(
                "Trust this certificate?",
                $"Windows does not trust the certificate of {certificate.Server}. {problem} {AppName.Visible} sends nothing to it until you agree.",
                facts,
                advice,
                "Yes, Trust This One");
    }

    private static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Date(DateTimeOffset value) => value.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>In pairs, as browsers show it.</summary>
    private static string FormatFingerprint(string sha256)
    {
        return string.Join(' ', sha256.Chunk(2).Select(pair => new string(pair)));
    }
}
