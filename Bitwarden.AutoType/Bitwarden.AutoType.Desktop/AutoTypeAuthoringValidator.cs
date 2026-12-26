using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop;

/// <param name="Problems">One sentence for each placeholder that is not known.</param>
public sealed record AutoTypeSequenceValidationResult(bool IsValid, IReadOnlyList<string> Problems)
{
    public string Summary => IsValid ? "Sequence looks valid."
        : Problems.Count == 0 ? "Enter a keyboard sequence."
        : string.Join(' ', Problems);
}

public sealed record AutoTypeRuleTestResult(bool CanTest, bool IsMatch, string Message);

public static class AutoTypeAuthoringValidator
{
    public static string? ValidateRule(AutoTypeCustomField field)
    {
        var hasCombinedInclude = !string.IsNullOrWhiteSpace(field.Title)
            || !string.IsNullOrWhiteSpace(field.Process)
            || !string.IsNullOrWhiteSpace(field.Class);

        var hasLegacyTarget = !string.IsNullOrWhiteSpace(field.Target);

        if (!hasCombinedInclude && !hasLegacyTarget)
        {
            return "Add at least one Include field so the rule can match a window.";
        }

        return null;
    }

    public static string? ValidateRegexPattern(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return null;
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.IgnoreCase);
            return null;
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
    }

    public static AutoTypeSequenceValidationResult ValidateSequence(string? sequence)
    {
        if (string.IsNullOrWhiteSpace(sequence))
        {
            return new AutoTypeSequenceValidationResult(false, []);
        }

        var problems = SequenceParser.Parse(sequence)
            .Select(part => part.Problem)
            .OfType<string>()
            .Select(problem => $"Nothing would be typed, because {problem}.")
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new AutoTypeSequenceValidationResult(problems.Length == 0, problems);
    }

    public static AutoTypeRuleTestResult TestDetectedWindow(AutoTypeCustomField field, string? windowTitle, string? processName, string? windowClassName)
    {
        var ruleError = ValidateRule(field);
        if (ruleError is not null)
        {
            return new AutoTypeRuleTestResult(false, false, ruleError);
        }

        if (string.IsNullOrWhiteSpace(windowTitle)
            && string.IsNullOrWhiteSpace(processName)
            && string.IsNullOrWhiteSpace(windowClassName))
        {
            return new AutoTypeRuleTestResult(false, false, "Drag the finder over a window to capture a target before testing.");
        }

        if (!AutoTypeRuleMatcher.TryCreateMatcher(field, out var matcher, out var error))
        {
            return new AutoTypeRuleTestResult(false, false, error ?? "Unable to validate this rule.");
        }

        var title = windowTitle ?? string.Empty;
        var process = processName ?? string.Empty;
        var windowClass = windowClassName ?? string.Empty;
        var isMatch = AutoTypeRuleMatcher.IsMatch(field, matcher!, title, process, windowClass);

        return new AutoTypeRuleTestResult(true, isMatch, isMatch
            ? "Detected window matches this rule."
            : BuildFailureMessage(field, matcher!, title, process, windowClass));
    }

    private static string BuildFailureMessage(AutoTypeCustomField field, CompiledTargetMatcher matcher, string title, string process, string windowClass)
    {
        var details = new List<string>();

        if (!string.IsNullOrWhiteSpace(field.Title))
        {
            details.Add($"Title {(matcher.Title!.IsMatch(title) ? "matched" : "did not match")}");
        }

        if (!string.IsNullOrWhiteSpace(field.Process))
        {
            details.Add($"Process {(matcher.Process!.IsMatch(process) ? "matched" : "did not match")}");
        }

        if (!string.IsNullOrWhiteSpace(field.Class))
        {
            details.Add($"Class {(matcher.Class!.IsMatch(windowClass) ? "matched" : "did not match")}");
        }

        if (!string.IsNullOrWhiteSpace(field.ExcludeTitle) && matcher.ExcludeTitle!.IsMatch(title))
        {
            details.Add("Exclude Title blocked the match");
        }

        if (!string.IsNullOrWhiteSpace(field.ExcludeProcess) && matcher.ExcludeProcess!.IsMatch(process))
        {
            details.Add("Exclude Process blocked the match");
        }

        if (!string.IsNullOrWhiteSpace(field.ExcludeClass) && matcher.ExcludeClass!.IsMatch(windowClass))
        {
            details.Add("Exclude Class blocked the match");
        }

        if (!string.IsNullOrWhiteSpace(field.Target) && matcher.LegacyTarget is not null)
        {
            var legacyTarget = field.Type switch
            {
                TargetTypes.Process => process,
                TargetTypes.Class => windowClass,
                _ => title
            };

            details.Add($"Legacy target {(matcher.LegacyTarget.IsMatch(legacyTarget) ? "matched" : "did not match")}");
        }

        return details.Count == 0
            ? "Detected window did not match this rule."
            : $"Detected window did not match this rule. {string.Join("; ", details)}.";
    }
}