using System.Linq;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

using Microsoft.Extensions.DependencyInjection;

namespace VanDerTil.Keycloak.Client.Tests.Configuration;

[TestClass]
public sealed class AspireProvisioningTests
{
    [TestMethod]
    public async Task Provisioning_failure_reaches_the_ready_event_for_the_selected_resource_only()
    {
        var builder = DistributedApplication.CreateBuilder();
        var user = builder.AddParameter("username", "operator");
        var password = builder.AddParameter("password", "example", secret: true);
        var other = builder.AddKeycloak("other");
        var failure = new InvalidOperationException("Provisioning failed");
        var keycloak = builder.AddKeycloak("identity", adminUsername: user, adminPassword: password)
            .WithProvisioning((_, _) => Task.FromException(failure));
        var endpoint = keycloak.Resource.Annotations.OfType<EndpointAnnotation>().Single(e => e.Name == "http");
        endpoint.AllocatedEndpoint = new AllocatedEndpoint(endpoint, "localhost", 8080);
        await using var services = builder.Services.BuildServiceProvider();

        await builder.Eventing.PublishAsync(new ResourceReadyEvent(other.Resource, services));
        var error = await Should.ThrowAsync<InvalidOperationException>(() =>
            builder.Eventing.PublishAsync(new ResourceReadyEvent(keycloak.Resource, services)));

        error.ShouldBeSameAs(failure);
    }
}
