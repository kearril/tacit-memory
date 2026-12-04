namespace TacitMemory.Core.Clients;

internal static class SharedPaths
{
    public static IReadOnlyList<BindingRecord> ContextFileUsers(IEnumerable<BindingRecord> bindings, string client, string contextFile) =>
        bindings.Where(binding => binding.Client != client && BindingPath.Same(binding.ContextFile, contextFile)).ToList();

    public static IReadOnlyList<BindingRecord> SkillsFolderUsers(IEnumerable<BindingRecord> bindings, string client, string skillsFolder) =>
        bindings.Where(binding => binding.Client != client && BindingPath.Same(binding.SkillsFolder, skillsFolder)).ToList();

    public static IReadOnlyList<string> SharedWith(IEnumerable<BindingRecord> bindings, BindingRecord binding) =>
        bindings
            .Where(other => other.Client != binding.Client
                && (BindingPath.Same(other.ContextFile, binding.ContextFile) || BindingPath.Same(other.SkillsFolder, binding.SkillsFolder)))
            .Select(other => other.Client)
            .ToList();

    public static string Names(IEnumerable<BindingRecord> users) => string.Join(", ", users.Select(user => user.Client));
}
