using Refit;

using VanDerTil.Keycloak.Client.Client.Representations;

namespace VanDerTil.Keycloak.Client.Client;

internal interface IComponentsResource
{
    [Get("/admin/realms/{realm}/components/{id}")]
    Task<ComponentRepresentation> GetAsync(string realm, string id, CancellationToken cancellationToken = default);

    [Post("/admin/realms/{realm}/components")]
    Task CreateAsync(string realm, [Body] ComponentRepresentation body, CancellationToken cancellationToken);

    [Put("/admin/realms/{realm}/components/{id}")]
    Task UpdateAsync(string realm, string id, [Body] ComponentRepresentation body, CancellationToken cancellationToken);

    [Delete("/admin/realms/{realm}/components/{id}")]
    Task DeleteAsync(string realm, string id, CancellationToken cancellationToken);
}
