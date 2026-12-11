using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterPosters;

/// <summary>
/// The configuration signature and the fingerprint of the final poster saved by Lumière.
/// </summary>
[JsonConverter(typeof(AppliedEntryJsonConverter))]
public sealed record AppliedEntry(string Signature, string? PosterHash, string? BaseSignature = null, string? SourceFingerprint = null, string? BadgeImageKeys = null, string? BadgeImageStamp = null);

/// <summary>
/// Reads legacy applied.json string values as signatures without a poster hash.
/// </summary>
public sealed class AppliedEntryJsonConverter : JsonConverter<AppliedEntry>
{
    /// <inheritdoc />
    public override AppliedEntry Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new AppliedEntry(reader.GetString() ?? string.Empty, null);
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("An applied entry must be a string or object.");
        }

        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        string? signature = null;
        string? posterHash = null;
        string? baseSignature = null;
        string? sourceFingerprint = null;
        string? badgeImageKeys = null;
        string? badgeImageStamp = null;
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.Equals("Signature", StringComparison.OrdinalIgnoreCase))
            {
                signature = property.Value.GetString();
            }
            else if (property.Name.Equals("PosterHash", StringComparison.OrdinalIgnoreCase))
            {
                posterHash = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.GetString();
            }
            else if (property.Name.Equals("BaseSignature", StringComparison.OrdinalIgnoreCase))
            {
                baseSignature = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.GetString();
            }
            else if (property.Name.Equals("SourceFingerprint", StringComparison.OrdinalIgnoreCase))
            {
                sourceFingerprint = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.GetString();
            }
            else if (property.Name.Equals("BadgeImageKeys", StringComparison.OrdinalIgnoreCase))
            {
                badgeImageKeys = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.GetString();
            }
            else if (property.Name.Equals("BadgeImageStamp", StringComparison.OrdinalIgnoreCase))
            {
                badgeImageStamp = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.GetString();
            }
        }

        if (string.IsNullOrEmpty(signature))
        {
            throw new JsonException("An applied entry has no configuration signature.");
        }

        return new AppliedEntry(signature, posterHash, baseSignature, sourceFingerprint, badgeImageKeys, badgeImageStamp);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, AppliedEntry value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("Signature", value.Signature);
        if (value.PosterHash is null)
        {
            writer.WriteNull("PosterHash");
        }
        else
        {
            writer.WriteString("PosterHash", value.PosterHash);
        }

        writer.WriteString("BaseSignature", value.BaseSignature);
        writer.WriteString("SourceFingerprint", value.SourceFingerprint);
        writer.WriteString("BadgeImageKeys", value.BadgeImageKeys);
        writer.WriteString("BadgeImageStamp", value.BadgeImageStamp);
        writer.WriteEndObject();
    }
}
