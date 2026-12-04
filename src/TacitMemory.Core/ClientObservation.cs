namespace TacitMemory.Core;

public sealed record ClientObservation(
    string Name,
    string Version,
    string ProtocolVersion,
    IReadOnlyList<string> Capabilities,
    IReadOnlyList<string> Extensions);
