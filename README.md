# VanDerTil.Keycloak.Client

Define Keycloak configuration alongside your application code with a strongly typed, fluent C# API. Provision Keycloak for local development, integration tests and production deployments.

## Scope

You choose when to run provisioning and which resources to configure. Each run reads the relevant Keycloak
state and applies your declarations. You can use the same library with a local Keycloak instance hosted by
Aspire, a test container or an existing production server.

The library leaves omitted resources alone. For example, omitting a key provider keeps it in the realm.
Deleting it requires an explicit `RemoveKeyProvider` call. For settings on a resource you configure,
see [Partial updates](#partial-updates).

The library keeps no persistent infrastructure state, tracks no resource ownership and provides no change
plans or drift reports. If your team needs infrastructure lifecycle management, consider the
[official Keycloak Terraform provider](https://github.com/keycloak/terraform-provider-keycloak).

## Features

- **Fluent API** - Intuitive builder pattern for defining Keycloak configuration
- **Idempotent Provisioning** - Repeat provisioning without duplicating resources
- **Multiple Authentication Modes** - Direct grant, client credentials, or custom token providers
- **Realm Key Providers** - Generate signing and encryption keys, rotate providers, and explicitly retire old keys
- **Protocol Mapper Support** - Built-in helpers for common OIDC/SAML mappers
- **Dependency Injection Ready** - First-class support for ASP.NET Core DI
- **Partial Updates** - Leave unmanaged settings in Keycloak

## Installation

```bash
dotnet add package VanDerTil.Keycloak.Client
```

## Provision Keycloak from an Aspire AppHost

For local development, reference `VanDerTil.Keycloak.Aspire.Hosting` in your .NET 11 AppHost.
The preview package includes the client and the Aspire 17 Keycloak hosting integration.
Use `WithProvisioning` on the Keycloak resource to reuse your C# configuration without maintaining a realm export.

```csharp
using Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

var keycloak = builder.AddKeycloak("identity")
    .WithProvisioning((configurator, ct) => configurator.ConfigureAsync(config =>
    {
        config.AddRealm("shop", realm => realm.Enabled().AddRole("Manager"));
    }, ct));

builder.AddProject<Projects.Web>("web")
    .WithReference(keycloak)
    .WaitFor(keycloak);

builder.Build().Run();
```

Replace `Projects.Web` with your application project. The callback receives the existing
`IKeycloakConfigurator` and a cancellation token. If you already have a configuration method,
pass it directly to `configurator.ConfigureAsync(ConfigureIdentity, ct)`.

Aspire invokes the callback when Keycloak first becomes ready. The extension resolves the allocated
endpoint and bootstrap administrator credentials from that resource. Await all work inside the callback
so applications using `WaitFor(keycloak)` wait for provisioning to finish. A failed callback fails readiness.

The callback runs in the AppHost during local execution. Publishing does not deploy a provisioning job.
For production deployments, invoke the core client separately with the appropriate credentials.

## Quick Start

### 1. Configure Authentication

The library supports three authentication modes:

#### Option A: Client Credentials (Recommended for Production)

First, create a service account client in Keycloak:
1. Create a new client in the master realm (e.g., `keycloak-provisioner`)
2. Enable "Client authentication"
3. Enable "Service accounts roles"
4. In the "Service account roles" tab, assign admin roles:
   - `realm-management` → `realm-admin` (for realm operations)
   - `master-realm` → `admin` (for master realm access)

**appsettings.json:**
```json
{
  "Keycloak": {
    "Connection": {
      "BaseUrl": "https://keycloak.example.com",
      "AdminRealm": "master",
      "AuthenticationMode": "ClientCredentials",
      "ClientId": "keycloak-provisioner",
      "ClientSecret": "your-client-secret"
    }
  }
}
```

**Startup.cs:**
```csharp
builder.Services.AddKeycloakClient(builder.Configuration);
```

#### Option B: Direct Grant (Development Only)

**⚠️ Warning:** Not recommended for production. Use only for local development.

**appsettings.json:**
```json
{
  "Keycloak": {
    "Connection": {
      "BaseUrl": "http://localhost:8080",
      "AdminRealm": "master",
      "AuthenticationMode": "DirectGrant",
      "AdminUsername": "admin",
      "AdminPassword": "admin"
    }
  }
}
```

#### Option C: External Token Provider

For advanced scenarios (managed identities, custom flows):

```csharp
builder.Services.AddKeycloakClient(builder.Configuration, options =>
{
    options.AuthenticationMode = AuthenticationMode.ExternalTokenProvider;
    options.TokenProvider = async (ct) =>
    {
        // Your custom token acquisition logic
        return await GetTokenFromAzureKeyVaultOrManagedIdentity(ct);
    };
});
```

### 2. Define and Provision Configuration

```csharp
using VanDerTil.Keycloak.Client;
using VanDerTil.Keycloak.Client.Configuration;

var app = builder.Build();

// Define and apply configuration
var configurator = app.Services.GetRequiredService<IKeycloakConfigurator>();
await configurator.ConfigureAsync(
    config =>
    {
        config.AddRealm("my-app", realm =>
        {
            realm.WithDisplayName("My Application");
            realm.Enabled();

            // Add realm-level role
            realm.AddRole("app-user");

            // Add a client
            realm.AddClient("my-app-web", client =>
            {
                client.Confidential();
                client.WithSecret("client-secret");
                client.WithStandardFlow();
                client.AddRedirectUri("https://myapp.example.com/signin-oidc");
                client.AddPostLogoutRedirectUri("https://myapp.example.com/signout-callback-oidc");

                // Add client-level roles
                client.AddRole("admin");
                client.AddRole("user");

                // Add protocol mapper
                client.AddProtocolMapper(
                    ProtocolMapperBuilder.UserClientRolesToClaim("client-roles", "roles"));
            });

            // Add a user
            realm.AddUser("john.doe", user =>
            {
                user.WithEmail("john.doe@example.com");
                user.WithFirstName("John");
                user.WithLastName("Doe");
                user.WithTemporaryPassword("temporary-password");

                // Assign realm role
                user.InRole("app-user");

                // Assign client role
                user.InClientRole("my-app-web", "admin");
            });
        });
    },
    CancellationToken.None);
```

## Complete Examples

### Example 1: Basic Realm Setup

```csharp
config.AddRealm("production", realm =>
{
    realm.WithDisplayName("Production Environment");
    realm.Enabled();
});
```

### Example 2: Public Client (SPA)

```csharp
realm.AddClient("my-spa", client =>
{
    client.Public(); // No client secret
    client.WithStandardFlow();
    client.AddRedirectUri("http://localhost:4200/*");
    client.AddPostLogoutRedirectUri("http://localhost:4200/");
});
```

### Example 3: Confidential Client with Custom Claims

```csharp
realm.AddClient("backend-api", client =>
{
    client.Confidential();
    client.WithSecret("api-secret");
    client.WithStandardFlow();

    // Add roles that will be mapped to tokens
    client.AddRole("read-data");
    client.AddRole("write-data");

    // Map client roles to a token claim
    client.AddProtocolMapper(
        ProtocolMapperBuilder.UserClientRolesToClaim(
            "api-roles", // Mapper name
            "api_roles"  // Claim name in token
        ));
});
```

### Example 4: User Provisioning with Multiple Roles

```csharp
realm.AddUser("jane.admin", user =>
{
    user.WithEmail("jane@example.com");
    user.WithFirstName("Jane");
    user.WithLastName("Admin");
    user.WithTemporaryPassword("temp123!");

    // Realm-level role
    user.InRole("app-user");

    // Multiple client roles
    user.InClientRole("backend-api", "read-data");
    user.InClientRole("backend-api", "write-data");
    user.InClientRole("my-app-web", "admin");
});
```

### Example 5: Running at Startup

```csharp
public class KeycloakProvisioningService : IHostedService
{
    private readonly IKeycloakConfigurator _configurator;
    private readonly ILogger<KeycloakProvisioningService> _logger;

    public KeycloakProvisioningService(
        IKeycloakConfigurator configurator,
        ILogger<KeycloakProvisioningService> logger)
    {
        _configurator = configurator;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Provisioning Keycloak configuration...");

        await _configurator.ConfigureAsync(
            config =>
            {
                // Your configuration here
            },
            cancellationToken);

        _logger.LogInformation("Keycloak configuration provisioning complete.");
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

// Register in Program.cs
builder.Services.AddHostedService<KeycloakProvisioningService>();
```

## Groups, restricted roles, and session policies

New clients created by this library default to `Full Scope Allowed` disabled, unlike Keycloak's usual default.
Configure the role scope mappings and protocol mappers needed by each application; users must also hold those roles.
This may change role claims for newly provisioned clients. Existing clients retain their setting unless explicitly
changed with `WithFullScopeAllowed`. Use `WithFullScopeAllowed(true)` to opt into Keycloak's broad role scope.

```csharp
config.AddRealm("my-app", realm =>
{
    realm.Enabled();
    // These settings affect every client in this realm. Choose them deliberately.
    realm.WithRefreshTokenRotation(true, maxReuse: 0);
    realm.WithSsoSessionIdleTimeout(TimeSpan.FromMinutes(45));
    realm.WithSsoSessionMaxLifespan(TimeSpan.FromHours(9));

    string[] permissions = ["Activity.View", "Activity.Manage"];
    realm.AddClient("admin-web", client =>
    {
        client.Confidential().WithStandardFlow().WithPkceS256();
        client.WithSecret(clientSecret); // Supply from environment configuration or a secret store.
        client.AddRedirectUri(signInCallback);
        client.AddPostLogoutRedirectUri(signOutCallback);
        client.WithFullScopeAllowed(false);
        foreach (var permission in permissions) 
            client.AddRole(permission);
        client.WithClientRoleScope("admin-web", permissions);
        // For realm roles, use client.WithRealmRoleScope("realm-role");
        client.AddProtocolMapper(ProtocolMapperBuilder.UserClientRolesToClaim("application-roles", "roles")
            .WithConfig("usermodel.clientRoleMapping.clientId", "admin-web")
            .WithConfig("id.token.claim", "true")
            .WithConfig("multivalued", "true"));
        client.WithRefreshTokens(true);
        client.WithAccessTokenLifespan(TimeSpan.FromMinutes(5));
        client.WithClientSessionIdleTimeout(TimeSpan.FromMinutes(35));
        client.WithClientSessionMaxLifespan(TimeSpan.FromHours(8));
    });

    realm.AddGroup("Developer", group => group.WithClientRoles("admin-web", permissions));

    // The caller owns environment checks and explicit seed opt-in.
    if (isLocalDevelopment && seedEnabled)
        realm.AddUser("developer", user => user.WithPassword(seedPassword).InGroup("Developer"));
});
```

`WithClientRoles` owns the group's **direct mappings for the named client**. `WithClientRoleScope` owns the client's
**direct scope mappings for the named role-owning client**. Both reconcile additions and removals on every run;
passing an empty array removes all mappings in that managed slice. Omitting a call preserves its mappings.
Realm roles, other clients' mappings, role definitions, and unrelated users are preserved. Missing referenced clients
or roles fail explicitly. The library provisions all clients and roles before resolving scopes and groups.

`WithRealmRoleScope` similarly owns the client's direct realm-role scope mappings: it replaces that set,
an empty call removes it, and omitting the call preserves it. It does not affect client-role mappings or mappings
in linked client scopes. Define the realm roles separately and assign them to users as needed.

Groups are top-level groups, addressed by their exact path; names containing `/` are rejected. `InGroup` adds
membership without removing existing memberships. Repeated provisioning does not duplicate the group or membership.
It does not map group names into tokens. Restrict the built-in mapper to the application client as above; identities
without effective scoped application roles receive no `roles` claim and must receive no application permissions.

Client access-token and session settings are client-specific. Realm SSO idle/max settings cap client sessions and must
allow the chosen client limits. Keycloak advances idle time on authentication or refresh, rather than every application
request; include the application's refresh interval and any intended outage allowance when choosing the identity-provider
idle ceiling. The example values illustrate these separate limits and are not application lifetime defaults.
Rotation is a **realm-wide** Keycloak setting; other realm clients are affected. Ordinary refresh tokens remain bound to
online sessions; this configuration does not request offline access. Durations require positive whole seconds within
`Int32` range. Unspecified policy settings and unmodeled Keycloak representation fields survive partial updates.

## Rotating realm keys

Give each generation a unique name. Higher priority wins among active keys with the same algorithm and use. For example, rotate the default RS256 signer and add an AES-256 encryption provider inside a realm callback.

```csharp
realm
    .AddKeyProvider("signing-2026", KeyProviderTemplate.Signing.RS256.Bits4096,
        key => key.WithPriority(110).Active())
    .ConfigureKeyProvider("rsa-generated", key => key.Passive())
    .AddKeyProvider("encryption-2026", KeyProviderTemplate.Encryption.AES256,
        key => key.WithPriority(110));
```

A passive provider can still verify old signatures or decrypt existing artifacts. Once dependent tokens, sessions and encrypted data have expired, use `ConfigureKeyProvider("rsa-generated", key => key.Disabled())` to prevent all use while retaining the component. In a later deployment, replace that declaration with `RemoveKeyProvider("rsa-generated")` to delete it permanently.

Provisioning validates named providers before writing and checks active replacements before retiring keys. You decide when retirement is safe. You can retire an algorithm without a replacement. Adding a different algorithm leaves realm and client signing preferences unchanged.

## Authentication Setup Details

### Setting Up Client Credentials Authentication

1. **Login to Keycloak Admin Console**
2. **Navigate to the Master Realm** (or your admin realm)
3. **Create a new Client:**
   - Client ID: `keycloak-provisioner`
   - Client Protocol: `openid-connect`
   - Access Type: `confidential`
   - Service Accounts Enabled: `ON`
   - Save
4. **Copy the Client Secret** from the Credentials tab
5. **Assign Service Account Roles:**
   - Go to the "Service Account Roles" tab
   - Assign appropriate realm management roles:
     - For full admin access: `realm-management` → `realm-admin`
     - For specific operations, assign granular roles like `manage-clients`, `manage-users`, etc.

### Security Best Practices

- **Never commit secrets to source control**
- **Use Azure Key Vault, AWS Secrets Manager, or similar for production secrets**
- **Prefer Client Credentials flow over Direct Grant for production**
- **Use principle of least privilege** - only assign roles the service account actually needs
- **Rotate secrets regularly**
- **Enable HTTPS** for production Keycloak instances

**Example with Azure Key Vault:**

```csharp
builder.Services.AddKeycloakClient(builder.Configuration, options =>
{
    options.ClientSecret = builder.Configuration["KeyVault:KeycloakClientSecret"];
});
```

## Behavior and Limitations

### Idempotency

The library is designed for safe repeated execution:
- **Create operations** check if the resource exists first
- **Update operations** merge your desired state with existing Keycloak state
- **User role assignments** only add missing roles (never remove)
- **Managed group-role and client-scope mappings** reconcile additions and removals for explicitly named clients

### Partial updates

Manual changes outside the settings you manage are preserved. A later run can overwrite manual changes
to managed settings, including values supplied by builder defaults.

For example, calling `AddRedirectUri` multiple times builds the complete list of redirect URIs for that client.

```csharp
realm.AddClient("my-client", client =>
{
    client.AddRedirectUri("https://app.example.com/callback");
});
```

This configuration replaces the client's redirect URI list with the single URI shown. To preserve the
existing list, omit all `AddRedirectUri` calls for that client.

### When Provisioning Runs

The library does **not** automatically run provisioning. You control when it executes:

- **Startup** - Use `IHostedService` (recommended for apps)
- **On-demand** - Call `ConfigureAsync` from a controller or CLI command
- **Scheduled** - Use a background worker or cron job

## Architecture

### Components

- **`KeycloakConfigurationBuilder`** - Top-level entry point; collects realms
- **`RealmBuilder`** - Defines a realm and its clients, users, roles
- **`ClientBuilder`** - Configures OIDC/SAML clients
- **`UserBuilder`** - Provisions users with credentials and role assignments
- **`ProtocolMapperBuilder`** - Creates token claim mappers
- **`KeycloakConfigurator`** - Orchestrates the provisioning workflow
- **`OpenIdConnectAccessTokenProvider`** - Obtains admin API access tokens
- **`RefitClientFactory`** - Creates typed HTTP clients for Keycloak REST API

### Provisioning Flow

1. Obtain admin access token (via configured authentication mode)
2. Build desired state from fluent configuration
3. Fetch existing Keycloak state
4. Apply the declared configuration
   - Create missing realms/clients/users
   - Update existing resources (merge semantics)
   - Assign roles that aren't already assigned

## API Reference

### RealmBuilder

| Method | Description |
|--------|-------------|
| `WithDisplayName(string)` | Sets the realm's display name |
| `Enabled()` | Enables the realm |
| `AddClient(string, Action<ClientBuilder>)` | Adds a client to the realm |
| `AddUser(string, Action<UserBuilder>)` | Adds a user to the realm |
| `AddRole(string)` | Ensures a realm-level role exists; omitted roles are not deleted |
| `WithSsoSessionIdleTimeout(TimeSpan)` | Sets the realm SSO idle timeout |
| `WithSsoSessionMaxLifespan(TimeSpan)` | Sets the realm SSO maximum lifespan |
| `WithRefreshTokenRotation(bool, int)` | Sets realm-wide refresh-token rotation and max reuse |
| `AddGroup(string, Action<GroupBuilder>)` | Adds/configures a top-level group |
| `AddKeyProvider(name, template, configure?)` | Creates or reconciles a generated provider. Omitted settings reset to active and priority 0 on every run |
| `ConfigureKeyProvider(name, configure)` | Changes only selected settings on an existing provider, including a Keycloak default |
| `RemoveKeyProvider(name)` | Deletes the named provider if present |

Provider names are case-sensitive and must be unique within the realm. Omitted providers are untouched. Changing a template requires a new provider name to avoid regenerating key material in place.

### KeyProviderBuilder

- `WithPriority(long)` accepts signed priorities, including Keycloak's fallback priority of -100.
- `Active()` enables new operations. `Passive()` enables only verification and decryption. Both re-enable disabled providers.
- `Disabled()` retains the component and prevents use. Select at most one state per declaration.

### KeyProviderTemplate

- Signing options include `Signing.RS256.Bits3072`, `Signing.RS256.Bits4096`, `Signing.ES384` (P-384) and `Signing.ES512` (P-521).
- Symmetric encryption uses a shared AES secret of 128, 192 or 256 bits, for example `Encryption.AES256`.
- Asymmetric encryption uses a public/private key pair with `Encryption.RsaOaep256.Bits3072` or `Encryption.RsaOaep256.Bits4096`.

### ClientBuilder

| Method | Description |
|--------|-------------|
| `WithName(string)` | Sets the client's display name |
| `Public()` | Marks the client as public (no secret) |
| `Confidential()` | Marks the client as confidential (has secret) |
| `WithSecret(string)` | Sets the client secret |
| `WithStandardFlow()` | Enables standard OpenID Connect flow |
| `AddRedirectUri(string)` / `AddRedirectUris(params string[])` | Adds redirect URIs |
| `AddPostLogoutRedirectUri(string)` / `AddPostLogoutRedirectUris(params string[])` | Adds post-logout redirect URIs |
| `Enabled()` | Enables the client |
| `AddRole(string)` / `AddRoles(params string[])` | Ensures client-level roles exist; omitted roles are not deleted |
| `AddProtocolMapper(ProtocolMapperBuilder)` | Adds a protocol mapper |
| `WithFullScopeAllowed(bool)` | Sets whether all roles are in the client's scope |
| `WithClientRoleScope(string, params string[])` | Replaces direct scope mappings for a role-owning client |
| `WithRealmRoleScope(params string[])` | Replaces direct realm-role scope mappings |
| `WithPkceS256()` | Requires S256 PKCE |
| `WithRefreshTokens(bool)` | Enables/disables ordinary session-bound refresh tokens |
| `WithAccessTokenLifespan(TimeSpan)` | Sets the client access-token lifetime |
| `WithClientSessionIdleTimeout(TimeSpan)` / `WithClientSessionMaxLifespan(TimeSpan)` | Sets client session limits |

### UserBuilder

| Method | Description |
|--------|-------------|
| `WithEmail(string)` | Sets the user's email |
| `WithFirstName(string)` | Sets the user's first name |
| `WithLastName(string)` | Sets the user's last name |
| `WithPassword(string)` | Sets a non-temporary password |
| `WithTemporaryPassword(string)` | Sets a temporary password (user must change on first login) |
| `InRole(string)` | Assigns a realm-level role |
| `InClientRole(string, string)` | Assigns a client-level role |
| `InGroup(string)` | Adds the user to a top-level group |

### ProtocolMapperBuilder

| Factory Method | Description |
|----------------|-------------|
| `UserClientRolesToClaim(string, string)` | Maps user's client roles to a token claim |

## Contributing

Contributions are welcome! Please:

1. Fork the repository
2. Create a feature branch
3. Add tests for new functionality
4. Ensure all tests pass
5. Submit a pull request

### Running Tests

Tests use Testcontainers to spin up a Keycloak instance. Docker is required.

```bash
dotnet test
```

### Building

```bash
dotnet build VanDerTil.Keycloak.Client.slnx
```

## License

MIT License - see [LICENSE](LICENSE) for details

## Support

- 🐛 **Issues:** [GitHub Issues](https://github.com/jvandertil/VanDerTil.Keycloak.Client/issues)
- 📖 **Documentation:** [GitHub Repository](https://github.com/jvandertil/VanDerTil.Keycloak.Client)

## Changelog

See GitHub release for release notes.
