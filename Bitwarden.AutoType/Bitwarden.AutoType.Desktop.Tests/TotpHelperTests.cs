using Bitwarden.AutoType.Desktop.Helpers;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The secrets, times and codes are the published ones of RFC 6238, appendix B.</summary>
public class TotpHelperTests
{
    private const string Sha1 = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
    private const string Sha256 = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZA====";
    private const string Sha512 = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNA=";

    [Theory]
    [InlineData(59, Sha1, "SHA1", "94287082")]
    [InlineData(59, Sha256, "SHA256", "46119246")]
    [InlineData(59, Sha512, "SHA512", "90693936")]
    [InlineData(1111111109, Sha1, "sha1", "07081804")]
    [InlineData(1111111109, Sha256, "SHA-256", "68084774")]
    [InlineData(1111111109, Sha512, "SHA512", "25091201")]
    [InlineData(20000000000, Sha1, "SHA1", "65353130")]
    [InlineData(20000000000, Sha256, "SHA256", "77737706")]
    [InlineData(20000000000, Sha512, "SHA512", "47863826")]
    public void AddressGivesTheCodesOfTheStandard(long seconds, string secret, string algorithm, string code)
    {
        var address = $"otpauth://totp/Example:user%40example.com?secret={secret}&issuer=Example&algorithm={algorithm}&digits=8&period=30";

        Assert.Equal(code, TotpHelper.GenerateTotpCode(address, At(seconds)));
    }

    [Theory]
    [InlineData("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ")]
    [InlineData(" gezd gnbv gy3t qojq gezd gnbv gy3t qojq ")]
    [InlineData("GEZD-GNBV-GY3T-QOJQ-GEZD-GNBV-GY3T-QOJQ")]
    [InlineData("otpauth://totp/x?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ")]
    [InlineData("OTPAUTH://TOTP/x?secret=GEZD%20GNBV%20GY3T%20QOJQ%20GEZD%20GNBV%20GY3T%20QOJQ&digits=&period=")]
    public void SixDigitsAndThirtySecondsAreUsual(string secret)
    {
        Assert.Equal("287082", TotpHelper.GenerateTotpCode(secret, At(59)));
    }

    [Fact]
    public void PeriodCounts()
    {
        // With 60 seconds, second 119 is in step 1, as second 59 is with 30.
        Assert.Equal("287082", TotpHelper.GenerateTotpCode($"otpauth://totp/x?secret={Sha1}&period=60", At(119)));
    }

    [Theory]
    [InlineData("steam://GEZDGNBVGY3TQOJQ", "Steam")]
    [InlineData("otpauth://hotp/x?secret=GEZDGNBVGY3TQOJQ&counter=1", "follow the clock")]
    [InlineData("otpauth://totp/x?secret=GEZDGNBVGY3TQOJQ&algorithm=MD5", "does not know")]
    [InlineData("otpauth://totp/x?secret=GEZDGNBVGY3TQOJQ&digits=0", "not valid")]
    [InlineData("otpauth://totp/x?secret=GEZDGNBVGY3TQOJQ&period=-30", "not valid")]
    [InlineData("otpauth://totp/x", "secret")]
    [InlineData("0189!", "secret")]
    [InlineData(" ", "secret")]
    public void NoCodeRatherThanAWrongOne(string secret, string reason)
    {
        var failure = Assert.Throws<NotSupportedException>(() => TotpHelper.GenerateTotpCode(secret, At(59)));

        Assert.Contains(reason, failure.Message);
        Assert.DoesNotContain("GEZD", failure.Message);
    }

    private static DateTime At(long seconds) => DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
}
