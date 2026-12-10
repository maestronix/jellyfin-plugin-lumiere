using System;
using System.Collections.Generic;
using System.Text.Json;
using BetterPosters;
using Xunit;

namespace BetterPosters.Tests;

public class AppliedEntryTests
{
    [Fact]
    public void ReadsLegacyAppliedValuesAsSignaturesWithoutHashes()
    {
        const string json = "{\"00000000-0000-0000-0000-000000000001\":\"old-signature\"}";

        var entries = JsonSerializer.Deserialize<Dictionary<Guid, AppliedEntry>>(json);

        Assert.NotNull(entries);
        var entry = entries[Guid.Parse("00000000-0000-0000-0000-000000000001")];
        Assert.Equal("old-signature", entry.Signature);
        Assert.Null(entry.PosterHash);
    }

    [Fact]
    public void ReadsAndWritesSignatureAndPosterHash()
    {
        const string json = "{\"00000000-0000-0000-0000-000000000001\":{\"Signature\":\"signature\",\"PosterHash\":\"ABCDEF\"}}";
        var entries = JsonSerializer.Deserialize<Dictionary<Guid, AppliedEntry>>(json);

        Assert.NotNull(entries);
        var entry = entries[Guid.Parse("00000000-0000-0000-0000-000000000001")];
        Assert.Equal("signature", entry.Signature);
        Assert.Equal("ABCDEF", entry.PosterHash);

        var roundTrip = JsonSerializer.Deserialize<Dictionary<Guid, AppliedEntry>>(JsonSerializer.Serialize(entries));
        Assert.NotNull(roundTrip);
        Assert.Equal(entry, roundTrip[Guid.Parse("00000000-0000-0000-0000-000000000001")]);
    }
    [Fact]
    public void ReadsAndWritesEarlyExitFingerprints()
    {
        const string json = "{\"00000000-0000-0000-0000-000000000001\":{\"Signature\":\"signature\",\"PosterHash\":\"ABCDEF\",\"BaseSignature\":\"base\",\"SourceFingerprint\":\"source\",\"BadgeImageKeys\":\"hdr,imax\",\"BadgeImageStamp\":\"hdr@-,imax@123\"}}";
        var entries = JsonSerializer.Deserialize<Dictionary<Guid, AppliedEntry>>(json);

        Assert.NotNull(entries);
        var entry = entries[Guid.Parse("00000000-0000-0000-0000-000000000001")];
        Assert.Equal("base", entry.BaseSignature);
        Assert.Equal("source", entry.SourceFingerprint);
        Assert.Equal("hdr,imax", entry.BadgeImageKeys);
        Assert.Equal("hdr@-,imax@123", entry.BadgeImageStamp);

        var roundTrip = JsonSerializer.Deserialize<Dictionary<Guid, AppliedEntry>>(JsonSerializer.Serialize(entries));
        Assert.NotNull(roundTrip);
        Assert.Equal(entry, roundTrip[Guid.Parse("00000000-0000-0000-0000-000000000001")]);
    }

}
