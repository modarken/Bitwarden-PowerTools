using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Interop;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The page Rules and the place to make a rule. Every entry is made up.</summary>
public sealed class RulesTests
{
    private const string Usual = "{USERNAME}{TAB}{PASSWORD}{ENTER}";
    private static readonly PickedWindow Ledger = new("Ledger Desk 8 - Sign in", "ledgerdesk", "LedgerMain");
    private static readonly PickedWindow Long = new("Regional planning committee document archive - External reviewers - Sign in to continue", "archivebrowser", "Chrome_WidgetWin_1");

    private readonly AppState _state;
    private readonly PlaceMemory _places;
    private readonly List<string> _copied = [];
    private bool _canCopy = true;
    private HotkeyVault? _vault;
    private int _helps;

    public RulesTests()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 9, 50, 0, TimeSpan.Zero));
        (_state, _places) = (new AppState(clock, AppStatusTests.Good), new PlaceMemory(clock));
        _vault = CreateVault();
    }

    /// <summary>Two rules look only at the title, one of them in the old form.</summary>
    private static HotkeyVault CreateVault() => ShellTests.CreateVault(
        ("books", new AutoTypeCustomField { Title = @"^Ledger\ Desk\ 8\ -\ Sign\ in$", Process = "^ledgerdesk$" }),
        ("till", new AutoTypeCustomField { Title = "^Till$", ExcludeProcess = "^chrome$", Sequence = "{PASSWORD}" }),
        ("auditor", new AutoTypeCustomField { Target = "^Audit$" }));

    private RuleMakerViewModel CreateMaker() => new(() => null, text =>
    {
        if (_canCopy)
        {
            _copied.Add(text);
        }

        return _canCopy;
    }, () => _helps++);

    private RulesViewModel CreateRules(RuleMakerViewModel? maker = null) => new(_state, _ => { }, () => _vault, _places, new AutoTypeSettings(), maker ?? CreateMaker());

    private ShellViewModel CreateShell(RulesViewModel rules)
    {
        var shell = ShellTests.CreateShell(_state, null, (PageKind.Rules, rules));
        shell.Go(PageKind.Rules);
        return shell;
    }

    [Theory]
    [InlineData("list")]
    [InlineData("none")]
    [InlineData("no-vault")]
    [InlineData("broken")]
    [InlineData("small")]
    [InlineData("maker-empty")]
    [InlineData("maker-ready")]
    [InlineData("maker-title-only")]
    [InlineData("maker-correct")]
    [InlineData("maker-wrong")]
    [InlineData("maker-other")]
    [InlineData("maker-long")]
    [InlineData("maker-exceptions")]
    [InlineData("maker-small")]
    public void RulesShowsEachState(string name)
    {
        var isSmall = name.EndsWith("small", StringComparison.Ordinal);
        Ui.Draw($"rules-{name}", () =>
        {
            _vault = name switch
            {
                "none" => _vault! with { Rules = [], Index = LoginIndex.Create([ShellTests.Login("a", "Alone", "nobody")], _ => text => text) },
                "no-vault" => null,
                "broken" => _vault! with { BrokenRules = [new BrokenRule("Print server", "PRINT\\admin", "The title pattern has an open bracket. Close it with ) or remove it. Correct it in your vault.")] },
                _ => _vault,
            };
            var rules = CreateRules();
            var maker = rules.Maker;
            if (name.StartsWith("maker", StringComparison.Ordinal))
            {
                rules.MakeCommand.Execute(null);
                if (name == "maker-correct")
                {
                    rules.Rows.First(row => row.CorrectCommand is not null).CorrectCommand!.Execute(null);
                }
                else if (name != "maker-empty")
                {
                    maker.Pick(name == "maker-long" ? Long : Ledger);
                }

                switch (name)
                {
                    case "maker-title-only":
                        maker.Program.Pattern = "";
                        break;
                    case "maker-wrong":
                        maker.Title.Pattern = @"^Ledger\ Desk\ (8|9";
                        break;
                    case "maker-other":
                        maker.Title.Pattern = "^Till$";
                        break;
                    case "maker-exceptions":
                        maker.ShowsExceptions = true;
                        maker.Excludes[0].Pattern = "Report";
                        maker.Sequence = "{USERNAME}{TAB}{PASSWORD}{TAB}{TOTP}{ENTER}";
                        break;
                }
            }

            return new ShellView(CreateShell(rules));
        }, isSmall ? 760 : 960, isSmall ? 448 : 612);
    }

    /// <summary>The same rule as in the picture "maker-exceptions", where the user puts it.</summary>
    [Fact]
    public void PictureOfTheFieldInTheVault()
    {
        var maker = CreateMaker();
        maker.Pick(Ledger);
        maker.Excludes[0].Pattern = "Report";
        maker.Sequence = "{USERNAME}{TAB}{PASSWORD}{TAB}{TOTP}{ENTER}";
        Ui.Draw("scene-field", () => Scene.CreateField(RuleMakerViewModel.FieldName, maker.Value));
    }

    [Fact]
    public void RulesTellsWhereEachOneComesFrom()
    {
        var rules = CreateRules();
        Assert.Equal(
        [
            ("Harbour Street Books, till", "“Till”", "Looks only at the title", true),
            ("Ledger Desk, auditor", "“Audit”", "Looks only at the title", true),
            ("Ledger Desk, main books", "ledgerdesk, “Ledger Desk 8 - Sign in”", "Your rule", false),
            ("Accounts portal", "Title contains “Accounts portal”", "From Bitwarden. The list comes first, because the title alone is not enough.", false),
        ], rules.Rows.Select(row => (row.Login.Name, row.Where, row.Text, row.CorrectCommand is not null)));
        Assert.Equal("2 rules look only at the window title.", rules.Warning);

        // A minute later, the same rows are still there.
        var rows = rules.Rows;
        _state.Refresh();
        Assert.Same(rows, rules.Rows);
    }

    [Theory]
    [InlineData("Ledger", null, null, true)]
    [InlineData("Ledger", "ledgerdesk", null, false)]
    [InlineData("Ledger", null, "Main", false)]
    [InlineData(null, "ledgerdesk", null, false)]
    public void OnlyRulesWithoutProgramAndClassGetTheWarning(string? title, string? program, string? windowClass, bool isWarned)
    {
        _vault = ShellTests.CreateVault(("books", new AutoTypeCustomField { Title = title, Process = program, Class = windowClass }));
        Assert.Equal(isWarned ? "1 rule looks only at the window title." : null, CreateRules().Warning);
    }

    [Fact]
    public void ACorrectedRuleKeepsWhatTheUserWroteAndFits()
    {
        var rules = CreateRules();
        var maker = rules.Maker;
        rules.Rows[0].CorrectCommand!.Execute(null);
        Assert.True(rules.IsMaking);
        Assert.Equal(("^Till$", "", "{PASSWORD}", "Harbour Street Books, till", true), (maker.Title.Pattern, maker.Program.Pattern, maker.Sequence, maker.Login, maker.ShowsExceptions));
        Assert.Equal(Tone.Amber, maker.Advice.Tone);

        maker.Pick(new PickedWindow("Till", "till.main", "Main"));
        Assert.Equal(Tone.Good, maker.Advice.Tone);
        Assert.True(maker.IsDone);
        var rule = JsonSerializer.Deserialize<AutoTypeCustomField>(maker.Value)!;
        Assert.Equal(("^Till$", @"^till\.main$", "^chrome$", "{PASSWORD}"), (rule.Title, rule.Process, rule.ExcludeProcess, rule.Sequence));
        Assert.False(RuleText.LooksOnlyAtTitle(rule));
        Assert.True(AutoTypeRuleMatcher.TryCreateMatcher(rule, out var matcher, out _));
        Assert.True(AutoTypeRuleMatcher.IsMatch(rule, matcher!, "Till", "till.main", "Main"));
        Assert.False(AutoTypeRuleMatcher.IsMatch(rule, matcher!, "Till", "firefox", "Main"));

        rules.BackCommand.Execute(null);
        Assert.True(rules.HasRows);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(TargetTypes.Title)]
    [InlineData(TargetTypes.Process)]
    [InlineData(TargetTypes.Class)]
    public void AnOldRuleIsWrittenInTheNewForm(TargetTypes? type)
    {
        var maker = CreateMaker();
        maker.Open(new AutoTypeCustomField { Target = "^x$", Type = type, ExcludeTitle = "y" }, "Login");
        var rule = JsonSerializer.Deserialize<AutoTypeCustomField>(maker.Value)!;
        Assert.Equal((null, null, "y", Usual), (rule.Target, rule.Type, rule.ExcludeTitle, rule.Sequence));
        Assert.Equal("^x$", type switch { TargetTypes.Process => rule.Process, TargetTypes.Class => rule.Class, _ => rule.Title });
        Assert.Single(new[] { rule.Title, rule.Process, rule.Class }.OfType<string>());
    }

    [Fact]
    public void ANewRuleTakesTitleAndProgramOfTheWindow()
    {
        var maker = CreateMaker();
        Assert.Equal((Tone.Quiet, "Pick a window first. Then the rule is written for you.", false), (maker.Advice.Tone, maker.Advice.Text, maker.CanCopy));
        Assert.False(maker.TakeCommand.CanExecute(maker.Class));

        // Dropped on nothing, for example on this window itself.
        maker.Pick(null);
        Assert.Null(maker.Shown);

        maker.Pick(Ledger);
        Assert.Equal((@"^Ledger\ Desk\ 8\ -\ Sign\ in$", "^ledgerdesk$", ""), (maker.Title.Pattern, maker.Program.Pattern, maker.Class.Pattern));
        Assert.Equal((Tone.Good, "The rule fits the window you picked.", true), (maker.Advice.Tone, maker.Advice.Text, maker.IsDone));
        maker.TakeCommand.Execute(maker.Class);
        Assert.Equal("^LedgerMain$", maker.Class.Pattern);
        Assert.Equal(Tone.Good, maker.Advice.Tone);

        maker.CopyNameCommand.Execute(null);
        maker.CopyValueCommand.Execute(null);
        Assert.Equal(["AutoType:Custom", maker.Value], _copied);
        Assert.Equal((false, true), (maker.WasNameCopied, maker.WasValueCopied));
        maker.Sequence += "{TAB}";
        Assert.False(maker.WasValueCopied);
        _canCopy = false; // another program has the clipboard
        maker.CopyValueCommand.Execute(null);
        Assert.False(maker.WasValueCopied);
        maker.OpenHelpCommand.Execute(null);
        Assert.Equal(1, _helps);

        // A window without a title leaves the title out.
        maker.Pick(Ledger with { Title = "" });
        Assert.Equal("", maker.Title.Pattern);
        Assert.Equal(Tone.Good, maker.Advice.Tone);
    }

    [Fact]
    public void LettersOfOtherLanguagesStayReadable()
    {
        var maker = CreateMaker();
        maker.Pick(Ledger with { Title = "Bücher & “Kasse” 😀" });
        Assert.Contains("Bücher", maker.Value);
        Assert.Contains("& “Kasse”", maker.Value.Replace("\\\\ ", " "));
        Assert.Equal(maker.Title.Pattern, JsonSerializer.Deserialize<AutoTypeCustomField>(maker.Value)!.Title);
    }

    [Theory]
    [InlineData("(", "The title pattern has an open bracket. Close it with )")]
    [InlineData("a)", "The title pattern has a ) without")]
    [InlineData("[a", "The title pattern has an open bracket. Close it with ]")]
    [InlineData("*", "The title pattern has a *, + or ?")]
    [InlineData("a\\", "The title pattern ends with a \\.")]
    [InlineData(@"\p{x}", "The title pattern cannot be read.")]
    public void AWrongPatternIsNamedAndCannotBeCopied(string pattern, string text)
    {
        var maker = CreateMaker();
        maker.Pick(Ledger);
        maker.Title.Pattern = pattern;
        Assert.Equal(Tone.Red, maker.Advice.Tone);
        Assert.Contains(text, maker.Advice.Text);
        Assert.Equal((false, ""), (maker.CanCopy, maker.Value));
        Assert.False(AutoTypeRuleMatcher.TryCreateMatcher(maker.CreateRule(), out _, out _));
    }

    [Fact]
    public void TheMakerSaysWhyARuleIsNotGood()
    {
        var maker = CreateMaker();
        maker.Pick(Ledger);
        maker.Title.Pattern = "^Till$";
        Assert.Equal((Tone.Amber, "The rule does not fit the window you picked. The title is different."), (maker.Advice.Tone, maker.Advice.Text));
        maker.Program.Pattern = "^till$";
        Assert.Contains("The title and program are different.", maker.Advice.Text);

        maker.Pick(Ledger);
        maker.Excludes[1].Pattern = "ledger";
        Assert.Contains("The exception for the program leaves it out.", maker.Advice.Text);
        maker.Excludes[1].Pattern = "";

        maker.Sequence = "{USERNAM}";
        Assert.Equal((Tone.Red, false), (maker.Advice.Tone, maker.CanCopy));
        Assert.Contains("{USERNAM}", maker.Advice.Text);
        maker.Sequence = " ";
        Assert.Contains("Say what it has to type.", maker.Advice.Text);
        maker.Sequence = Usual;

        maker.Program.Pattern = "";
        Assert.Equal((Tone.Amber, true, true, false), (maker.Advice.Tone, maker.Advice.OffersProgram, maker.CanCopy, maker.IsDone));
        Assert.Contains("call itself “Ledger Desk 8 - Sign in”", maker.Advice.Text);
        maker.AddProgramCommand.Execute(null);
        Assert.Equal(("^ledgerdesk$", Tone.Good), (maker.Program.Pattern, maker.Advice.Tone));

        maker.Title.Pattern = maker.Program.Pattern = "";
        Assert.Contains("It needs a title, a program or a class.", maker.Advice.Text);
    }

    [Fact]
    public void APatternThatTakesForeverDoesNotFit()
    {
        var maker = CreateMaker();
        maker.Pick(Ledger with { Title = new string('a', 40) + "!" });
        maker.Title.Pattern = "^(a+)+$";
        Assert.Contains("does not fit", maker.Advice.Text);
    }

    [Fact]
    public void AWordGoesWhereTheCaretIs()
    {
        Ui.Run(() =>
        {
            var maker = CreateMaker();
            maker.Sequence = "{USERNAME}{ENTER}";
            using var shown = new ShellTests.Shown(new RuleMakerView { DataContext = maker }, 700, 600);
            var box = Ui.Find<TextBox>(shown.View).Single(box => box.Name == "Sequence");
            box.Select("{USERNAME}".Length, 0);
            shown.Click("Tab");
            shown.Click("Password");
            Assert.Equal(Usual, maker.Sequence);
        });
    }

    /// <summary>The hotkey sees the whole window. A field or a button in it has a title and a class of its own.</summary>
    [Fact]
    public void TheFinderReadsTheWindowAndNotTheFieldInIt()
    {
        Ui.Run(() =>
        {
            const int Child = 0x40000000;
            using var window = new HwndSource(new HwndSourceParameters("Whole window") { WindowStyle = 0 });
            using var field = new HwndSource(new HwndSourceParameters("Field") { WindowStyle = Child, ParentWindow = window.Handle });
            var found = WindowFinder.FindTop(field.Handle);
            Assert.Equal((window.Handle, (uint)Environment.ProcessId), (found.Handle, found.ProcessId));
            var picked = WindowFinder.Read(found)!;
            Assert.Equal("Whole window", picked.Title);
            Assert.Equal(WindowsAPI.GetWindowClassName(window.Handle), picked.Class);
            Assert.Null(WindowFinder.Read(WindowFinder.FindTop(IntPtr.Zero)));
        });
    }
}
