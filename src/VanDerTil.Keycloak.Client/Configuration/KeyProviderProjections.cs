using System.Globalization;

using VanDerTil.Keycloak.Client.Client.Representations;

namespace VanDerTil.Keycloak.Client.Configuration;

internal static class KeyProviderProjections
{
    internal static ComponentRepresentation ToComponent(this GeneratedKeyProviderConfiguration key)
    {
        var template = key.Template;
        var component = new ComponentRepresentation
        {
            Name = key.Name,
            ProviderId = template.ProviderId,
            ProviderType = "org.keycloak.keys.KeyProvider",
            Config = new()
            {
                [template.Parameter] = [template.Value],
                ["priority"] = [key.Priority.ToString(CultureInfo.InvariantCulture)],
            },
        };
        if (template.Parameter == "keySize")
        {
            component.Config["algorithm"] = [template.Algorithm];
        }
        component.SetState(key.State);
        return component;
    }

    internal static void SetState(this ComponentRepresentation component, KeyProviderState state)
    {
        component.Config["enabled"] = [state == KeyProviderState.Disabled ? "false" : "true"];
        component.Config["active"] = [state == KeyProviderState.Active ? "true" : "false"];
    }
}
