using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>From a made-up vault to its rules.</summary>
public class VaultRulesTests
{
    private const string Rule = """{"Title":"mail","Sequence":"{PASSWORD}"}""";

    private static readonly byte[] AccountKey = [.. Enumerable.Range(0, 64).Select(i => (byte)i)];

    [Fact]
    public void RulesAndTheirLoginsAreRead()
    {
        var vault = Read(CreateEntry("b", Rule, Rule), CreateEntry("a", Rule), new Cipher { Id = "c", Name = Encrypt("c") });

        Assert.Equal(["b", "b", "a"], vault.Rules.Select(rule => rule.Field.Name));
        Assert.Equal([("b", "user of b"), ("b", "user of b"), ("a", "user of a")], vault.Rules.Select(rule => (rule.Field.Name, rule.Field.UserName)));
        Assert.Null(vault.Notice);
    }

    [Fact]
    public void BrokenEntryDoesNotTakeTheOthersWithIt()
    {
        var nameless = CreateEntry("nameless", Rule);
        nameless.Fields = [new() { Value = Encrypt("x") }, null!, new() { Name = "" }, .. nameless.Fields!];
        var broken = CreateEntry("broken", Rule);
        broken.Fields = [new() { Name = "2.x" }, new() { Name = Encrypt("pin", new byte[64]) }, .. broken.Fields!];
        var brokenRule = CreateEntry("broken rule");
        brokenRule.Fields = [new() { Name = Encrypt("AutoType:Custom"), Value = "?" }];

        var vault = Read(null!, nameless, broken, brokenRule, CreateEntry("good", Rule));

        Assert.Equal(["nameless", "broken", "good"], vault.Rules.Select(rule => rule.Field.Name));
        Assert.Equal("2 entries could not be read.", vault.Notice);
    }

    [Theory]
    [InlineData("no JSON, but a secret")]
    [InlineData("null")]
    [InlineData("""{"Title":"(secret"}""")]
    public void RuleThatIsNoneIsCountedAndItsTextIsNotLogged(string text)
    {
        var logger = new Lines();

        var vault = VaultRules.Read(new SyncResponse { Ciphers = [CreateEntry("a", text, Rule)] }, AccountKey, logger);

        Assert.Single(vault.Rules);
        Assert.Equal("1 rule is not valid and is not used.", vault.Notice);
        Assert.Contains("id of a", Assert.Single(logger));
        Assert.DoesNotContain("secret", logger[0]);
    }

    [Theory]
    [InlineData("""{"Title":"(secret"}""", "The title pattern has an open bracket. Close it with )")]
    [InlineData("""{"Process":"secret\\"}""", "The program pattern ends with a \\.")]
    [InlineData("""{"Target":"[secret","Type":1}""", "The program pattern has an open bracket. Close it with ]")]
    [InlineData("""{"Title":"a","ExcludeTitle":"\\p{secret}"}""", "The title pattern of the exception has a mistake.")]
    public void ABrokenRuleSaysWhichPartInPlainWords(string rule, string start)
    {
        var broken = Assert.Single(Read(CreateEntry("a", rule)).Broken);
        Assert.StartsWith(start, broken.Problem);
        Assert.EndsWith(" Correct it in your vault.", broken.Problem);
        Assert.DoesNotContain("secret", broken.Problem);
    }

    [Fact]
    public void RuleWorksWhenOnlyTheNameCannotBeRead()
    {
        var entry = CreateEntry("a", Rule);
        entry.Name = "?";

        Assert.Null(Assert.Single(Read(entry).Rules).Field.Name);
    }

    [Fact]
    public void TrashAndArchiveAreLeftOut()
    {
        // As the server sends it
        var json = $$"""
            {"ciphers":[
                {"id":"1","deletedDate":"2026-01-01T00:00:00Z","fields":[{{Field()}}]},
                {"id":"2","archivedDate":"2026-01-01T00:00:00Z","fields":[{{Field()}}]},
                {"id":"3","deletedDate":null,"archivedDate":null,"fields":[{{Field()}}]}
            ]}
            """;
        static string Field() => $$"""{"name":"{{Encrypt("AutoType:Custom")}}","value":"{{Encrypt(Rule)}}"}""";

        var vault = Read(JsonSerializer.Deserialize<SyncResponse>(json, JsonSerializerOptions.Web)!.Ciphers!);

        Assert.Equal("3", Assert.Single(vault.Rules).Cipher.Id);
        Assert.Null(vault.Notice);
    }

    [Fact]
    public void EntryWithAKeyOfItsOwnIsRead()
    {
        byte[] ownKey = [.. AccountKey.Reverse()];
        var own = CreateEntry("own", ownKey, Rule);
        own.Key = Encrypt(ownKey, AccountKey);
        var broken = CreateEntry("broken", ownKey, Rule);
        broken.Key = Encrypt(ownKey, ownKey);
        var tooShort = CreateEntry("too short", ownKey, Rule);
        tooShort.Key = Encrypt(ownKey[..32], AccountKey);

        var vault = Read(own, broken, tooShort, CreateEntry("plain", Rule));

        Assert.Equal([("own", "user of own"), ("plain", "user of plain")], vault.Rules.Select(rule => (rule.Field.Name, rule.Field.UserName)));
        Assert.Equal("2 entries could not be read.", vault.Notice);
    }

    [Fact]
    public void EntriesOfAnOrganizationAreCounted()
    {
        var (one, two) = (CreateEntry("one", new byte[64], Rule), CreateEntry("two", new byte[64], Rule));
        (one.OrganizationId, two.OrganizationId) = ("o", "o");
        var withoutFields = new Cipher { OrganizationId = "o" };

        Assert.Equal("1 entry with custom fields belongs to an organization. VaultHand cannot read it.", Read(one, withoutFields).Notice);
        Assert.Equal("2 entries with custom fields belong to an organization. VaultHand cannot read them.", Read(one, two).Notice);
    }

    private static VaultRules Read(params Cipher[] entries)
    {
        return VaultRules.Read(new SyncResponse { Ciphers = entries }, AccountKey, NullLogger.Instance);
    }

    private static Cipher CreateEntry(string name, params string[] rules) => CreateEntry(name, AccountKey, rules);

    internal static Cipher CreateEntry(string name, byte[] key, params string[] rules)
    {
        return new Cipher
        {
            Id = "id of " + name,
            Name = Encrypt(name, key),
            Login = new() { Username = Encrypt("user of " + name, key), Password = Encrypt("password of " + name, key) },
            Fields = [.. rules.Select(rule => new Field1 { Name = Encrypt("AutoType:Custom", key), Value = Encrypt(rule, key) })],
        };
    }

    private static string Encrypt(string text, byte[]? key = null) => Encrypt(Encoding.UTF8.GetBytes(text), key ?? AccountKey);

    internal static string Encrypt(byte[] data, byte[] key)
    {
        var iv = new byte[16];
        using var aes = Aes.Create();
        aes.Key = key[..32];
        var encrypted = aes.EncryptCbc(data, iv);
        var mac = HMACSHA256.HashData(key[32..], (byte[])[.. iv, .. encrypted]);
        return $"2.{Convert.ToBase64String(iv)}|{Convert.ToBase64String(encrypted)}|{Convert.ToBase64String(mac)}";
    }

    private sealed class Lines : List<string>, ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Add($"{formatter(state, exception)} {exception}");
        }
    }
}