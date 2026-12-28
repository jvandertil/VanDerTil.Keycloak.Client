# Agent instructions for VanDerTil.Keycloak.Client

## Project purpose
This .NET 11 library lets applications define Keycloak configuration in C# and provision it through the
admin API. Local development, integration testing and production deployments are all in scope.

## Scope for implementation and review
- Follow the [provisioning scope](README.md#scope) when proposing features, reviewing changes and writing documentation.
- Keep provisioning caller-initiated and idempotent. Compare current Keycloak state with declarations as needed for safe, repeatable updates.
- Preserve unmanaged settings and omitted resources. Require an explicit operation for deletion. A declared replacement list or mapping may remove entries within its documented scope.
- Do not propose or implement full infrastructure reconciliation, automatic pruning of omitted resources, drift detection or reporting, persistent infrastructure state, ownership tracking or general-purpose change planning. These are outside the library's scope, including for production use.
- Keep resource-specific validation and ordering safeguards, such as verifying replacement keys before retiring old ones.

## Build, test, and validation
- Build from the repository root:
  - `dotnet build VanDerTil.Keycloak.Client.slnx --configuration Release --nologo`
- Run the full test suite:
  - `dotnet test VanDerTil.Keycloak.Client.slnx --configuration Release --nologo`
- Run a focused test by fully qualified name:
  - `dotnet test VanDerTil.Keycloak.Client.slnx --configuration Release --nologo --filter "FullyQualifiedName~<TestName>"`
- The full test suite includes Keycloak integration tests using Testcontainers and requires an available Docker daemon. A Keycloak image may need to be downloaded the first time.
- When changing package dependencies, update the package lock files and verify them with `dotnet restore VanDerTil.Keycloak.Client.slnx --locked-mode`.
- Keep changes compatible with the repository's `.editorconfig` and make sure the Release build succeeds.

## Testing instructions

- Use the repository's MSTest and Shouldly setup. Prefer simple handwritten stubs at external boundaries when unit tests need doubles; exercise library components together rather than mocking them.
- Organize tests by behavior or capability. Give tests descriptive names, keep setup proportionate, and extract reusable scenarios when they improve readability.
- Test observable results, generated representations, and persisted Keycloak state instead of private methods or collaborator call sequences. Prioritize meaningful regression risks: failures, repeated provisioning, reconciliation, and preserving unmanaged state.
- Mark tests requiring Keycloak with `[TestCategory("Integration")]` and use the real Testcontainers service. Each test must use its own realm so method-level parallel execution remains safe.
- The Keycloak fixture is lazy and assembly-scoped: it starts on first integration-test use and is disposed in `[AssemblyCleanup]`. Keep unit-only test runs independent of Docker.

## High-level architecture
- Keep the core client in `src/VanDerTil.Keycloak.Client` free of Aspire dependencies. The optional AppHost integration in `src/VanDerTil.Keycloak.Aspire.Hosting` supplies the existing configurator to a resource-ready callback.
- The public configuration surface is builder-based in `src/VanDerTil.Keycloak.Client/Configuration/`:
  - `KeycloakConfigurationBuilder` is the top-level entry point.
  - `RealmBuilder` owns clients, users, and roles for a single realm.
  - `ClientBuilder`, `UserBuilder`, and `ProtocolMapperBuilder` collect desired state, which is snapshotted before provisioning.
- The runtime orchestration layer is `src/VanDerTil.Keycloak.Client/Configuration/KeycloakConfigurator.cs`.
  - It reads the fluent configuration, compares the desired state against Keycloak, and performs create/update operations through the Refit-based resource interfaces.
- The Keycloak API boundary lives in `src/VanDerTil.Keycloak.Client/Client/`:
  - `RefitClientFactory` creates typed Refit clients with a bearer token.
  - Each `I*Resource` interface maps to one Keycloak admin REST resource (realms, clients, users, roles, protocol mappers).
- The request/response payload shape is defined in `src/VanDerTil.Keycloak.Client/Client/Representations/`.
  - These are plain DTOs that mirror Keycloak's admin API JSON shape.
  - When you add a setting, update both the relevant builder and the matching representation type.

## Repository conventions
- Keep the configuration API fluent and builder-oriented. New features should usually be added by extending the builder hierarchy rather than introducing parallel configuration paths.
- Follow the existing pattern where builders collect desired state and expose an internal `Build()` method that returns detached typed configuration. Map this configuration to API representations in explicit projections.
- When changing Keycloak provisioning behavior, wire it through `KeycloakConfigurator` so the new property affects both create and update flows.
- Prefer guard clauses at API boundaries:
  - `ArgumentNullException.ThrowIfNull(...)`
  - `ArgumentException.ThrowIfNullOrWhiteSpace(...)`
- The codebase uses file-scoped namespaces and follows the formatting/naming rules from `.editorconfig`.
- This project targets `net11.0`; keep changes compatible with the current SDK and package graph.

## Implementation notes for common changes
- Adding a new realm/client/user property usually means:
  1. Add a builder method/property in the relevant builder class.
  2. Include the value in the builder's detached configuration and the relevant create/update projections.
  3. Update the corresponding representation class if the payload needs a new JSON field.
  4. Update `KeycloakConfigurator` if the property needs special create/update handling.
- For protocol mappers, use `ProtocolMapperBuilder` and its factory methods (`UserClientRolesToClaim`) instead of hand-rolling raw mapper dictionaries.
- For client roles and user role assignment, preserve the existing idempotent behavior: compare against existing Keycloak state before creating missing roles or mappings.
