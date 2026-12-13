using Hestia.Testing;

[assembly: AssemblyFixture(typeof(Hestia.Modules.Finance.Tests.TestDatabaseFixture))]

namespace Hestia.Modules.Finance.Tests;

/// <summary>Starts the test database server once for this test assembly (see <see cref="TestDatabase"/>).</summary>
public sealed class TestDatabaseFixture : IAsyncLifetime
{
    public ValueTask InitializeAsync() => TestDatabase.StartAsync();

    public ValueTask DisposeAsync() => TestDatabase.StopAsync();
}
