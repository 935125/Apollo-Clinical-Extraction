using Npgsql;

namespace Apollo.Backend.Tests;

public sealed class RemediationDatabaseSafetyTests
{
    [Theory]
    [InlineData("Host=127.0.0.1;Database=cx_platform;Username=fixture")]
    [InlineData("Host=hospital.example.invalid;Database=cx_audit_test;Username=fixture")]
    [InlineData("Host=127.0.0.1;Database=cx_audit_test;Username=fixture;Options=-c role=another_role")]
    public void DatabaseNameAloneCannotAuthorizeDestructiveFixtures(string connection) =>
        Assert.Throws<InvalidOperationException>(() => IsolatedDatabase.ValidateTarget(connection, true));

    [Fact]
    public void BothExplicitApprovalAndActualDatabaseRoleAndMarkerAreRequired()
    {
        const string connection = "Host=127.0.0.1;Database=cx_audit_test_synthetic;Username=fixture";
        Assert.Throws<InvalidOperationException>(() => IsolatedDatabase.ValidateTarget(connection, false));
        IsolatedDatabase.ValidateTarget(connection, true);
        var settings = new NpgsqlConnectionStringBuilder(connection);
        Assert.Throws<InvalidOperationException>(() => IsolatedDatabase.ValidateIdentity(settings, "cx_platform", "fixture", IsolatedDatabase.DisposableMarker));
        Assert.Throws<InvalidOperationException>(() => IsolatedDatabase.ValidateIdentity(settings, settings.Database!, "unexpected-role", IsolatedDatabase.DisposableMarker));
        Assert.Throws<InvalidOperationException>(() => IsolatedDatabase.ValidateIdentity(settings, settings.Database!, "fixture", null));
        IsolatedDatabase.ValidateIdentity(settings, settings.Database!, "fixture", IsolatedDatabase.DisposableMarker);
    }
}
