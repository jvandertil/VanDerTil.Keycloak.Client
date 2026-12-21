using Refit;

using VanDerTil.Keycloak.Client.Client.Representations;

namespace VanDerTil.Keycloak.Client.Client;

internal interface IKeysResource
{
    [Get("/admin/realms/{realm}/components?type=org.keycloak.keys.KeyProvider")]
    Task<List<ComponentRepresentation>> GetKeyProvidersAsync(string realm, CancellationToken cancellationToken = default);

    [Get("/admin/realms/{realm}/keys")]
    Task<KeysRepresentation> GetKeysAsync(string realm, CancellationToken cancellationToken = default);
}
