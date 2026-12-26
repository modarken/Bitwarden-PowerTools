using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Bitwarden.AutoType.Desktop.Models;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>Finds logins that could belong to a window by its name. A guess is only offered, never typed by itself.</summary>
public static class LoginGuess
{
    private const int MostGuesses = 5;
    private const int ShortestWord = 3;

    /// <summary>Words that stand in the titles of many sign-in windows, whatever the program is.</summary>
    private static readonly HashSet<string> CommonWords =
    [
        "and", "for", "from", "the", "with", "you", "your", "access", "account", "app", "authentication", "client", "connect", "enter", "log", "login", "logon", "new",
        "online", "password", "please", "server", "sign", "signin", "user", "welcome", "window", "windows",
    ];

    /// <summary>Endings under which a country hands out names, as in "example.co.uk".</summary>
    private static readonly HashSet<string> SecondLevelEndings = ["ac", "co", "com", "edu", "gov", "gob", "gouv", "net", "ne", "or", "org"];

    /// <summary>The best guess first.</summary>
    public static IReadOnlyList<LoginInfo> Find(IEnumerable<LoginInfo> logins, string title, string program)
    {
        var words = SplitIntoWords(title);
        var programWords = SplitIntoWords(program);
        var programName = string.Concat(programWords);
        return [.. logins
            .Select(login => (Login: login, Length: GetLengthOfMatch(login)))
            .Where(match => match.Length > 0)
            .OrderByDescending(match => match.Length)
            .ThenBy(match => match.Login.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MostGuesses)
            .Select(match => match.Login)];

        int GetLengthOfMatch(LoginInfo login)
        {
            var name = SplitIntoWords(login.Name);
            var length = name.Distinct().Where(word => Counts(word) && (words.Contains(word) || programWords.Contains(word))).Sum(word => word.Length);
            length = Math.Max(length, GetLengthAsProgram(name));
            foreach (var host in login.Hosts)
            {
                var main = SplitIntoWords(GetMainPart(host));
                length = Math.Max(length, GetLengthAsProgram(main));
                if (main.Any(Counts) && IsPhraseIn(main, words))
                {
                    length = Math.Max(length, main.Sum(word => word.Length));
                }
            }

            return length;
        }

        int GetLengthAsProgram(string[] name)
        {
            return programName.Length >= ShortestWord && string.Concat(name) == programName ? programName.Length : 0;
        }
    }

    /// <summary>"harbour-vpn" from "login.harbour-vpn.co.uk". Empty for an address of numbers.</summary>
    internal static string GetMainPart(string host)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out _))
        {
            return "";
        }

        var labels = host.ToLowerInvariant().Split('.', StringSplitOptions.RemoveEmptyEntries);
        return labels.Length switch
        {
            0 => "",
            1 => labels[0],
            > 2 when labels[^1].Length == 2 && SecondLevelEndings.Contains(labels[^2]) => labels[^3],
            _ => labels[^2],
        };
    }

    private static bool Counts(string word) => word.Length >= ShortestWord && word.Any(char.IsLetter) && !CommonWords.Contains(word);

    private static bool IsPhraseIn(string[] phrase, string[] words)
    {
        return Enumerable.Range(0, Math.Max(0, words.Length - phrase.Length + 1)).Any(start => words.AsSpan(start, phrase.Length).SequenceEqual(phrase));
    }

    private static string[] SplitIntoWords(string text)
    {
        return new string([.. text.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }
}
