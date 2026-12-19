using System.Text.Json;
using System.Text.Json.Serialization;

namespace VanDerTil.Keycloak.Client.Client.Representations;

internal sealed class ComponentRepresentation
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; init; }
    public required string Name { get; init; }
    public required string ProviderId { get; init; }
    public string ProviderType { get; init; } = "org.keycloak.keys.KeyProvider";
    public required Dictionary<string, string[]> Config { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; set; }
}

internal sealed class KeysRepresentation
{
    public required Dictionary<string, string> Active { get; init; }
    public required List<KeyMetadata> Keys { get; init; }
}

internal sealed class KeyMetadata
{
    public required string ProviderId { get; init; }
    public required string Kid { get; init; }
    public required string Algorithm { get; init; }
    public required string Use { get; init; }
    public required string Status { get; init; }
    public long ProviderPriority { get; init; }
}
