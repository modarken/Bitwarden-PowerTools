using System.Collections.Generic;
using System.Text;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>Says for which windows a rule is, in words where its patterns are only plain text.</summary>
public static class RuleText
{
    public static string Describe(AutoTypeCustomField field)
    {
        if (!AutoTypeRuleMatcher.UsesCombinedRules(field))
        {
            return string.IsNullOrWhiteSpace(field.Target) ? "No window" : field.Type switch
            {
                TargetTypes.Process => DescribeProgram(field.Target),
                TargetTypes.Class => $"Class {Read(field.Target).Text}",
                _ => DescribeTitle(field.Target, isAlone: true),
            };
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(field.Process))
        {
            parts.Add(DescribeProgram(field.Process));
        }

        if (!string.IsNullOrWhiteSpace(field.Title))
        {
            parts.Add(DescribeTitle(field.Title, isAlone: parts.Count == 0));
        }

        if (!string.IsNullOrWhiteSpace(field.Class))
        {
            parts.Add($"{(parts.Count == 0 ? "Class" : "class")} {Read(field.Class).Text}");
        }

        return string.Join(", ", parts);
    }

    /// <summary>
    /// A web page can take any title, so a rule that looks at nothing else is a way for it to get the login.
    /// </summary>
    public static bool LooksOnlyAtTitle(AutoTypeCustomField field)
    {
        return AutoTypeRuleMatcher.UsesCombinedRules(field)
            ? string.IsNullOrWhiteSpace(field.Process) && string.IsNullOrWhiteSpace(field.Class)
            : field.Type is null or TargetTypes.Title && !string.IsNullOrWhiteSpace(field.Target);
    }

    private static string DescribeProgram(string? pattern) => Read(pattern) is var (text, isWhole, isPlain) && isPlain && !isWhole ? $"Programs with “{text}”" : text;

    private static string DescribeTitle(string? pattern, bool isAlone) => Read(pattern) switch
    {
        (var text, true, true) => $"“{text}”",
        (var text, false, true) => $"{(isAlone ? "Title" : "title")} contains “{text}”",
        var (text, _, _) => $"{(isAlone ? "Title" : "title")} fits {text}",
    };

    /// <summary>The text that a pattern stands for, or the pattern itself when it is more than a text.</summary>
    internal static (string Text, bool IsWhole, bool IsPlain) Read(string? pattern)
    {
        pattern ??= "";
        var (start, end) = (0, pattern.Length);
        var isWhole = end > 1 && pattern[0] == '^' && pattern[^1] == '$' && (pattern[^2] != '\\' || (end > 2 && pattern[^3] == '\\'));
        if (isWhole)
        {
            (start, end) = (1, end - 1);
        }

        var text = new StringBuilder();
        for (var i = start; i < end; i++)
        {
            if (pattern[i] == '\\' && i + 1 < end && !char.IsLetterOrDigit(pattern[i + 1]))
            {
                text.Append(pattern[++i]);
            }
            else if (@"\^$.[]{}()|*+?".Contains(pattern[i]))
            {
                return (pattern, isWhole, false);
            }
            else
            {
                text.Append(pattern[i]);
            }
        }

        return (text.ToString(), isWhole, true);
    }
}