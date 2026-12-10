using System.IO;
using BetterPosters;
using BetterPosters.Configuration;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace BetterPosters.Tests;

public class PosterOptimizationTests
{
    private static byte[] Sample(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height);
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return stream.ToArray();
    }

    [Fact]
    public void ReducesWidePosterWithoutChangingAspectRatio()
    {
        var config = new PluginConfiguration { PosterMaxWidth = 900 };
        var optimized = PosterService.OptimizePoster(Sample(2000, 3000), config);

        using var image = Image.Load(optimized);
        Assert.Equal(900, image.Width);
        Assert.Equal(1350, image.Height);
    }

    [Fact]
    public void OptimizedPosterIsEncodedAsJpeg()
    {
        var config = new PluginConfiguration { PosterMaxWidth = 900 };
        var optimized = PosterService.OptimizePoster(Sample(1200, 1800), config);

        Assert.True(optimized.Length >= 2);
        Assert.Equal(0xFF, optimized[0]);
        Assert.Equal(0xD8, optimized[1]);
    }

    [Fact]
    public void DoesNotUpscaleSmallPoster()
    {
        var config = new PluginConfiguration { PosterMaxWidth = 900 };
        var optimized = PosterService.OptimizePoster(Sample(500, 750), config);

        using var image = Image.Load(optimized);
        Assert.Equal(500, image.Width);
        Assert.Equal(750, image.Height);
    }

    [Fact]
    public void InvalidSettingsFallBackToDefaults()
    {
        var config = new PluginConfiguration { PosterMaxWidth = 0, PosterJpegQuality = 101 };
        Assert.Equal(900, config.EffectivePosterMaxWidth);
        Assert.Equal(85, config.EffectivePosterJpegQuality);
    }

    [Fact]
    public void DisabledOptimizationReturnsOriginalBytes()
    {
        var bytes = Sample(2000, 3000);
        var config = new PluginConfiguration { EnablePosterOptimization = false };

        Assert.Same(bytes, PosterService.OptimizePoster(bytes, config));
    }
    [Fact]
    public void UsesConfiguredMaximumWidth()
    {
        var config = new PluginConfiguration { PosterMaxWidth = 1200 };
        var optimized = PosterService.OptimizePoster(Sample(2000, 1000), config);

        using var image = Image.Load(optimized);
        Assert.Equal(1200, image.Width);
        Assert.Equal(600, image.Height);
    }

}
