using System;
using System.IO;
using BetterPosters.Providers;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace BetterPosters.Tests;

public class ArtTests
{
    private static byte[] Sample(int w, int h)
    {
        // a gradient so crops and fades show up in the preview
        using var img = new Image<Rgba32>(w, h);
        img.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    row[x] = new Rgba32((byte)(60 + (x * 160 / w)), (byte)(90 + (y * 120 / h)), 170);
                }
            }
        });
        using var ms = new MemoryStream();
        img.SaveAsJpeg(ms);
        return ms.ToArray();
    }

    private static string OutDir()
    {
        var dir = Environment.GetEnvironmentVariable("BP_PREVIEW_OUT") ?? Path.Combine(Path.GetTempPath(), "bp-preview");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Theory]
    [InlineData(1, 3, "en", "S1  ·  E3")]
    [InlineData(2, 10, "fr", "S2  ·  É10")]
    [InlineData(1, 3, "es", "T1  ·  E3")]
    [InlineData(1, 3, "pt-BR", "T1  ·  E3")]
    [InlineData(4, 1, "de", "S4  ·  F1")]
    [InlineData(0, 2, "en", "E2")]
    [InlineData(1, 1, null, "S1  ·  E1")]
    public void EpisodeLabel_Localized(int season, int episode, string? language, string expected)
        => Assert.Equal(expected, ArtRenderer.EpisodeLabel(season, episode, language));

    [Fact]
    public void EpisodeCard_Is1080p()
    {
        var bytes = ArtRenderer.EpisodeCard(Sample(1280, 720), "S1  ·  E3", "A Very Long Episode Title That Will Not Fit On One Line At All Even When Smaller");
        using var img = Image.Load(bytes);
        Assert.Equal(1920, img.Width);
        Assert.Equal(1080, img.Height);
        File.WriteAllBytes(Path.Combine(OutDir(), "episode-card.jpg"), bytes);
    }

    [Fact]
    public void EpisodeCard_CropsOddShapes()
    {
        // a 4:3 still (old shows) fills the 16:9 thumbnail
        var bytes = ArtRenderer.EpisodeCard(Sample(1440, 1080), null, null);
        using var img = Image.Load(bytes);
        Assert.Equal(1920, img.Width);
        Assert.Equal(1080, img.Height);
    }

    [Fact]
    public void Backdrop_CappedAt4K()
    {
        var bytes = ArtRenderer.Backdrop(Sample(5120, 2880), fade: true);
        using var img = Image.Load(bytes);
        Assert.Equal(3840, img.Width);
        Assert.Equal(2160, img.Height);
        File.WriteAllBytes(Path.Combine(OutDir(), "backdrop-fade.jpg"), bytes);
    }

    [Fact]
    public void Backdrop_KeepsSmallerSize()
    {
        var bytes = ArtRenderer.Backdrop(Sample(1920, 1080), fade: false);
        using var img = Image.Load(bytes);
        Assert.Equal(1920, img.Width);
    }
}
