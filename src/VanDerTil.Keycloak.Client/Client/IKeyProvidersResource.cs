using Refit;

using VanDerTil.Keycloak.Client.Client.Representations;

namespace VanDerTil.Keycloak.Client.Client;

internal interface IKeyProvidersResource
{
    [Get("/admin/realms/{realm}/components?type=org.keycloak.keys.KeyProvider")]
    Task<List<ComponentRepresentation>> GetAllAsync(string realm, CancellationToken cancellationToken = default);

    [Get("/admin/realms/{realm}/components/{id}")]
    Task<ComponentRepresentation> GetAsync(string realm, string id, CancellationToken cancellationToken = default);

    [Post("/admin/realms/{realm}/components")]
    Task CreateAsync(string realm, [Body] ComponentRepresentation body, CancellationToken cancellationToken);

    [Put("/admin/realms/{realm}/components/{id}")]
    Task UpdateAsync(string realm, string id, [Body] ComponentRepresentation body, CancellationToken cancellationToken);

    [Delete("/admin/realms/{realm}/components/{id}")]
    Task DeleteAsync(string realm, string id, CancellationToken cancellationToken);

    [Get("/admin/realms/{realm}/keys")]
    Task<KeysRepresentation> GetKeysAsync(string realm, CancellationToken cancellationToken = default);
}
