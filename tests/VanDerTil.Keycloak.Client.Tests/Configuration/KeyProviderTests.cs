using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;

using VanDerTil.Keycloak.Client.Client;
using VanDerTil.Keycloak.Client.Configuration;

namespace VanDerTil.Keycloak.Client.Tests.Configuration;

[TestClass]
public sealed class KeyProviderTests
{
    [TestMethod]
    public void Declarations_snapshot_defaults_and_preserve_omitted_settings()
    {
        KeyProviderBuilder? captured = null;
        var realm = new RealmBuilder("test")
            .AddKeyProvider("New", KeyProviderTemplate.Encryption.AES256, key => captured = key)
            .ConfigureKeyProvider("new", key => key.WithPriority(long.MinValue))
            .RemoveKeyProvider("old");

        var snapshot = realm.Build().KeyProviders;
        captured!.WithPriority(long.MaxValue).Disabled();
        realm.RemoveKeyProvider("another");

        snapshot.Count.ShouldBe(3);
        snapshot[0].ShouldBe(new GeneratedKeyProviderConfiguration("New", KeyProviderTemplate.Encryption.AES256, 0, KeyProviderState.Active));
        snapshot[1].ShouldBe(new ExistingKeyProviderConfiguration("new", long.MinValue, null));
        snapshot[2].ShouldBe(new RemovedKeyProviderConfiguration("old"));
    }

    [TestMethod]
    public void Invalid_or_conflicting_declarations_are_rejected()
    {
        var realm = new RealmBuilder("test").RemoveKeyProvider("old");
        Should.Throw<ArgumentException>(() => realm.RemoveKeyProvider(" "));
        Should.Throw<ArgumentNullException>(() => realm.AddKeyProvider("key", null!));
        Should.Throw<ArgumentNullException>(() => realm.ConfigureKeyProvider("key", null!));
        Should.Throw<InvalidOperationException>(() => realm.ConfigureKeyProvider("key", _ => { }));
        Should.Throw<InvalidOperationException>(() => realm.ConfigureKeyProvider("old", key => key.Active()));
        Should.Throw<InvalidOperationException>(() => realm.ConfigureKeyProvider("key", key => key.Passive().Disabled()));
    }

    [TestMethod]
    public async Task Templates_project_only_their_own_parameters_and_operational_defaults()
    {
        var templates = new (KeyProviderTemplate Template, string Provider, string Parameter, string Value, string? Algorithm)[]
        {
            (KeyProviderTemplate.Signing.RS256.Bits3072, "rsa-generated", "keySize", "3072", "RS256"),
            (KeyProviderTemplate.Signing.RS256.Bits4096, "rsa-generated", "keySize", "4096", "RS256"),
            (KeyProviderTemplate.Signing.ES384, "ecdsa-generated", "ecdsaEllipticCurveKey", "P-384", null),
            (KeyProviderTemplate.Signing.ES512, "ecdsa-generated", "ecdsaEllipticCurveKey", "P-521", null),
            (KeyProviderTemplate.Encryption.AES128, "aes-generated", "secretSize", "16", null),
            (KeyProviderTemplate.Encryption.AES192, "aes-generated", "secretSize", "24", null),
            (KeyProviderTemplate.Encryption.AES256, "aes-generated", "secretSize", "32", null),
            (KeyProviderTemplate.Encryption.RsaOaep256.Bits3072, "rsa-enc-generated", "keySize", "3072", "RSA-OAEP-256"),
            (KeyProviderTemplate.Encryption.RsaOaep256.Bits4096, "rsa-enc-generated", "keySize", "4096", "RSA-OAEP-256"),
        };

        foreach (var (template, provider, parameter, value, algorithm) in templates)
        {
            var component = new RealmBuilder("test").AddKeyProvider("key", template).Build()
                .KeyProviders.Single().ShouldBeOfType<GeneratedKeyProviderConfiguration>().ToComponent();

            component.ProviderId.ShouldBe(provider);
            component.ProviderType.ShouldBe("org.keycloak.keys.KeyProvider");
            component.Config.Count.ShouldBe(algorithm is null ? 4 : 5);
            component.Config[parameter].Single().ShouldBe(value);
            component.Config["priority"].Single().ShouldBe("0");
            component.Config["enabled"].Single().ShouldBe("true");
            component.Config["active"].Single().ShouldBe("true");
            if (algorithm is not null)
            {
                component.Config["algorithm"].Single().ShouldBe(algorithm);
            }
        }
    }

    private const string Old = """
        {"id":"1","name":"old","providerId":"aes-generated","providerType":"org.keycloak.keys.KeyProvider",
         "parentId":"parent","subType":"custom","extra":{"n":3},
         "config":{"priority":["-100"],"secretSize":["32"],"secret":["**********"],"other":["a","b"]}}
        """;

