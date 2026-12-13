using Hestia.Testing;

[assembly: AssemblyFixture(typeof(Hestia.Api.Tests.TestDatabaseFixture))]

namespace Hestia.Api.Tests;

/// <summary>
/// Starts the test database server once for this test assembly (see <see cref="TestDatabase"/>).
/// </summary>
public sealed class TestDatabaseFixture : IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await TestDatabase.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await TestDatabase.StopAsync();
    }
}
