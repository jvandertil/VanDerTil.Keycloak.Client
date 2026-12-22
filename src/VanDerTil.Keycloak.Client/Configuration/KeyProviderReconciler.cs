using System.Globalization;
using System.Linq;
using System.Text.Json;

using Refit;

using VanDerTil.Keycloak.Client.Client;
using VanDerTil.Keycloak.Client.Client.Representations;

namespace VanDerTil.Keycloak.Client.Configuration;

internal sealed class KeyProviderReconciler(RefitClientFactory factory)
{
    internal async Task ReconcileAsync(RealmConfiguration realm, string token, CancellationToken cancellationToken)
    {
        if (realm.KeyProviders.Count == 0)
        {
            return;
        }

        var keysApi = factory.Create<IKeysResource>(token);
        var components = factory.Create<IComponentsResource>(token);
        try
        {
            await ApplyAsync(keysApi, components, realm.RealmId, realm.KeyProviders, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ApiException or JsonException)
        {
            // Refit exceptions can retain the complete component payload.
            throw new InvalidOperationException($"Keycloak could not reconcile key providers in realm '{realm.RealmId}'.");
        }
    }

    private static async Task ApplyAsync(
        IKeysResource keysApi,
        IComponentsResource components,
        string realm,
        IReadOnlyList<KeyProviderConfiguration> declarations,
        CancellationToken ct)
    {
        var providers = await keysApi.GetKeyProvidersAsync(realm, ct).ConfigureAwait(false);
        var creates = new List<GeneratedKeyProviderConfiguration>();
        var updates = new List<Change>();
        var removals = new List<string>();
        var expected = new List<ExpectedKey>();

        foreach (var declaration in declarations)
        {
            var name = declaration.Name;
            var id = Resolve(providers, name);
            if (declaration is RemovedKeyProviderConfiguration)
            {
                if (id is not null)
                {
                    removals.Add(id);
                }
                continue;
            }

            var generated = declaration as GeneratedKeyProviderConfiguration;
            if (id is null)
            {
                if (generated is null)
                {
                    throw new InvalidOperationException($"Key provider '{name}' does not exist in realm '{realm}'.");
                }
                creates.Add(generated);
                if (generated.State == KeyProviderState.Active)
                {
                    expected.Add(new ExpectedKey(name, generated.Template, generated.Priority));
                }
                continue;
            }

            var component = await components.GetAsync(realm, id, ct).ConfigureAwait(false);
            if (component.Name != name || component.Id != id || component.ProviderType != "org.keycloak.keys.KeyProvider")
            {
                throw new InvalidOperationException($"Key provider '{name}' changed during discovery.");
            }
            if (generated is not null)
            {
                Validate(component, generated.Template);
            }
            var existing = declaration as ExistingKeyProviderConfiguration;
            var change = new Change(component, generated?.Priority ?? existing?.Priority, generated?.State ?? existing?.State);
            updates.Add(change);
            if (change.ExpectActiveKey)
            {
                expected.Add(new ExpectedKey(name, generated?.Template, change.PriorityBeforeRetirement));
            }
        }

        foreach (var key in creates)
        {
            await components.CreateAsync(realm, key.ToComponent(), ct).ConfigureAwait(false);
        }
        foreach (var change in updates)
        {
            await change.ApplyAsync(components, realm, retiring: false, ct).ConfigureAwait(false);
        }

        if (expected.Count > 0)
        {
            if (creates.Count > 0)
            {
                providers = await keysApi.GetKeyProvidersAsync(realm, ct).ConfigureAwait(false);
            }
            var keys = await keysApi.GetKeysAsync(realm, ct).ConfigureAwait(false);
            foreach (var key in expected)
            {
                key.Verify(keys, Resolve(providers, key.Name));
            }
        }

        foreach (var change in updates)
        {
            await change.ApplyAsync(components, realm, retiring: true, ct).ConfigureAwait(false);
        }
        foreach (var id in removals)
        {
            await components.DeleteAsync(realm, id, ct).ConfigureAwait(false);
        }
    }

    private static string? Resolve(List<ComponentRepresentation> providers, string name)
    {
        var matches = providers.Where(p => p.Name == name).ToArray();
        return matches.Length switch
        {
            0 => null,
            1 when !string.IsNullOrWhiteSpace(matches[0].Id) => matches[0].Id,
            _ => throw new InvalidOperationException($"Cannot uniquely resolve key provider '{name}'."),
        };
    }

    private static void Validate(ComponentRepresentation component, KeyProviderTemplate template)
    {
        var config = component.Config;
        var algorithm = config.GetValueOrDefault("algorithm") ?? ["RS256"];
        if (component.ProviderId != template.ProviderId ||
            config.GetValueOrDefault(template.Parameter) is not [var value] || value != template.Value ||
            (template.Parameter == "keySize" && (algorithm is not [var alg] || alg != template.Algorithm)))
        {
            throw new InvalidOperationException($"Key provider '{component.Name}' has incompatible settings. Rotate under a new name.");
        }
    }

    private sealed record ExpectedKey(string Name, KeyProviderTemplate? Template, long Priority)
    {
        internal void Verify(KeysRepresentation keys, string? id)
        {
            if (id is null || !keys.Keys.Any(key => key.ProviderId == id && key.Status == "ACTIVE" &&
                key.ProviderPriority == Priority && !string.IsNullOrEmpty(key.Kid) &&
                (Template is null || (key.Algorithm == Template.Algorithm && key.Use == Template.Use)) &&
                HasValidSelection(keys, key)))
            {
                throw new InvalidOperationException($"Keycloak could not verify the active key for provider '{Name}'.");
            }
        }

        private static bool HasValidSelection(KeysRepresentation keys, KeyMetadata candidate)
        {
            // A higher-priority key can still be in service until retirement. Ties are Keycloak's choice.
            var selected = keys.Active.GetValueOrDefault(candidate.Algorithm);
            return keys.Keys.Any(key => key.Kid == selected && key.Status == "ACTIVE" &&
                key.Algorithm == candidate.Algorithm && key.Use == candidate.Use &&
                key.ProviderPriority >= candidate.ProviderPriority);
        }
    }

    private sealed class Change
    {
        private readonly ComponentRepresentation _component;
        private readonly long? _increase;
        private readonly long? _reduction;
        private readonly KeyProviderState? _promotion;
        private readonly KeyProviderState? _demotion;

        internal bool ExpectActiveKey { get; }
        internal long PriorityBeforeRetirement { get; }

        internal Change(ComponentRepresentation component, long? priority, KeyProviderState? state)
        {
            _component = component;
            var config = component.Config;
            var current = config.GetValueOrDefault("priority") ?? ["0"];
            if (current is not [var value] || !long.TryParse(value, CultureInfo.InvariantCulture, out var currentPriority))
            {
                throw new InvalidOperationException($"Invalid priority for key provider '{component.Name}'.");
            }

            _increase = priority > currentPriority ? priority : null;
            _reduction = priority < currentPriority ? priority : null;
            PriorityBeforeRetirement = _increase ?? currentPriority;

            var enabled = ReadFlag(component, "enabled");
            var active = ReadFlag(component, "active");
            ExpectActiveKey = state == KeyProviderState.Active || (state is null && enabled && active && _reduction is null);
            if (state is null || (enabled == (state != KeyProviderState.Disabled) && active == (state == KeyProviderState.Active)))
            {
                return;
            }

            if (state == KeyProviderState.Active || (state == KeyProviderState.Passive && !enabled))
            {
                _promotion = state;
            }
            else
            {
                _demotion = state;
            }
        }

        private static bool ReadFlag(ComponentRepresentation component, string name)
        {
            if (!component.Config.TryGetValue(name, out var values))
            {
                return true;
            }
            if (values is [var value] && bool.TryParse(value, out var flag))
            {
                return flag;
            }
            throw new InvalidOperationException($"Invalid state for key provider '{component.Name}'.");
        }

        internal Task ApplyAsync(IComponentsResource components, string realm, bool retiring, CancellationToken ct)
        {
            var priority = retiring ? _reduction : _increase;
            var state = retiring ? _demotion : _promotion;
            if (priority is null && state is null)
            {
                return Task.CompletedTask;
            }
            if (priority is long desired)
            {
                _component.Config["priority"] = [desired.ToString(CultureInfo.InvariantCulture)];
            }
            if (state is KeyProviderState target)
            {
                _component.SetState(target);
            }
            return components.UpdateAsync(realm, _component.Id!, _component, ct);
        }
    }
}
