using System.Windows.Media;
using Bitwarden.AutoType.Desktop.Helpers;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

public class ThemeTests
{
    /// <summary>Every pair of text and ground that a view uses.</summary>
    private static readonly (string Text, string Ground)[] Pairs =
    [
        .. from text in new[] { "Text", "TextSoft" } from ground in new[] { "Background", "Surface", "SurfaceLow", "Hover", "AccentSoft", "AmberSoft", "RedSoft" } select (text, ground),
        ("OnAccent", "Accent"), ("Accent", "AccentSoft"), ("Accent", "Surface"), ("Accent", "Background"),
        ("Amber", "AmberSoft"), ("Amber", "Surface"), ("Background", "Amber"),
        ("Red", "RedSoft"), ("Red", "Surface"), ("Red", "Background"), ("Background", "Red"),
    ];

    [Theory]
    [InlineData(Look.Light)]
    [InlineData(Look.Dark)]
    public void TextCanBeRead(Look look)
    {
        Ui.Run(() =>
        {
            var colours = ThemeService.Load(look);
            foreach (var (text, ground) in Pairs)
            {
                var contrast = GetContrast((SolidColorBrush)colours[$"Brush.{text}"], (SolidColorBrush)colours[$"Brush.{ground}"]);
                Assert.True(contrast >= 4.5, $"{text} on {ground}: {contrast:F2}");
            }

            // Lines around something that can be clicked need less.
            Assert.True(GetContrast((SolidColorBrush)colours["Brush.Control"], (SolidColorBrush)colours["Brush.Surface"]) >= 3);
        });
    }

    [Fact]
    public void EveryLookHasTheSameNames()
    {
        Ui.Run(() =>
        {
            var names = ThemeService.Load(Look.Light).Keys.Cast<string>().Order().ToArray();
            Assert.Equal(names, ThemeService.Load(Look.Dark).Keys.Cast<string>().Order());
            Assert.Equal(names, ThemeService.Load(Look.HighContrast).Keys.Cast<string>().Order());
        });
    }

    private static double GetContrast(SolidColorBrush a, SolidColorBrush b)
    {
        var (x, y) = (GetLuminance(a.Color), GetLuminance(b.Color));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double GetLuminance(Color colour)
    {
        static double Part(byte value) => value / 255d is var part && part <= 0.03928 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
        return (0.2126 * Part(colour.R)) + (0.7152 * Part(colour.G)) + (0.0722 * Part(colour.B));
    }
}
