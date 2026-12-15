using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using VanDerTil.Keycloak.Client.Configuration;

namespace VanDerTil.Keycloak.Client.Tests.Integration;

[TestClass]
[TestCategory("Integration")]
public sealed class KeyProviderApiTests
{
    private const string KeyProviderType = "org.keycloak.keys.KeyProvider";
    private KeycloakFixture _fixture = null!;

    [TestInitialize]
    public async Task InitializeAsync()
    {
        _fixture = await KeycloakFixture.GetAsync();
    }

    [TestMethod]
    public async Task Should_CreateGeneratedKeyProviders_AndDemoteExistingProviders()
    {
        var realmId = KeycloakFixture.CreateUniqueRealmId();
        await _fixture.ConfigureRealmAsync(realmId, realm => realm.Enabled());

        using var adminApi = await _fixture.CreateAuthenticatedHttpClientAsync();
        await CreateKeyProviderAsync(adminApi, realmId, "rsa-generated-2048", "rsa-generated", CreateConfig("100", "true", ("keySize", "2048"), ("algorithm", "RS256")));
        await CreateKeyProviderAsync(adminApi, realmId, "aes-generated-128", "aes-generated", CreateConfig("100", "true", ("secretSize", "16")));
        await CreateKeyProviderAsync(adminApi, realmId, "rsa-generated-3072", "rsa-generated", CreateConfig("110", "true", ("keySize", "3072"), ("algorithm", "RS256")));
        await CreateKeyProviderAsync(adminApi, realmId, "rsa-generated-4096", "rsa-generated", CreateConfig("109", "true", ("keySize", "4096"), ("algorithm", "RS256")));
        await CreateKeyProviderAsync(adminApi, realmId, "rsa-enc-generated-3072", "rsa-enc-generated", CreateConfig("110", "true", ("keySize", "3072"), ("algorithm", "RSA-OAEP-256")));
        await CreateKeyProviderAsync(adminApi, realmId, "rsa-enc-generated-4096", "rsa-enc-generated", CreateConfig("109", "true", ("keySize", "4096"), ("algorithm", "RSA-OAEP-256")));
        await CreateKeyProviderAsync(adminApi, realmId, "aes-generated-256", "aes-generated", CreateConfig("110", "true", ("secretSize", "32")));

        await DemoteProviderAsync(adminApi, realmId, "rsa-generated-2048");
        await DemoteProviderAsync(adminApi, realmId, "aes-generated-128");

        var oldRsa = await GetProviderAsync(adminApi, realmId, "rsa-generated-2048");
        oldRsa["config"]!["active"]![0]!.GetValue<string>().ShouldBe("false");
        oldRsa["config"]!["enabled"]![0]!.GetValue<string>().ShouldBe("true");
        oldRsa["config"]!["keySize"]![0]!.GetValue<string>().ShouldBe("2048");
        oldRsa["providerId"]!.GetValue<string>().ShouldBe("rsa-generated");

        var oldAes = await GetProviderAsync(adminApi, realmId, "aes-generated-128");
        oldAes["config"]!["active"]![0]!.GetValue<string>().ShouldBe("false");
        oldAes["config"]!["enabled"]![0]!.GetValue<string>().ShouldBe("true");
        oldAes["config"]!["secretSize"]![0]!.GetValue<string>().ShouldBe("16");

        var newRsa = await GetProviderAsync(adminApi, realmId, "rsa-generated-3072");
        newRsa["config"]!["keySize"]![0]!.GetValue<string>().ShouldBe("3072");
        newRsa["config"]!["algorithm"]![0]!.GetValue<string>().ShouldBe("RS256");

        var newRsa4096 = await GetProviderAsync(adminApi, realmId, "rsa-generated-4096");
        newRsa4096["config"]!["keySize"]![0]!.GetValue<string>().ShouldBe("4096");
        newRsa4096["config"]!["algorithm"]![0]!.GetValue<string>().ShouldBe("RS256");

        var newRsaEncryption = await GetProviderAsync(adminApi, realmId, "rsa-enc-generated-3072");
        newRsaEncryption["config"]!["keySize"]![0]!.GetValue<string>().ShouldBe("3072");
        newRsaEncryption["config"]!["algorithm"]![0]!.GetValue<string>().ShouldBe("RSA-OAEP-256");

        var newRsaEncryption4096 = await GetProviderAsync(adminApi, realmId, "rsa-enc-generated-4096");
        newRsaEncryption4096["config"]!["keySize"]![0]!.GetValue<string>().ShouldBe("4096");
        newRsaEncryption4096["config"]!["algorithm"]![0]!.GetValue<string>().ShouldBe("RSA-OAEP-256");

        var newAes = await GetProviderAsync(adminApi, realmId, "aes-generated-256");
        newAes["config"]!["secretSize"]![0]!.GetValue<string>().ShouldBe("32");

        using var keysResponse = await adminApi.GetAsync($"/admin/realms/{realmId}/keys");
        keysResponse.EnsureSuccessStatusCode();
        using var keySet = await keysResponse.Content.ReadFromJsonAsync<JsonDocument>();
        var keys = keySet!.RootElement.GetProperty("keys").EnumerateArray().ToArray();
        keys.Select(key => key.GetProperty("status").GetString()?.ToUpperInvariant()).ShouldContain("ACTIVE");
        keys.Select(key => key.GetProperty("status").GetString()?.ToUpperInvariant()).ShouldContain("PASSIVE");
    }

    private static async Task CreateKeyProviderAsync(
        HttpClient adminApi,
        string realmId,
        string name,
        string providerId,
        Dictionary<string, string[]> config)
    {
        using var response = await adminApi.PostAsJsonAsync($"/admin/realms/{realmId}/components", new
        {
            name,
            providerId,
            providerType = KeyProviderType,
            config,
        });
        response.EnsureSuccessStatusCode();
    }

    private static async Task DemoteProviderAsync(HttpClient adminApi, string realmId, string name)
    {
        var provider = await GetProviderAsync(adminApi, realmId, name);
        var id = provider["id"]!.GetValue<string>();
        var config = provider["config"]!.AsObject();
        config["active"] = new JsonArray(JsonValue.Create("false"));
        config["enabled"] = new JsonArray(JsonValue.Create("true"));

        using var response = await adminApi.PutAsJsonAsync($"/admin/realms/{realmId}/components/{id}", provider);
        response.EnsureSuccessStatusCode();
    }

    private static async Task<JsonObject> GetProviderAsync(HttpClient adminApi, string realmId, string name)
    {
        var providers = (await adminApi.GetFromJsonAsync<JsonArray>(
            $"/admin/realms/{realmId}/components?type={Uri.EscapeDataString(KeyProviderType)}"))!;
        return providers
            .Select(provider => provider!.AsObject())
            .Single(provider => provider["name"]!.GetValue<string>() == name);
    }

    private static Dictionary<string, string[]> CreateConfig(
        string priority,
        string active,
        params (string Name, string Value)[] additionalValues)
    {
        var config = new Dictionary<string, string[]>
        {
            ["priority"] = [priority],
            ["enabled"] = ["true"],
            ["active"] = [active],
        };
        foreach (var (name, value) in additionalValues)
        {
            config[name] = [value];
        }
        return config;
    }
}
