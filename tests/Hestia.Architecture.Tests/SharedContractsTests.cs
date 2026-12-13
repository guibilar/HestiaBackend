using System.Xml.Linq;
using Hestia.Contracts;

namespace Hestia.Architecture.Tests;

/// <summary>
/// Hestia.Contracts holds the base contract of the events. It must not bring ASP.NET Core, EF Core, Wolverine, or other
/// Hestia projects with it.
/// </summary>
public class SharedContractsTests
{
    [Fact]
    public void SharedContracts_HaveNoPackageOrProjectReferences()
    {
        var project = XDocument.Load(Path.Combine(Solution.RootDirectory(), "src", "Hestia.Contracts", "Hestia.Contracts.csproj"));

        Assert.Empty(project.Descendants("PackageReference"));
        Assert.Empty(project.Descendants("ProjectReference"));
        Assert.Empty(project.Descendants("FrameworkReference"));
    }

    [Fact]
    public void SharedContracts_UseOnlyTheBaseLibrary()
    {
        var references = HestiaContracts.Assembly.GetReferencedAssemblies().Select(reference => reference.Name!).ToList();

        Assert.All(references, name => Assert.True(name == "netstandard" || name == "System" || name.StartsWith("System.", StringComparison.Ordinal),
            $"Hestia.Contracts references {name}."));
    }

    [Fact]
    public void EveryFinanceEvent_IsARecord_WithAVersionAndAnEventIdThatTravel()
    {
        // The finance events keep the namespace Hestia.Modules.Finance.Contracts, in the contracts of the Finance module.
        var events = typeof(Hestia.Modules.Finance.Contracts.IFinanceQueries).Assembly.GetExportedTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IIntegrationEvent).IsAssignableFrom(type))
            .ToList();

        Assert.NotEmpty(events);
        Assert.All(events, type =>
        {
            // Records, so a consumer can compare and log them.
            Assert.NotNull(type.GetMethod("<Clone>$"));
            var version = type.GetProperty(nameof(IIntegrationEvent.Version))!;
            Assert.True(version.CanWrite, $"{type.Name}.Version must have an init accessor, so it travels with the event.");
            // T36: the consumers use it to handle each event once.
            var eventId = type.GetProperty(nameof(IIntegrationEvent.EventId))!;
            Assert.True(eventId.CanWrite, $"{type.Name}.EventId must have an init accessor, so it travels with the event.");
        });
    }
}
