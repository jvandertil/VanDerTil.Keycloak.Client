using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

using VanDerTil.Keycloak.Client.Client;
using VanDerTil.Keycloak.Client.Configuration;

namespace VanDerTil.Keycloak.Client.Tests.Integration;

[TestClass]
[TestCategory("Integration")]
public sealed class KeyProviderTests
{
    private readonly string _realm = KeycloakFixture.CreateUniqueRealmId();
    private KeycloakFixture _fixture = null!;
    private IKeysResource _keys = null!;
    private IComponentsResource _components = null!;

    [TestInitialize]
    public async Task InitializeAsync()
    {
        _fixture = await KeycloakFixture.GetAsync();
        _keys = await _fixture.CreateClientAsync<IKeysResource>();
        _components = await _fixture.CreateClientAsync<IComponentsResource>();
    }

    [TestMethod]
    public async Task Generated_keys_retain_identity_across_repeated_provisioning_and_priority_reset()
    {
        var templates = new[]
        {
            KeyProviderTemplate.Signing.RS256.Bits3072, KeyProviderTemplate.Signing.RS256.Bits4096,
            KeyProviderTemplate.Signing.ES384, KeyProviderTemplate.Signing.ES512,
            KeyProviderTemplate.Encryption.AES128, KeyProviderTemplate.Encryption.AES192, KeyProviderTemplate.Encryption.AES256,
            KeyProviderTemplate.Encryption.RsaOaep256.Bits3072, KeyProviderTemplate.Encryption.RsaOaep256.Bits4096,
        };
        void Configure(RealmBuilder realm)
        {
            for (var i = 0; i < templates.Length; i++)
            {
                realm.AddKeyProvider($"key-{i}", templates[i], key => key.WithPriority(110 + i));
            }
        }

        await _fixture.ConfigureRealmAsync(_realm, Configure);
        var original = await _keys.GetKeysAsync(_realm);
        await _fixture.ConfigureRealmAsync(_realm, Configure);
        await _fixture.ConfigureRealmAsync(_realm, realm => realm.AddKeyProvider("key-0", templates[0]));

        var components = await _keys.GetKeyProvidersAsync(_realm);
        var current = await _keys.GetKeysAsync(_realm);
        for (var i = 0; i < templates.Length; i++)
        {
            var template = templates[i];
            var component = components.Single(c => c.Name == $"key-{i}");
            component.ProviderId.ShouldBe(template.ProviderId);
            component.Config[template.Parameter].Single().ShouldBe(template.Value);
            component.Config["priority"].Single().ShouldBe(i == 0 ? "0" : (110 + i).ToString());
            var key = current.Keys.Single(k => k.ProviderId == component.Id);
            key.Algorithm.ShouldBe(template.Algorithm);
            key.Use.ShouldBe(template.Use);
            key.Kid.ShouldNotBeNullOrEmpty();
            key.Kid.ShouldBe(original.Keys.Single(k => k.ProviderId == component.Id).Kid);
        }
    }

    [TestMethod]
    public async Task Default_provider_can_be_retired_reenabled_and_explicitly_removed()
    {
        await _fixture.ConfigureRealmAsync(_realm, r => r.Enabled());
        var component = (await _keys.GetKeyProvidersAsync(_realm)).Single(c => c.Name == "rsa-generated");
        var kid = (await _keys.GetKeysAsync(_realm)).Keys.Single(k => k.ProviderId == component.Id).Kid;
        Task Change(Action<KeyProviderBuilder> configure) =>
            _fixture.ConfigureRealmAsync(_realm, r => r.ConfigureKeyProvider(component.Name, configure));

        await Change(k => k.WithPriority(-100).Disabled());
        (await _components.GetAsync(_realm, component.Id!)).Config["enabled"].Single().ShouldBe("false");
        await Change(k => k.Passive());
        var passive = (await _keys.GetKeysAsync(_realm)).Keys.Single(k => k.ProviderId == component.Id);
        passive.Status.ShouldBe("PASSIVE");
        passive.Kid.ShouldBe(kid);
        await Change(k => k.Disabled());
        await Change(k => k.Active());
        var active = (await _keys.GetKeysAsync(_realm)).Keys.Single(k => k.ProviderId == component.Id);
        active.Status.ShouldBe("ACTIVE");
        active.Kid.ShouldBe(kid);
        (await _components.GetAsync(_realm, component.Id!)).Config["priority"].Single().ShouldBe("-100");

        await _fixture.ConfigureRealmAsync(_realm, r => r.RemoveKeyProvider(component.Name));
        await _fixture.ConfigureRealmAsync(_realm, r => r.RemoveKeyProvider(component.Name));
        (await _keys.GetKeyProvidersAsync(_realm)).Any(c => c.Id == component.Id).ShouldBeFalse();
    }