    [TestMethod]
    public async Task Missing_component_type_blocks_updates()
    {
        using var api = new AdminApi
        {
            Detail = """{"id":"1","name":"old","providerId":"aes-generated","config":{}}""",
        };

        await Should.ThrowAsync<InvalidOperationException>(() =>
            api.ApplyAsync(realm => realm.ConfigureKeyProvider("old", key => key.Passive())));
        api.Writes.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task Partial_update_preserves_full_component_and_masked_secret()
    {
        using var api = new AdminApi();
        await api.ApplyAsync(realm => realm.ConfigureKeyProvider("old", key => key.Passive()));

        var update = api.Writes.Single();
        update.GetProperty("parentId").GetString().ShouldBe("parent");
        update.GetProperty("subType").GetString().ShouldBe("custom");
        update.GetProperty("extra").GetProperty("n").GetInt32().ShouldBe(3);
        var config = update.GetProperty("config");
        config.GetProperty("priority")[0].GetString().ShouldBe("-100");
        config.GetProperty("other")[1].GetString().ShouldBe("b");
        config.GetProperty("secret")[0].GetString().ShouldBe("**********");
        config.GetProperty("active")[0].GetString().ShouldBe("false");
    }

    [TestMethod]
    public async Task Effective_defaults_and_absent_removals_need_no_writes()
    {
        using var api = new AdminApi();
        await api.ApplyAsync(realm => realm.ConfigureKeyProvider("old", key => key.Active().WithPriority(-100))
            .RemoveKeyProvider("absent"));
        api.Writes.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task Invalid_plan_fails_before_creating_any_provider()
    {
        using var api = new AdminApi();
        RealmBuilder Create(RealmBuilder realm) => realm.AddKeyProvider("new", KeyProviderTemplate.Signing.ES384);
        await Should.ThrowAsync<InvalidOperationException>(() => api.ApplyAsync(r => Create(r).ConfigureKeyProvider("Old", k => k.Active())));
        var mismatch = await Should.ThrowAsync<InvalidOperationException>(() => api.ApplyAsync(r => Create(r).AddKeyProvider("old", KeyProviderTemplate.Encryption.AES192)));
        mismatch.Message.ShouldContain("new name");
        api.Components = $"[{Old},{Old}]";
        await Should.ThrowAsync<InvalidOperationException>(() => api.ApplyAsync(r => Create(r).RemoveKeyProvider("old")));
        api.Writes.ShouldBeEmpty();
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Failed_replacement_blocks_retirement(bool rejectCreation)
    {
        using var api = new AdminApi { RejectCreation = rejectCreation };
        var error = await Should.ThrowAsync<InvalidOperationException>(() => api.ApplyAsync(r => r
            .RemoveKeyProvider("old")
            .AddKeyProvider("replacement", KeyProviderTemplate.Signing.ES512, key => key.WithPriority(110))));

        error.ToString().ShouldNotContain("sensitive");
        api.Writes.Single().GetProperty("name").GetString().ShouldBe("replacement");
    }

    [TestMethod]
    [DataRow("AES", "ENC", "ACTIVE", "stale", 110)]
    [DataRow("AES", "ENC", "PASSIVE", "new", 110)]
    [DataRow("AES", "SIG", "ACTIVE", "new", 110)]
    [DataRow("RS256", "ENC", "ACTIVE", "new", 110)]
    [DataRow("AES", "ENC", "ACTIVE", "new", 0)]
    public async Task Retry_verifies_existing_replacement_before_deleting_retired_key(
        string algorithm, string use, string status, string selected, int priority)
    {
        const string Retired = """{"id":"2","name":"retired","providerId":"aes-generated","providerType":"org.keycloak.keys.KeyProvider","config":{}}""";
        using var api = new AdminApi
        {
            Components = $"[{Old},{Retired}]",
            Keys = JsonSerializer.Serialize(new
            {
                active = new Dictionary<string, string> { [algorithm] = selected },
                keys = new[] { new { providerId = "1", kid = "new", algorithm, use, status, providerPriority = priority } },
            }),
        };

        await Should.ThrowAsync<InvalidOperationException>(() => api.ApplyAsync(r => r.RemoveKeyProvider("retired")
            .AddKeyProvider("old", KeyProviderTemplate.Encryption.AES256, k => k.WithPriority(110))));
        api.Writes.Count.ShouldBe(1);
        api.Writes.Single().GetProperty("config").GetProperty("priority")[0].GetString().ShouldBe("110");
    }

    [TestMethod]
    public async Task Malformed_remote_priority_does_not_expose_component_values()
    {
        using var api = new AdminApi { Detail = Old.Replace("-100", "sensitive") };
        var error = await Should.ThrowAsync<InvalidOperationException>(() =>
            api.ApplyAsync(r => r.ConfigureKeyProvider("old", k => k.Active())));
        error.ToString().ShouldNotContain("sensitive");
        api.Writes.ShouldBeEmpty();
    }

    private sealed class AdminApi : HttpMessageHandler, IHttpClientFactory
    {
        internal string Components { get; set; } = $"[{Old}]";
        internal string Detail { get; init; } = Old;
        internal string Keys { get; init; } = """{"keys":[{"providerId":"1","kid":"old-key","providerPriority":-100,"algorithm":"AES","use":"ENC","status":"ACTIVE"}],"active":{"AES":"old-key"}}""";
        internal bool RejectCreation { get; init; }
        internal List<JsonElement> Writes { get; } = [];

        public HttpClient CreateClient(string name) => new(this, false) { BaseAddress = new Uri("https://example.test") };

        internal Task ApplyAsync(Action<RealmBuilder> configure)
        {
            var realm = new RealmBuilder("test");
            configure(realm);
            return new KeyProviderReconciler(new RefitClientFactory(this)).ReconcileAsync(realm.Build(), "token", CancellationToken.None);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                var body = request.RequestUri!.PathAndQuery switch
                {
                    "/admin/realms/test/components?type=org.keycloak.keys.KeyProvider" => Components,
                    "/admin/realms/test/components/1" => Detail,
                    "/admin/realms/test/keys" => Keys,
                    _ => throw new InvalidOperationException("Unexpected request"),
                };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
            }

            Writes.Add(request.Content is null ? default : JsonSerializer.Deserialize<JsonElement>(await request.Content.ReadAsStringAsync(cancellationToken)));
            return RejectCreation
                ? new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("sensitive") }
                : new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}
