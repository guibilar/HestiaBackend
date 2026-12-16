using Hestia.Testing;

[assembly: AssemblyFixture(typeof(Hestia.Modules.Subscriptions.Tests.TestDatabaseFixture))]

namespace Hestia.Modules.Subscriptions.Tests;

/// <summary>Starts the test database server once for this test assembly (see <see cref="TestDatabase"/>).</summary>
public sealed class TestDatabaseFixture : IAsyncLifetime
{
    public ValueTask InitializeAsync() => TestDatabase.StartAsync();

    public ValueTask DisposeAsync() => TestDatabase.StopAsync();
}
