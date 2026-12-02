namespace Reaparr.PlexApi.Contracts;

/// <summary>Separates the usable server list from the evidence that a server is absent.</summary>
/// <param name="Servers">Servers used by the existing access reconciliation rules.</param>
/// <param name="ObservedServerIdentifiers">Server identifiers seen in either resource view; null if either view was unavailable.</param>
public sealed record PlexServerDiscoveryResult(
    List<PlexServerAccessDTO> Servers,
    IReadOnlySet<string>? ObservedServerIdentifiers
);
