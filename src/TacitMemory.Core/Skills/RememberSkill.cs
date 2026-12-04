namespace TacitMemory.Core.Skills;

internal static class RememberSkill
{
    public const string Name = "tacit-remember";

    private const string Description =
        "Write this session into the TacitMemory memory now: pages, one activity, persona candidates.";

    private static readonly string Body = $"""
        # Remember this session

        Remember this session in the TacitMemory memory now. Write without asking the user first, except where a step says to ask.
        If you have not read the `{MemorySkill.Name}` skill in this session yet, read it first.
        {CommandSkill.UserText}

        ## Steps
        1. Go through this session against the "Worth recording" rules; skip low-value details, and if nothing lasting happened, say so briefly instead of writing filler.
        2. Pages: `recall` first. Update the page that covers the matter with write_page upsert_section (using the hash recall shows), or use op=update_header to add aliases, related or supersedes links; create one with its type (and supersedes if it replaces an older page) only when no existing page fits. Point to facts that already live in code, docs or config instead of copying them.
        3. Activities with write_recent: one for each workstream this session advanced, with its workstream set (leave workstream unset when none matches; never invent a name), each a single conclusion and its reason. If this session already wrote an activity for a workstream, rewrite it with `replaces`, using its short code from the earlier reply.
        4. Persona: for each correction or stated rule not already saved in this session, ask the user once whether to keep it as a lasting rule, then `add` after they agree. Propose an observed habit with `op=propose` only when it repeated or clearly applies across sessions, not for a one-off workaround. If something contradicts a persona entry, ask the user first.
        5. List what you wrote, one line each: pages by page ID, activities and persona entries by short code, candidates by their text (or say nothing needed recording).
        """;

    public static string Compose() => CommandSkill.Compose(Name, Description, Body);
}
