using System;
using System.Collections.Generic;
using System.IO;
using BetterPosters.Providers;
using Jellyfin.Data.Enums;
using MediaBrowser.Model.Entities;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Xunit;

namespace BetterPosters.Tests;

public class QualityTests
{
    private static MediaStream Video(int w, int h, VideoRangeType range = VideoRangeType.SDR) => new()
    {
        Type = MediaStreamType.Video,
        Width = w,
        Height = h,
        Title = "range:" + range
    };

    // the range type is computed by Jellyfin from colour fields; the tests carry it in the title instead
    private static VideoRangeType RangeOf(MediaStream v)
        => v.Title is { } t && t.StartsWith("range:", StringComparison.Ordinal) ? Enum.Parse<VideoRangeType>(t[6..]) : VideoRangeType.SDR;

    private static QualityInfo? Q(params MediaStream[] streams) => QualityInfo.FromStreams(streams, RangeOf);

    private static MediaStream Audio(string codec, string? profile = null) => new()
    {
        Type = MediaStreamType.Audio,
        Codec = codec,
        Profile = profile
    };

    [Theory]
    [InlineData(3840, 2160, "4K")]
    [InlineData(3840, 1600, "4K")]
    [InlineData(2560, 1440, "1440p")]
    [InlineData(1920, 1080, "1080p")]
    [InlineData(1920, 800, "1080p")]
    [InlineData(1280, 720, "720p")]
    [InlineData(720, 480, "SD")]
    public void Resolution_FromFrameSize(int w, int h, string expected)
    {
        Assert.Equal(expected, Q(Video(w, h))!.Resolution);
    }

    [Fact]
    public void DolbyVision_HidesHdrWord_AndShowsVision()
    {
        var q = Q(Video(3840, 2160, VideoRangeType.DOVIWithHDR10), Audio("truehd", "TrueHD + Dolby Atmos"))!;
        Assert.True(q.DolbyVision);
        Assert.Null(q.Hdr);
        Assert.Equal("ATMOS", q.DolbyAudio);
    }

    [Theory]
    [InlineData(VideoRangeType.HDR10, "HDR")]
    [InlineData(VideoRangeType.HDR10Plus, "HDR10+")]
    [InlineData(VideoRangeType.HLG, "HLG")]
    [InlineData(VideoRangeType.SDR, null)]
    public void Hdr_Kinds(VideoRangeType range, string? expected)
    {
        Assert.Equal(expected, Q(Video(3840, 2160, range))!.Hdr);
    }

    [Fact]
    public void DolbyDigital_FromEac3()
    {
        Assert.Equal("DIGITAL+", Q(Video(1920, 1080), Audio("eac3"))!.DolbyAudio);
        Assert.Equal("DIGITAL", Q(Video(1920, 1080), Audio("ac3"))!.DolbyAudio);
        Assert.Equal("TRUEHD", Q(Video(1920, 1080), Audio("truehd"))!.DolbyAudio);
        Assert.Null(Q(Video(1920, 1080), Audio("aac"))!.DolbyAudio);
    }

    [Fact]
    public void NoVideo_IsNull()
    {
        Assert.Null(Q(Audio("aac")));
    }

    [Fact]
    public void Best_PrefersHigherResolution()
    {
        var a = new QualityInfo("1080p", "HDR", false, "ATMOS");
        var b = new QualityInfo("4K", null, false, null);
        Assert.Same(b, QualityInfo.Best(a, b));
    }

