using System;
using System.IO;
using BetterPosters.Providers;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace BetterPosters.Tests;

[Collection("data folder")]
public class PickerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lumiere-pins-" + Guid.NewGuid().ToString("N"));

    public PickerTests()
    {
        Directory.CreateDirectory(_folder);
        Stores.Folder = _folder;
    }

    public void Dispose()
    {
        Stores.FlushAll();
        Stores.Folder = null;
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }

        GC.SuppressFinalize(this);
    }

    private static byte[] Jpeg(byte shade)
    {
        using var img = new Image<Rgba32>(40, 60, new Rgba32(shade, shade, shade));
        using var ms = new MemoryStream();
        img.SaveAsJpeg(ms);
        return ms.ToArray();
    }

    [Fact]
    public void JsonStore_WritesAndReadsBack()
    {
        var store = new JsonStore<Guid, Pin>("store-test.json");
        var id = Guid.NewGuid();
        store.Set(id, new Pin("/abc.jpg", true));
        store.Flush();
        Assert.True(File.Exists(Path.Combine(_folder, "store-test.json")));

        var again = new JsonStore<Guid, Pin>("store-test.json");
        Assert.True(again.TryGet(id, out var pin));
        Assert.Equal("/abc.jpg", pin.Path);
        Assert.True(pin.Textless);
        Assert.Equal("tmdb:/abc.jpg:t", pin.Key);
    }

    [Fact]
    public void Pins_TmdbAndOwn()
    {
        var id = Guid.NewGuid();
        Pins.SetTmdb(id, "/poster.jpg", false);
        Assert.Equal("tmdb:/poster.jpg:p", Pins.Get(id)!.Key);

        // the poster picked in Jellyfin is copied (as a fresh JPEG) and wins over the TMDb pick
        var file = Path.Combine(_folder, "picked.jpg");
        File.WriteAllBytes(file, Jpeg(90));
        Assert.Null(Pins.SetOwn(id, file));
        var pin = Pins.Get(id)!;
        Assert.NotNull(pin.Own);
        Assert.NotNull(Pins.OwnBytes(pin));

        // Lumière's own poster can't be picked as "my poster"
        var made = Jpeg(200);
        Pins.MarkMade(id, made);
        File.WriteAllBytes(file, made);
        Assert.NotNull(Pins.SetOwn(id, file));
        Assert.NotNull(Pins.SetOwn(id, Path.Combine(_folder, "missing.jpg")));

        Assert.True(Pins.Remove(id));
        Assert.Null(Pins.Get(id));
        Assert.Null(Pins.OwnBytes(pin));   // its copy is deleted with it
    }

    [Fact]
    public void Imaging_ReadsOnlyJpegPngWebp()
    {
        using var img = new Image<Rgba32>(8, 8);
        using var bmp = new MemoryStream();
        img.SaveAsBmp(bmp);
        Assert.ThrowsAny<UnknownImageFormatException>(() => Imaging.Load(bmp.ToArray()));

        using var gif = new MemoryStream();
        img.SaveAsGif(gif);
        Assert.ThrowsAny<UnknownImageFormatException>(() => Imaging.Load(gif.ToArray()));

        using var png = new MemoryStream();
        img.SaveAsPng(png);
        using var read = Imaging.Load(png.ToArray());
        Assert.Equal(8, read.Width);
    }
}
