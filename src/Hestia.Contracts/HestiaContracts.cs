namespace Hestia.Contracts;

/// <summary>
/// The contracts that all modules share: the base contract of the events (<see cref="IIntegrationEvent"/>). The events
/// of a module are in its <c>.Contracts</c> project.
/// </summary>
public static class HestiaContracts
{
    /// <summary>The assembly that holds the shared contracts.</summary>
    public static System.Reflection.Assembly Assembly => typeof(HestiaContracts).Assembly;
}