    [Fact]
    public void TagBottom_FindsTheTag()
    {
        using var plain = new Image<Rgba32>(500, 750, new Rgba32(30, 50, 80));
        using var tagged = plain.Clone();
        tagged.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < 70; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 60; x < 440; x++)
                {
                    row[x] = new Rgba32(220, 170, 100);
                }
            }
        });
        Assert.Equal(70, QualityBadgeRenderer.TagBottom(tagged, plain));
        Assert.Equal(0, QualityBadgeRenderer.TagBottom(plain, plain));
    }

    // Draws the badges on a sample poster (and any real posters in $BP_PREVIEW_IN), saved to $BP_PREVIEW_OUT for a look
    [Fact]
    public void Renders_OnPosters()
    {
        var outDir = Environment.GetEnvironmentVariable("BP_PREVIEW_OUT") ?? Path.Combine(Path.GetTempPath(), "bp-preview");
        Directory.CreateDirectory(outDir);
        var samples = new List<(string Name, QualityInfo Q)>
        {
            ("4k-dv-atmos", new QualityInfo("4K", null, true, "ATMOS")),
            ("4k-hdr10p", new QualityInfo("4K", "HDR10+", false, null)),
            ("4k-hdr-dd", new QualityInfo("4K", "HDR", false, "DIGITAL")),
            ("1080p", new QualityInfo("1080p", null, false, null)),
            ("720p-hlg", new QualityInfo("720p", "HLG", false, null))
        };

        var posters = new List<(string Name, byte[] Bytes)>();
        var inDir = Environment.GetEnvironmentVariable("BP_PREVIEW_IN");
        if (inDir is not null && Directory.Exists(inDir))
        {
            foreach (var f in Directory.GetFiles(inDir, "*.jpg"))
            {
                posters.Add((Path.GetFileNameWithoutExtension(f), File.ReadAllBytes(f)));
            }
        }

        if (posters.Count == 0)
        {
            using var blank = new Image<Rgba32>(500, 750, new Rgba32(40, 60, 90));
            using var ms = new MemoryStream();
            blank.SaveAsJpeg(ms);
            posters.Add(("blank", ms.ToArray()));
        }

        foreach (var (pname, bytes) in posters)
        {
            // "<id>.jpg" has btttr.cc's trend tag, "<id>-plain.jpg" doesn't: the badges must go under the tag
            byte[]? plain = null;
            if (inDir is not null && File.Exists(Path.Combine(inDir, pname + "-plain.jpg")))
            {
                plain = File.ReadAllBytes(Path.Combine(inDir, pname + "-plain.jpg"));
            }

            foreach (var (qname, q) in samples)
            {
                var result = QualityBadgeRenderer.ApplyBadge(bytes, q, plain);
                Assert.NotEmpty(result);
                File.WriteAllBytes(Path.Combine(outDir, pname + "-" + qname + ".jpg"), result);
            }
        }
    }

    // Studio layout with a made-up logo on the real sample artwork ($BP_PREVIEW_IN), saved for a look
    [Fact]
    public void Studio_Composes()
    {
        var outDir = Environment.GetEnvironmentVariable("BP_PREVIEW_OUT") ?? Path.Combine(Path.GetTempPath(), "bp-preview");
        Directory.CreateDirectory(outDir);
        byte[] art;
        var inDir = Environment.GetEnvironmentVariable("BP_PREVIEW_IN");
        var sample = inDir is null ? null : Path.Combine(inDir, "tt0816692-bare.jpg");
        if (sample is not null && File.Exists(sample))
        {
            art = File.ReadAllBytes(sample);
        }
        else
        {
            using var blank = new Image<Rgba32>(500, 750, new Rgba32(40, 60, 90));
            using var ms = new MemoryStream();
            blank.SaveAsJpeg(ms);
            art = ms.ToArray();
        }

        // a fake logo: a white bar with transparent edges (trimmed and centred by the builder)
        byte[] logo;
        using (var l = new Image<Rgba32>(900, 300))
        {
            l.ProcessPixelRows(rows =>
            {
                for (var y = 80; y < 220; y++)
                {
                    var row = rows.GetRowSpan(y);
                    for (var x = 100; x < 800; x++)
                    {
                        row[x] = new Rgba32(255, 255, 255, 255);
                    }
                }
            });
            using var ms = new MemoryStream();
            l.SaveAsPng(ms);
            logo = ms.ToArray();
        }

        var config = new BetterPosters.Configuration.PluginConfiguration { EnableAgeRating = true };
        var info = new StudioInfo("Interstellar", 8.6f, 2014, "Adventure", "M", "Paramount");
        var q = new QualityInfo("4K", null, true, "ATMOS");
        var withLogo = StudioPosterBuilder.Compose(art, logo, info, q, config);
        var withText = StudioPosterBuilder.Compose(art, null, info, new QualityInfo("1080p", null, false, null), config);
        File.WriteAllBytes(Path.Combine(outDir, "studio-logo.jpg"), withLogo);
        File.WriteAllBytes(Path.Combine(outDir, "studio-text.jpg"), withText);
        // every badge style, with the 3D chip
        foreach (var style in Enum.GetValues<BetterPosters.Configuration.BadgeStyle>())
        {
            var styled = new BetterPosters.Configuration.PluginConfiguration { EnableAgeRating = true, BadgeStyle = style };
            File.WriteAllBytes(
                Path.Combine(outDir, "style-" + style.ToString().ToLowerInvariant() + "-3d.jpg"),
                StudioPosterBuilder.Compose(art, logo, info, q with { ThreeD = true }, styled));
            var allOn = new BetterPosters.Configuration.PluginConfiguration { EnableAgeRating = true, BadgeStyle = style, ChannelBadges = BetterPosters.Configuration.ChannelsMode.Always, EnableEdition = true };
            File.WriteAllBytes(
                Path.Combine(outDir, "style-" + style.ToString().ToLowerInvariant() + "-dts.jpg"),
                StudioPosterBuilder.Compose(art, logo, info, new QualityInfo("4K", null, true, null) { Dts = "DTS:X", Channels = "7.1", Edition = "EXTENDED EDITION" }, allOn));
            File.WriteAllBytes(
                Path.Combine(outDir, "style-" + style.ToString().ToLowerInvariant() + "-dtsma.jpg"),
                StudioPosterBuilder.Compose(art, logo, info, new QualityInfo("1080p", null, false, null) { Dts = "DTS-HD MA", Channels = "5.1" }, allOn));
            File.WriteAllBytes(
                Path.Combine(outDir, "style-" + style.ToString().ToLowerInvariant() + "-imax.jpg"),
                StudioPosterBuilder.Compose(art, logo, info, new QualityInfo("4K", "HDR", false, "ATMOS") { Imax = true }, styled));
            File.WriteAllBytes(
                Path.Combine(outDir, "style-" + style.ToString().ToLowerInvariant() + ".jpg"),
                StudioPosterBuilder.Compose(art, logo, info, new QualityInfo("4K", "HDR", false, "DIGITAL"), styled));
        }

        // the language row, in every style
        var withLangs = q with { Audio = ["EN", "FR", "JA", "DE"], Subtitles = ["EN", "ES"] };
        foreach (var style in Enum.GetValues<BetterPosters.Configuration.BadgeStyle>())
        {
            var styled = new BetterPosters.Configuration.PluginConfiguration { EnableAgeRating = true, BadgeStyle = style, EnableLanguageBadges = true };
            File.WriteAllBytes(
                Path.Combine(outDir, "lang-" + style.ToString().ToLowerInvariant() + ".jpg"),
                StudioPosterBuilder.Compose(art, logo, info, withLangs, styled));
        }

        var picked = new BetterPosters.Configuration.PluginConfiguration { EnableLanguageBadges = true, BadgeLanguages = "en, fr" };
        File.WriteAllBytes(Path.Combine(outDir, "lang-picked.jpg"), StudioPosterBuilder.Compose(art, logo, info, withLangs, picked));

        using var check = Image.Load<Rgba32>(withLogo);
        Assert.Equal(StudioPosterBuilder.Width, check.Width);
        Assert.Equal(StudioPosterBuilder.Height, check.Height);

        // Large posters: 2000 x 3000, and the size goes back to normal afterwards
        var large = StudioPosterBuilder.Compose(art, logo, info, q, new BetterPosters.Configuration.PluginConfiguration { LargePosters = true, EnableAgeRating = true });
        using (var big = Image.Load<Rgba32>(large))
        {
            Assert.Equal(2000, big.Width);
            Assert.Equal(3000, big.Height);
            big.SaveAsJpeg(Path.Combine(outDir, "studio-large.jpg"));
        }

        Assert.Equal(1000, StudioPosterBuilder.Width);
    }

    [Theory]
    [InlineData("/movies/Dune (2021) {edition-IMAX}/Dune.mkv", true)]
    [InlineData("/movies/Oppenheimer.2023.IMAX.2160p.mkv", true)]
    [InlineData("/movies/Avatar (2009)/Avatar - imax.mkv", true)]
    [InlineData("/movies/Maximum Overdrive (1986)/x.mkv", false)]
    [InlineData("/movies/Climax (2018)/Climax.mkv", false)]
    [InlineData(null, false)]
    public void Imax_FromName(string? path, bool expected)
    {
        Assert.Equal(expected, PosterService.IsImax(path));
    }

    [Fact]
    public void Dts_Kinds_AndBestTrack()
    {
        MediaStream A(string codec, string? profile, int ch) => new() { Type = MediaStreamType.Audio, Codec = codec, Profile = profile, Channels = ch };
        QualityInfo Of(params MediaStream[] a) => QualityInfo.FromStreams([new MediaStream { Type = MediaStreamType.Video, Width = 1920, Height = 1080 }, .. a], _ => VideoRangeType.SDR)!;

        var x = Of(A("dts", "DTS-HD MA + DTS:X", 8));
        Assert.Equal("DTS:X", x.Dts);
        Assert.Null(x.DolbyAudio);
        Assert.Equal("7.1", x.Channels);
        Assert.Equal("DTS-HD MA", Of(A("dts", "DTS-HD MA", 6)).Dts);
        Assert.Equal("DTS", Of(A("dts", "DTS", 6)).Dts);

        // Atmos beats DTS:X; DTS-HD MA beats Dolby Digital Plus
        var both = Of(A("truehd", "Dolby TrueHD + Dolby Atmos", 8), A("dts", "DTS-HD MA + DTS:X", 8));
        Assert.Equal("ATMOS", both.DolbyAudio);
        Assert.Null(both.Dts);
        var ma = Of(A("eac3", null, 6), A("dts", "DTS-HD MA", 8));
        Assert.Equal("DTS-HD MA", ma.Dts);
        Assert.Null(ma.DolbyAudio);
        Assert.Equal("7.1", ma.Channels);

        // any codec gives its channels (FLAC 5.1 has no format badge, but 5.1 shows)
        var flac = Of(A("flac", null, 6));
        Assert.Null(flac.Dts);
        Assert.Null(flac.DolbyAudio);
        Assert.Equal("5.1", flac.Channels);

        // channels: off by default; "only other" skips Dolby / DTS tracks; the old 1.1.57 switch reads as Always
        Assert.Null(x.For(new BetterPosters.Configuration.PluginConfiguration()).Channels);
        var other = new BetterPosters.Configuration.PluginConfiguration { ChannelBadges = BetterPosters.Configuration.ChannelsMode.OnlyOther };
        Assert.Null(x.For(other).Channels);
        Assert.Equal("5.1", flac.For(other).Channels);
        Assert.Equal("7.1", x.For(new BetterPosters.Configuration.PluginConfiguration { EnableChannels = true }).Channels);
        Assert.Equal("DTS:X", x.For(new BetterPosters.Configuration.PluginConfiguration()).Dts);
    }

    [Theory]
    [InlineData("/m/Blade Runner (1982) {edition-Final Cut}/a.mkv", "FINAL CUT")]
    [InlineData("/m/LOTR (2001) {edition-Extended}/a.mkv", "EXTENDED EDITION")]
    [InlineData("/m/Dune (2021) {edition-IMAX}/a.mkv", null)]
    [InlineData("/m/Avatar (2009) {edition-Collector}/a.mkv", "COLLECTOR EDITION")]
    [InlineData("/m/Aliens.1986.Directors.Cut.1080p.mkv", "DIRECTOR'S CUT")]
    [InlineData("/m/Kingdom of Heaven (2005)/Kingdom of Heaven - Director's Cut.mkv", "DIRECTOR'S CUT")]
    [InlineData("/m/Superbad (2007)/Superbad.Unrated.mkv", "UNRATED")]
    [InlineData("/m/Inception (2010)/Inception.mkv", null)]
    public void Edition_FromName(string path, string? expected)
    {
        Assert.Equal(expected, PosterService.EditionOf(path));
    }

    [Theory]
    [InlineData("/m/Uncut Gems (2019)/Uncut Gems (2019).mkv", "Uncut Gems", null)]
    [InlineData("/m/Uncut Gems (2019)/Uncut.Gems.2019.1080p.mkv", "Uncut Gems", null)]
    [InlineData("/m/The Final Cut (2004)/The Final Cut.mkv", "The Final Cut", null)]
    [InlineData("/m/Superbad (2007)/Superbad.2007.Unrated.mkv", "Superbad", "UNRATED")]
    public void Edition_IgnoresTheTitle(string path, string title, string? expected)
    {
        Assert.Equal(expected, PosterService.EditionOf(path, title));
    }

    [Fact]
    public void CustomBadgeImages_ReplaceTheBuiltInOnes()
    {
        var outDir = Environment.GetEnvironmentVariable("BP_PREVIEW_OUT") ?? Path.Combine(Path.GetTempPath(), "bp-preview");
        Directory.CreateDirectory(outDir);
        var folder = Path.Combine(Path.GetTempPath(), "lumiere-badges-" + Guid.NewGuid().ToString("N"));
        BetterPosters.BadgeImages.Folder = folder;
        try
        {
            // a made-up badge: an orange rounded box with transparent margins (trimmed when saved)
            byte[] Png(Rgba32 colour)
            {
                using var img = new Image<Rgba32>(400, 200);
                img.Mutate(c => c
                    .Fill(colour, new SixLabors.ImageSharp.Drawing.RectangularPolygon(40, 40, 320, 120))
                    .Clear(Color.Transparent, new SixLabors.ImageSharp.Drawing.EllipsePolygon(200, 100, 40)));
                using var ms = new MemoryStream();
                img.SaveAsPng(ms);
                return ms.ToArray();
            }

            Assert.Null(BetterPosters.BadgeImages.Save("imax", Png(new Rgba32(240, 120, 40))));
            Assert.Null(BetterPosters.BadgeImages.Save("dtsx", Png(new Rgba32(40, 160, 240))));
            Assert.NotNull(BetterPosters.BadgeImages.Save("nope", Png(new Rgba32(0, 0, 0))));
            Assert.NotNull(BetterPosters.BadgeImages.Save("imax", [1, 2, 3]));
            using (var saved = Image.Load<Rgba32>(BetterPosters.BadgeImages.PathOf("imax")))
            {
                Assert.Equal(320, saved.Width);   // margins trimmed
            }

            var q = new QualityInfo("4K", "HDR", true, null) { Dts = "DTS:X", Imax = true };
            Assert.Contains("imax", QualityBadgeRenderer.BadgeKeys(q));
            Assert.Contains("dtsx", QualityBadgeRenderer.BadgeKeys(q));
            using var poster = new Image<Rgba32>(1000, 1500, new Rgba32(40, 60, 90));
            QualityBadgeRenderer.Draw(poster, q);
            poster.SaveAsJpeg(Path.Combine(outDir, "custom-badges.jpg"));

            // matched to the style: white in Flat, chrome in Metallic
            using (var white = new Image<Rgba32>(1000, 1500, new Rgba32(40, 60, 90)))
            {
                QualityBadgeRenderer.Draw(white, q, tintImages: true);
                white.SaveAsJpeg(Path.Combine(outDir, "custom-badges-tint.jpg"));
            }

            using (var chrome = new Image<Rgba32>(1000, 1500, new Rgba32(40, 60, 90)))
            {
                QualityBadgeRenderer.Draw(chrome, q, style: BetterPosters.Configuration.BadgeStyle.Metallic, tintImages: true);
                chrome.SaveAsJpeg(Path.Combine(outDir, "custom-badges-tint-metallic.jpg"));
            }

            // a logo on a solid white background (no transparency): its dark shape becomes the white mark
            using (var solid = new Image<Rgba32>(300, 120, new Rgba32(255, 255, 255)))
            {
                solid.Mutate(c => c.Fill(new Rgba32(20, 20, 20), new SixLabors.ImageSharp.Drawing.EllipsePolygon(150, 60, 50)));
                using var ms = new MemoryStream();
                solid.SaveAsPng(ms);
                Assert.Null(BetterPosters.BadgeImages.Save("imax", ms.ToArray()));
            }

            using (var solidPoster = new Image<Rgba32>(1000, 1500, new Rgba32(40, 60, 90)))
            {
                QualityBadgeRenderer.Draw(solidPoster, q, tintImages: true);
                solidPoster.SaveAsJpeg(Path.Combine(outDir, "custom-badges-tint-solid.jpg"));
            }

            BetterPosters.BadgeImages.Delete("imax");
            Assert.Null(BetterPosters.BadgeImages.Get("imax"));
        }
        finally
        {
            BetterPosters.BadgeImages.Folder = Path.Combine(Path.GetTempPath(), "lumiere-badges-unused");
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }

    [Fact]
    public void LeaveAlone_LockedOrTagged()
    {
        Assert.False(BetterPosters.PosterService.LeaveAlone(new MediaBrowser.Controller.Entities.Movies.Movie { Name = "A" }));
        Assert.True(BetterPosters.PosterService.LeaveAlone(new MediaBrowser.Controller.Entities.Movies.Movie { Name = "B", IsLocked = true }));
        Assert.True(BetterPosters.PosterService.LeaveAlone(new MediaBrowser.Controller.Entities.Movies.Movie { Name = "C", Tags = ["Lumiere-Skip"] }));
        Assert.False(BetterPosters.PosterService.LeaveAlone(new MediaBrowser.Controller.Entities.Movies.Movie { Name = "D", Tags = ["favourite"] }));
    }

    [Fact]
    public void Originals_KeptOnceAndForgotten()
    {
        var folder = Path.Combine(Path.GetTempPath(), "lumiere-originals-" + Guid.NewGuid().ToString("N"));
        var src = Path.Combine(Path.GetTempPath(), "folder-" + Guid.NewGuid().ToString("N") + ".jpg");
        BetterPosters.Originals.Folder = folder;
        try
        {
            File.WriteAllBytes(src, [1, 2, 3]);
            var id = Guid.NewGuid();
            Assert.True(BetterPosters.Originals.Keep(id, src));
            File.WriteAllBytes(src, [9, 9, 9]);   // the poster changes later: the first copy is the one kept
            Assert.True(BetterPosters.Originals.Keep(id, src));
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(BetterPosters.Originals.Get(id)!));
            Assert.Equal(1, BetterPosters.Originals.Count);
            BetterPosters.Originals.Folder = folder;   // read back from disk
            Assert.Single(BetterPosters.Originals.All());
            BetterPosters.Originals.Forget(id);
            Assert.Null(BetterPosters.Originals.Get(id));
            Assert.False(BetterPosters.Originals.Keep(Guid.NewGuid(), "/nope/missing.jpg"));

            // delete all: copies and index gone, nothing put back
            Assert.True(BetterPosters.Originals.Keep(Guid.NewGuid(), src));
            Assert.True(BetterPosters.Originals.Keep(Guid.NewGuid().ToString("N") + ":backdrop:0", src));
            Assert.Equal(6, BetterPosters.Originals.Bytes);
            var (files, bytes) = BetterPosters.Originals.DeleteAll();
            Assert.Equal(2, files);
            Assert.True(bytes >= 6);
            Assert.Equal(0, BetterPosters.Originals.Count);
            Assert.Equal(0, BetterPosters.Originals.Bytes);
            Assert.True(File.Exists(src));
        }
        finally
        {
            BetterPosters.Originals.Folder = Path.Combine(Path.GetTempPath(), "lumiere-originals-unused");
            File.Delete(src);
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }

    [Fact]
    public void Shade_DarkensBrightPostersOnly()
    {
        var outDir = Environment.GetEnvironmentVariable("BP_PREVIEW_OUT") ?? Path.Combine(Path.GetTempPath(), "bp-preview");
        Directory.CreateDirectory(outDir);
        var q = new QualityInfo("1080p", null, false, "ATMOS");
        float Brightness(Image<Rgba32> img)
        {
            double sum = 0;
            for (var x = 0; x < img.Width; x += 4)
            {
                var p = img[x, 4];   // above the badges: only the shade reaches here
                sum += p.R;
            }

            return (float)(sum / (img.Width / 4));
        }

        using var plain = new Image<Rgba32>(1000, 1500, new Rgba32(235, 228, 215));
        QualityBadgeRenderer.Draw(plain, q);
        using var shaded = new Image<Rgba32>(1000, 1500, new Rgba32(235, 228, 215));
        QualityBadgeRenderer.Draw(shaded, q, shade: true);
        plain.SaveAsJpeg(Path.Combine(outDir, "shade-off.jpg"));
        shaded.SaveAsJpeg(Path.Combine(outDir, "shade-on.jpg"));
        Assert.True(Brightness(shaded) < Brightness(plain) - 2);

        using var dark = new Image<Rgba32>(1000, 1500, new Rgba32(20, 22, 30));
        using var darkShaded = new Image<Rgba32>(1000, 1500, new Rgba32(20, 22, 30));
        QualityBadgeRenderer.Draw(dark, q);
        QualityBadgeRenderer.Draw(darkShaded, q, shade: true);
        Assert.Equal(Brightness(dark), Brightness(darkShaded));   // dark posters: nothing added
    }

    [Fact]
    public void ThreeD_KeyAndDrawn()
    {
        var q = new QualityInfo("1080p", null, false, null);
        Assert.Equal("1080p|-|-|-", q.Key);
        Assert.Equal("1080p|-|-|-|3d", (q with { ThreeD = true }).Key);
        Assert.True(new QualityInfo(null, null, false, null) { ThreeD = true }.HasAnything);
    }

    [Fact]
    public void Languages_PickedAndCounted()
    {
        Assert.Equal("EN", LanguageLine.ToTwoLetter("eng"));
        Assert.Equal("FR", LanguageLine.ToTwoLetter("fre"));
        Assert.Equal("DE", LanguageLine.ToTwoLetter("ger"));
        Assert.Equal("ZH", LanguageLine.ToTwoLetter("chi"));
        Assert.Null(LanguageLine.ToTwoLetter("und"));
        Assert.Null(LanguageLine.ToTwoLetter(null));

        var q = new QualityInfo("1080p", null, false, null) { Audio = ["EN", "FR", "JA", "DE"], Subtitles = ["EN", "ES"] };
        var off = new BetterPosters.Configuration.PluginConfiguration();
        Assert.Null(LanguageLine.For(q, off));

        var all = LanguageLine.For(q, new BetterPosters.Configuration.PluginConfiguration { EnableLanguageBadges = true })!;
        Assert.Equal(new[] { "EN", "FR", "JA" }, all.Audio);
        Assert.Equal(1, all.AudioMore);
        Assert.Equal(new[] { "EN", "ES" }, all.Subtitles);

        var picked = LanguageLine.For(q, new BetterPosters.Configuration.PluginConfiguration { EnableLanguageBadges = true, BadgeLanguages = "en, fre" })!;
        Assert.Equal(new[] { "EN", "FR" }, picked.Audio);
        Assert.Equal(2, picked.AudioMore);
        Assert.Equal(new[] { "EN" }, picked.Subtitles);
        Assert.Equal(1, picked.SubtitlesMore);
    }

    [Fact]
    public void Languages_FromStreams()
    {
        var streams = new List<MediaStream>
        {
            new() { Type = MediaStreamType.Video, Width = 1920, Height = 1080 },
            new() { Type = MediaStreamType.Audio, Language = "eng", Codec = "aac" },
            new() { Type = MediaStreamType.Audio, Language = "jpn", Codec = "aac" },
            new() { Type = MediaStreamType.Audio, Language = "eng", Codec = "ac3" },
            new() { Type = MediaStreamType.Subtitle, Language = "spa" },
            new() { Type = MediaStreamType.Subtitle, Language = "und" }
        };
        var q = QualityInfo.FromStreams(streams, _ => VideoRangeType.SDR)!;
        Assert.Equal(new[] { "EN", "JA" }, q.Audio);
        Assert.Equal(new[] { "ES" }, q.Subtitles);
    }
}
