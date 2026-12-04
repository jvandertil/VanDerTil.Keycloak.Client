using VanDerTil.Keycloak.Client.Configuration;

namespace VanDerTil.Keycloak.Client.Tests.Configuration;

[TestClass]
public sealed class RealmConfigurationTests
{
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public void Should_RejectMissingLoginThemeName(string? themeName)
    {
        var builder = new RealmBuilder("test-realm");

        Should.Throw<ArgumentException>(() => builder.WithLoginTheme(themeName!))
            .ParamName.ShouldBe(nameof(themeName));
    }
}
