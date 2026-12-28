using Aspire.Hosting.ApplicationModel;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using VanDerTil.Keycloak.Client;
using VanDerTil.Keycloak.Client.Configuration;

namespace Aspire.Hosting;

/// <summary>Provisions Keycloak resources from a .NET Aspire AppHost.</summary>
public static class KeycloakProvisioningExtensions
{
    /// <summary>
    /// Runs the supplied callback when Keycloak becomes ready, before dependents using WaitFor start.
    /// </summary>
    /// <remarks>
    /// Uses the resource's local endpoint and bootstrap administrator credentials in run mode only.
    /// The configurator is valid for the duration of the callback. Await all provisioning work inside it.
    /// </remarks>
    public static IResourceBuilder<KeycloakResource> WithProvisioning(
        this IResourceBuilder<KeycloakResource> builder,
        Func<IKeycloakConfigurator, CancellationToken, Task> provision)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(provision);

        if (!builder.ApplicationBuilder.ExecutionContext.IsRunMode)
        {
            return builder;
        }

        return builder.OnResourceReady(async (resource, _, ct) =>
        {
            var username = resource.AdminUserNameParameter is { } parameter
                ? await parameter.GetValueAsync(ct).ConfigureAwait(false)
                : "admin";
            var password = await resource.AdminPasswordParameter.GetValueAsync(ct).ConfigureAwait(false);

            // Keep each resource's credentials and HTTP clients isolated from other AppHost services.
            var services = new ServiceCollection();
            using var configuration = new ConfigurationManager();
            services.AddKeycloakClient(configuration, options =>
            {
                options.BaseUrl = resource.GetEndpoint("http").Url;
                options.AdminUsername = username;
                options.AdminPassword = password;
                options.AuthenticationMode = AuthenticationMode.DirectGrant;
            });

            await using var provider = services.BuildServiceProvider();
            await provision(provider.GetRequiredService<IKeycloakConfigurator>(), ct).ConfigureAwait(false);
        });
    }
}
