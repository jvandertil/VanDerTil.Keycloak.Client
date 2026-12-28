using System.Linq;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

using Microsoft.Extensions.DependencyInjection;

using VanDerTil.Keycloak.Client.Client;

namespace VanDerTil.Keycloak.Client.Tests.Integration;

[TestClass]
[TestCategory("Integration")]
public sealed class AspireProvisioningTests
{
    [TestMethod]
    public async Task Keycloak_ready_event_provisions_the_realm_using_the_allocated_endpoint()
    {
        var fixture = await KeycloakFixture.GetAsync();
        var realm = KeycloakFixture.CreateUniqueRealmId();
        var builder = DistributedApplication.CreateBuilder();
        var password = builder.AddParameter("password", "admin", secret: true);
        var keycloak = builder.AddKeycloak("identity", adminPassword: password)
            .WithProvisioning((configurator, ct) => configurator.ConfigureAsync(
                config => config.AddRealm(realm, r => r.Enabled()), ct));

        // Use the shared Testcontainers server in place of a second container launched by Aspire.
        var endpoint = keycloak.Resource.Annotations.OfType<EndpointAnnotation>().Single(e => e.Name == "http");
        endpoint.AllocatedEndpoint = new AllocatedEndpoint(endpoint, fixture.BaseAddress.Host, fixture.BaseAddress.Port);
        await using var services = builder.Services.BuildServiceProvider();
        var realms = await fixture.CreateClientAsync<IRealmsResource>();
        (await realms.GetAllAsync()).Any(r => r.Realm == realm).ShouldBeFalse();

        await builder.Eventing.PublishAsync(new ResourceReadyEvent(keycloak.Resource, services));

        (await realms.GetAsync(realm)).Enabled.ShouldBeTrue();
    }
}
