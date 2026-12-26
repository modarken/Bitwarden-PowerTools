using System.Globalization;
using Bitwarden.Core.Crypto;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

public class BitwardenCryptoTests
{
    /// <summary>The values come from the PBKDF2 of Node.js, with 5,000 rounds and UTF-8. The accounts are made up.</summary>
    [Theory]
    [InlineData("made-up password", "user@example.com", "ItpTc2Wpr637olZfVXGnJcHT7B+8TYt6ztF49HX/SN4=", "IP1C4Ww+JShzwCDkNBEgpmdPXDfiSL23X2gQ4xGIRy8=")]
    [InlineData("made-up password", " USER@example.com ", "ItpTc2Wpr637olZfVXGnJcHT7B+8TYt6ztF49HX/SN4=", "IP1C4Ww+JShzwCDkNBEgpmdPXDfiSL23X2gQ4xGIRy8=")]
    [InlineData("P\u00e4ssw\u00f6rd \u00df \u20ac", "M\u00fcller@Example.com", "0EE2NMRT5DI2AYydDnriilKYd53R84Ja7iLCqH+1NwI=", "4VayBlqIUiPqkZiATn4Z02Q3j09cWTfCAV2J12pc3zc=")]
    public void KeyAndHashAreThoseOfOtherImplementations(string password, string email, string key, string hash)
    {
        var masterKey = BitwardenCrypto.DeriveMasterKey(password, email, 5000);

        Assert.Equal(key, Convert.ToBase64String(masterKey));
        Assert.Equal(hash, BitwardenCrypto.DeriveMasterPasswordHashFromMasterKey(masterKey, password));
        Assert.Equal(hash, BitwardenCrypto.DeriveMasterPasswordHash(password, email, 5000));
    }

    [Fact]
    public void LanguageOfThePcDoesNotChangeTheKey()
    {
        var expected = BitwardenCrypto.DeriveMasterKey("p", "info@example.com", 1);
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR"); // where I is not the capital of i
            Assert.Equal(expected, BitwardenCrypto.DeriveMasterKey("p", "INFO@example.com", 1));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}