using System.Text.Json;
using System.Text.Json.Serialization;

namespace YARL.Api;

public sealed record SongDisplayMetadata(string? Album = null, string? Year = null, string? Genre = null,
    string? Source = null, string? Playlist = null)
{
    public const int MaxBytes = 8 * 1024;

    public byte[] ToUtf8Json() =>
        JsonSerializer.SerializeToUtf8Bytes(this, SubmissionJsonContext.Default.SongDisplayMetadata);
}

internal sealed class Participant
{
    public required string AccountId { get; init; }
    public required string Token { get; init; }
    public bool PublishReplay { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    AllowDuplicateProperties = false, RespectNullableAnnotations = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(Participant[]))]
[JsonSerializable(typeof(SongDisplayMetadata))]
internal partial class SubmissionJsonContext : JsonSerializerContext
{
}