    [TestMethod]
    public async Task Rotation_signs_new_tokens_and_still_accepts_old_signatures()
    {
        var signIn = await SignInScenario.CreateAsync(_fixture);
        using var tokens = await signIn.LoginAsync();
        var token = tokens.RootElement.GetProperty("access_token").GetString()!;
        var original = (await _keys.GetKeysAsync(signIn.RealmId)).Active["RS256"];

        await _fixture.ConfigureRealmAsync(signIn.RealmId, r => r
            .ConfigureKeyProvider("rsa-generated", k => k.Passive())
            .AddKeyProvider("replacement", KeyProviderTemplate.Signing.RS256.Bits3072, k => k.WithPriority(110)));

        using var user = await signIn.GetUserInfoAsync(token);
        using var renewed = await signIn.LoginAsync();
        var selected = (await _keys.GetKeysAsync(signIn.RealmId)).Active["RS256"];
        selected.ShouldNotBe(original);
        ReadKid(token).ShouldBe(original);
        ReadKid(renewed.RootElement.GetProperty("access_token").GetString()!).ShouldBe(selected);
    }

    private static string ReadKid(string token)
    {
        using var header = JsonDocument.Parse(System.Buffers.Text.Base64Url.DecodeFromChars(token.Split('.')[0]));
        return header.RootElement.GetProperty("kid").GetString()!;
    }

    [TestMethod]
    public async Task Passive_aes_key_can_decrypt_an_existing_restart_cookie()
    {
        var signIn = await SignInScenario.CreateAsync(_fixture, r =>
            r.AddKeyProvider("original", KeyProviderTemplate.Encryption.AES256, k => k.WithPriority(110)));
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = _fixture.BaseAddress,
        };
        var auth = $"realms/{signIn.RealmId}/protocol/openid-connect/auth?client_id={SignInScenario.ClientId}&redirect_uri=https://localhost:7257/signin-oidc&response_type=code&scope=openid&code_challenge_method=S256&code_challenge={new string('a', 43)}";
        using var response = await http.GetAsync(auth);
        response.EnsureSuccessStatusCode();
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("KC_RESTART=", StringComparison.Ordinal)).Split(';')[0];
        cookie.Count(c => c == '.').ShouldBe(4);
        var original = (await _keys.GetKeysAsync(signIn.RealmId)).Active["AES"];
        var action = Regex.Match(await response.Content.ReadAsStringAsync(), "<form[^>]*action=\"([^\"]+)\"").Groups[1].Value;

        await _fixture.ConfigureRealmAsync(signIn.RealmId, r => r
            .AddKeyProvider("next", KeyProviderTemplate.Encryption.AES256, k => k.WithPriority(120))
            .ConfigureKeyProvider("original", k => k.Passive()));

        (await _keys.GetKeysAsync(signIn.RealmId)).Active["AES"].ShouldNotBe(original);
        // With the session cookie gone, Keycloak must recover the client from KC_RESTART.
        var uri = new Uri(WebUtility.HtmlDecode(action));
        uri.GetLeftPart(UriPartial.Authority).ShouldBe(http.BaseAddress!.GetLeftPart(UriPartial.Authority));
        http.DefaultRequestHeaders.Add("Cookie", cookie);
        using var restart = await http.GetAsync(uri);
        restart.StatusCode.ShouldBe(HttpStatusCode.Found);
        restart.Headers.Location!.Query.ShouldContain(SignInScenario.ClientId);

        await _fixture.ConfigureRealmAsync(signIn.RealmId, r => r.ConfigureKeyProvider("original", k => k.Disabled()));
        using var disabled = await http.GetAsync(uri);
        disabled.StatusCode.ShouldNotBe(HttpStatusCode.Found);
    }
}
