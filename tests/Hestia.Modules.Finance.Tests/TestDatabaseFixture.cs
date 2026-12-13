using Hestia.Testing;

[assembly: AssemblyFixture(typeof(FinanceTests.TestDatabaseFixture))]

namespace FinanceTests;

/// <summary>Starts the test database server once for this test assembly (see <see cref="TestDatabase"/>).</summary>
public sealed class TestDatabaseFixture : IAsyncLifetime
{
    public ValueTask InitializeAsync() => TestDatabase.StartAsync();

    public ValueTask DisposeAsync() => TestDatabase.StopAsync();
}
