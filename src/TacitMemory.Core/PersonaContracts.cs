using TacitMemory.Core.Persona;

namespace TacitMemory.Core;

public sealed record PersonaReport(
    MemoryFileInfo PersonaFile,
    IReadOnlyList<PersonaSectionView> Global,
    IReadOnlyList<PersonaBlockView> Domains,
    IReadOnlyList<PersonaBlockView> Workstreams,
    MemoryFileInfo CandidatesFile,
    IReadOnlyList<CandidateView> Candidates,
    IReadOnlyList<CandidateView> RejectionList);

public sealed record MemoryFileInfo(string Path, IReadOnlyList<FileProblem> Problems);

public sealed record FileProblem(int? Line, string Location, string Kind, string Description);

public sealed record PersonaSectionView(PersonaSection? Section, string? Heading, IReadOnlyList<PersonaEntryView> Entries);

public sealed record PersonaEntryView(int Line, string? Code, string Text, IReadOnlyList<string> Lines, IReadOnlyList<SourceView> Sources);

public sealed record PersonaBlockView(string Name, int Line, string? Trigger, IReadOnlyList<PersonaSectionView> Sections);

public sealed record CandidateView(string Title, PersonaSection Section, string Scope, IReadOnlyList<CandidateOccurrenceView> Occurrences);

public sealed record CandidateOccurrenceView(string Date, string Quote, bool Rejected);
