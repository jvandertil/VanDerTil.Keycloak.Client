using System.Linq;
using System.Text.Json;

using VanDerTil.Keycloak.Client.Client;
using VanDerTil.Keycloak.Client.Configuration;

namespace VanDerTil.Keycloak.Client.Tests.Integration;

[TestClass]
[TestCategory("Integration")]
public sealed class RealmProvisioningTests
{
    private KeycloakFixture _fixture = null!;

    [TestInitialize]
    public async Task InitializeAsync()
    {
        _fixture = await KeycloakFixture.GetAsync();
    }

    [TestMethod]
    public async Task Should_CreateEnabledRealm()
    {
        // Arrange
        var realmId = KeycloakFixture.CreateUniqueRealmId();

        // Act
        await _fixture.ConfigureRealmAsync(realmId, realm => realm.Enabled());

        // Assert
        var realms = await _fixture.CreateClientAsync<IRealmResource>();
        (await realms.GetAsync(realmId)).Enabled.ShouldBeTrue();
    }

    [TestMethod]
    public async Task Should_SetLoginTheme_When_CreatingRealm()
    {
        var realmId = KeycloakFixture.CreateUniqueRealmId();

        await _fixture.ConfigureRealmAsync(realmId, realm => realm.WithLoginTheme("keycloak"));

        var realms = await _fixture.CreateClientAsync<IRealmResource>();
        (await realms.GetAsync(realmId)).LoginTheme.ShouldBe("keycloak");
    }

    [TestMethod]
    public async Task Should_ChangeLoginTheme_And_PreserveOtherRealmSettings()
    {
        var realmId = KeycloakFixture.CreateUniqueRealmId();
        await _fixture.ConfigureRealmAsync(realmId, realm => realm
            .WithDisplayName("Existing realm")
            .WithLoginTheme("keycloak")
            .Enabled());
        var realms = await _fixture.CreateClientAsync<IRealmResource>();
        var existing = await realms.GetAsync(realmId);
        existing.AdditionalProperties.ShouldNotBeNull()["registrationAllowed"] = JsonSerializer.SerializeToElement(true);
        await realms.UpdateAsync(realmId, existing);

        await _fixture.ConfigureRealmAsync(realmId, realm => realm.WithLoginTheme("keycloak.v2"));

        var updated = await realms.GetAsync(realmId);
        updated.LoginTheme.ShouldBe("keycloak.v2");
        updated.DisplayName.ShouldBe("Existing realm");
        updated.Enabled.ShouldBeTrue();
        updated.AdditionalProperties.ShouldNotBeNull()["registrationAllowed"].GetBoolean().ShouldBeTrue();
    }

    [TestMethod]
    public async Task Should_PreserveLoginTheme_When_OmittedFromRealmUpdate()
    {
        var realmId = KeycloakFixture.CreateUniqueRealmId();
        await _fixture.ConfigureRealmAsync(realmId, realm => realm.WithLoginTheme("keycloak"));

        await _fixture.ConfigureRealmAsync(realmId, realm => realm.WithDisplayName("Renamed realm"));

        var realms = await _fixture.CreateClientAsync<IRealmResource>();
        var updated = await realms.GetAsync(realmId);
        updated.DisplayName.ShouldBe("Renamed realm");
        updated.LoginTheme.ShouldBe("keycloak");
    }

    [TestMethod]
    public async Task Should_CreateRealmRolesWithoutDuplicates_When_ConfiguredAgain()
    {
        // Arrange
        var realmId = KeycloakFixture.CreateUniqueRealmId();
        static void ConfigureRoles(RealmBuilder realm) => realm.AddRole("admin").AddRole("scheduler");
        await _fixture.ConfigureRealmAsync(realmId, ConfigureRoles);

        // Act
        await _fixture.ConfigureRealmAsync(realmId, ConfigureRoles);

        // Assert
        var roles = await _fixture.CreateClientAsync<IRolesResource>();
        var names = (await roles.GetAllAsync(realmId, CancellationToken.None)).Select(role => role.Name).ToArray();
        names.Count(name => name == "admin").ShouldBe(1);
        names.Count(name => name == "scheduler").ShouldBe(1);
    }

}
