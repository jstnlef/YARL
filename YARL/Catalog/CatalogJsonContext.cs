using System.Text.Json.Serialization;

namespace YARL.Catalog;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LauncherProfile))]
[JsonSerializable(typeof(OfficialRelease))]
internal partial class CatalogJsonContext : JsonSerializerContext
{
}
