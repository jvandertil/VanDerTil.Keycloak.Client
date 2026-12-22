namespace VanDerTil.Keycloak.Client.Configuration;

/// <summary>Controls the priority and availability of a realm key provider.</summary>
public sealed class KeyProviderBuilder
{
    internal KeyProviderBuilder() { }

    internal long? Priority { get; private set; }
    internal KeyProviderState? State { get; private set; }

    /// <summary>Higher priorities take precedence among active keys for the same algorithm and use.</summary>
    public KeyProviderBuilder WithPriority(long priority)
    {
        Priority = priority;
        return this;
    }

    /// <summary>Enables the provider for new operations.</summary>
    public KeyProviderBuilder Active() => Select(KeyProviderState.Active);

    /// <summary>Enables verification and decryption of existing artifacts only.</summary>
    public KeyProviderBuilder Passive() => Select(KeyProviderState.Passive);

    /// <summary>Prevents all use while retaining the provider.</summary>
    public KeyProviderBuilder Disabled() => Select(KeyProviderState.Disabled);

    private KeyProviderBuilder Select(KeyProviderState state)
    {
        if (State.HasValue && State != state)
        {
            throw new InvalidOperationException("Choose only one key provider state.");
        }

        State = state;
        return this;
    }
}

internal enum KeyProviderState { Active, Passive, Disabled }

internal abstract record KeyProviderConfiguration(string Name);
internal sealed record GeneratedKeyProviderConfiguration(string Name, KeyProviderTemplate Template, long Priority, KeyProviderState State)
    : KeyProviderConfiguration(Name);
internal sealed record ExistingKeyProviderConfiguration(string Name, long? Priority, KeyProviderState? State)
    : KeyProviderConfiguration(Name);
internal sealed record RemovedKeyProviderConfiguration(string Name) : KeyProviderConfiguration(Name);
