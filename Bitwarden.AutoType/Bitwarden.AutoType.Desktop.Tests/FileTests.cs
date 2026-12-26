using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Bitwarden.AutoType.Desktop.Views;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>Files that lie beside the code and have to fit it.</summary>
public sealed partial class FileTests
{
    /// <summary>From the title bar at 100 % to large icons in the Explorer.</summary>
    private static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];

    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(GetThisFile())!, "..", ".."));

    /// <summary>With AUTOTYPE_PICTURES the icon is written there, to be copied after the drawing was changed.</summary>
    [Fact]
    public void IconFileHasTheMarkInAllSizes()
    {
        Ui.Run(() =>
        {
            var drawn = Sizes.Select(size => TrayDrawing.Render(size, context => AppMark.Draw(context, size))).ToList();
            if (Environment.GetEnvironmentVariable("AUTOTYPE_PICTURES") is { Length: > 0 } folder)
            {
                using var stream = File.Create(Path.Combine(folder, "app.ico"));
                WriteIcon(stream, drawn);
            }

            using var file = File.OpenRead(Path.Combine(Root, "Bitwarden.AutoType", "Bitwarden.AutoType.Desktop", "Bitwarden.AutoType.ico"));
            var frames = new IconBitmapDecoder(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.OrderBy(frame => frame.PixelWidth).ToList();
            Assert.Equal(Sizes, frames.Select(frame => frame.PixelWidth));
            foreach (var (expected, actual) in drawn.Zip(frames))
            {
                Assert.True(GetPixels(expected).Zip(GetPixels(actual)).All(pair => Math.Abs(pair.First - pair.Second) <= 4), $"The icon with {actual.PixelWidth} pixels is not the mark.");
            }
        });
    }

    [Fact]
    public void EveryPictureOfTheReadmeIsThere()
    {
        var folder = Path.Combine(Root, ".github", "images");
        var used = Picture().Matches(File.ReadAllText(Path.Combine(Root, "README.md"))).Select(match => match.Groups[1].Value).Order().ToList();
        Assert.NotEmpty(used);
        Assert.Equal(used, Directory.EnumerateFiles(folder).Select(file => Path.GetFileName(file)).Where(name => Path.GetExtension(name) is ".png" or ".gif").Order());

        var described = File.ReadAllText(Path.Combine(folder, "README.md"));
        Assert.All(used, name => Assert.Contains($"`{name}`", described));
    }

    private static string GetThisFile([CallerFilePath] string file = "") => file;

    private static byte[] GetPixels(BitmapSource picture)
    {
        var plain = new FormatConvertedBitmap(picture, PixelFormats.Pbgra32, null, 0);
        var pixels = new byte[plain.PixelWidth * plain.PixelHeight * 4];
        plain.CopyPixels(pixels, plain.PixelWidth * 4, 0);
        return pixels;
    }

    /// <summary>The largest one as PNG and the others as bitmaps, as Windows has it.</summary>
    private static void WriteIcon(Stream stream, IReadOnlyList<BitmapSource> pictures)
    {
        var contents = pictures.Select(picture => picture.PixelWidth == 256 ? ToPng(picture) : ToBitmap(picture)).ToList();
        using var writer = new BinaryWriter(stream);
        writer.Write((short)0);
        writer.Write((short)1);
        writer.Write((short)pictures.Count);
        var place = 6 + (16 * pictures.Count);
        foreach (var (picture, content) in pictures.Zip(contents))
        {
            writer.Write((byte)picture.PixelWidth); // 0 stands for 256
            writer.Write((byte)picture.PixelWidth);
            writer.Write((short)0);
            writer.Write((short)1);
            writer.Write((short)32);
            writer.Write(content.Length);
            writer.Write(place);
            place += content.Length;
        }

        contents.ForEach(writer.Write);
    }

    private static byte[] ToPng(BitmapSource picture)
    {
        using var stream = new MemoryStream();
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } }.Save(stream);
        return stream.ToArray();
    }

    private static byte[] ToBitmap(BitmapSource picture)
    {
        var size = picture.PixelWidth;
        var pixels = new byte[size * size * 4];
        new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, size * 4, 0);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(40);
        writer.Write(size);
        writer.Write(size * 2); // the picture, and a mask that nothing uses
        writer.Write((short)1);
        writer.Write((short)32);
        writer.Write(new byte[24]);
        for (var row = size - 1; row >= 0; row--)
        {
            writer.Write(pixels, row * size * 4, size * 4);
        }

        writer.Write(new byte[(size + 31) / 32 * 4 * size]);
        return stream.ToArray();
    }

    [GeneratedRegex(@"\]\(\.github/images/([^)]+)\)")]
    private static partial Regex Picture();
}
