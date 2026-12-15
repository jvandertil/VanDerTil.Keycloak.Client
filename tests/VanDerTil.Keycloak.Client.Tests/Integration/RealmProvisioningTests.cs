using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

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

    [TestMethod]
    public async Task Should_ConfigureExistingRealmWithRealmScopedServiceAccount()
    {
        const string serviceClientId = "realm-scoped-provisioner";
        const string serviceClientSecret = "realm-scoped-secret";
        var realmId = KeycloakFixture.CreateUniqueRealmId();
        await _fixture.ConfigureRealmAsync(realmId, realm =>
        {
            realm.Enabled();
            realm.AddClient(serviceClientId, client => client
                .Confidential()
                .WithSecret(serviceClientSecret)
                .WithClientRoleScope("realm-management", "realm-admin"));
        });

        await EnableRealmScopedServiceAccountAsync(realmId, serviceClientId);

        await using var services = CreateRealmScopedServices(realmId, serviceClientId, serviceClientSecret);
        var accessToken = await services.GetRequiredService<OpenIdConnectAccessTokenProvider>()
            .GetAccessTokenAsync(CancellationToken.None);
        using (var scopedApi = new HttpClient { BaseAddress = _fixture.BaseAddress })
        {
            scopedApi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var existingRealm = await scopedApi.GetAsync($"/admin/realms/{realmId}");
            existingRealm.EnsureSuccessStatusCode();
            using var masterRealm = await scopedApi.GetAsync("/admin/realms/master");
            masterRealm.IsSuccessStatusCode.ShouldBeFalse();
        }

        await services.GetRequiredService<KeycloakConfigurator>().ConfigureAsync(
            configuration => configuration.AddRealm(realmId, realm =>
            {
                realm.WithDisplayName("Configured by realm scoped service account");
                realm.AddRole("realm-scoped-role");
                realm.AddClient("realm-scoped-app", client => client.Public());
            }),
            CancellationToken.None);

        var realms = await _fixture.CreateClientAsync<IRealmResource>();
        (await realms.GetAsync(realmId)).DisplayName.ShouldBe("Configured by realm scoped service account");

        var roles = await _fixture.CreateClientAsync<IRolesResource>();
        (await roles.GetAllAsync(realmId)).Select(role => role.Name).ShouldContain("realm-scoped-role");

        var clients = await _fixture.CreateClientAsync<IClientsResource>();
        (await clients.GetAllAsync(realmId)).Select(client => client.ClientId).ShouldContain("realm-scoped-app");
    }

    private async Task EnableRealmScopedServiceAccountAsync(string realmId, string clientId)
    {
        using var adminApi = await _fixture.CreateAuthenticatedHttpClientAsync();
        var clients = (await adminApi.GetFromJsonAsync<JsonElement[]>($"/admin/realms/{realmId}/clients"))!;
        var clientInternalId = clients.Single(client => client.GetProperty("clientId").GetString() == clientId)
            .GetProperty("id").GetString();
        var realmManagementClientId = clients.Single(client => client.GetProperty("clientId").GetString() == "realm-management")
            .GetProperty("id").GetString();

        using var clientResponse = await adminApi.GetAsync($"/admin/realms/{realmId}/clients/{clientInternalId}");
        clientResponse.EnsureSuccessStatusCode();
        var client = (await clientResponse.Content.ReadFromJsonAsync<JsonObject>())!;
        client["serviceAccountsEnabled"] = true;
        using var updateClientResponse = await adminApi.PutAsJsonAsync(
            $"/admin/realms/{realmId}/clients/{clientInternalId}",
            client);
        updateClientResponse.EnsureSuccessStatusCode();

        // Keycloak 26.8 requires this built-in scope for custom tokens to access the Admin REST API.
        var clientScopes = (await adminApi.GetFromJsonAsync<JsonElement[]>($"/admin/realms/{realmId}/client-scopes"))!;
        var adminApiScopeId = clientScopes.Single(scope => scope.GetProperty("name").GetString() == "kc-admin-api")
            .GetProperty("id").GetString();
        using var attachScopeResponse = await adminApi.PutAsync(
            $"/admin/realms/{realmId}/clients/{clientInternalId}/default-client-scopes/{adminApiScopeId}",
            content: null);
        attachScopeResponse.EnsureSuccessStatusCode();

        using var serviceAccountResponse = await adminApi.GetAsync(
            $"/admin/realms/{realmId}/clients/{clientInternalId}/service-account-user");
        serviceAccountResponse.EnsureSuccessStatusCode();
        using var serviceAccount = await serviceAccountResponse.Content.ReadFromJsonAsync<JsonDocument>();
        var serviceAccountUserId = serviceAccount!.RootElement.GetProperty("id").GetString();

        using var roleResponse = await adminApi.GetAsync(
            $"/admin/realms/{realmId}/clients/{realmManagementClientId}/roles/realm-admin");
        roleResponse.EnsureSuccessStatusCode();
        using var realmAdminRole = await roleResponse.Content.ReadFromJsonAsync<JsonDocument>();
        using var roleMappingsResponse = await adminApi.PostAsJsonAsync(
            $"/admin/realms/{realmId}/users/{serviceAccountUserId}/role-mappings/clients/{realmManagementClientId}",
            new[] { realmAdminRole!.RootElement });
        roleMappingsResponse.EnsureSuccessStatusCode();
    }

    private ServiceProvider CreateRealmScopedServices(string realmId, string clientId, string clientSecret)
    {
        var services = new ServiceCollection();
        services.AddOptions<KeycloakConnectionOptions>().Configure(options =>
        {
            options.BaseUrl = _fixture.BaseAddress.ToString();
            options.AdminRealm = realmId;
            options.AuthenticationMode = AuthenticationMode.ClientCredentials;
            options.ClientId = clientId;
            options.ClientSecret = clientSecret;
        });
        services.AddHttpClient(OpenIdConnectAccessTokenProvider.HttpClientName);
        services.AddHttpClient(RefitClientFactory.HttpClientName, (serviceProvider, client) =>
        {
            client.BaseAddress = new Uri(serviceProvider.GetRequiredService<IOptions<KeycloakConnectionOptions>>().Value.BaseUrl);
        });
        services.AddSingleton<OpenIdConnectAccessTokenProvider>();
        services.AddSingleton<RefitClientFactory>();
        services.AddSingleton<KeycloakConfigurator>();
        return services.BuildServiceProvider();
    }

}
