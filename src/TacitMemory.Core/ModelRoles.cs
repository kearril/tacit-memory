namespace TacitMemory.Core;

public static class ModelRoles
{
    public static IReadOnlyList<ModelRole> All { get; } = [ModelRole.Embedding, ModelRole.Reranker, ModelRole.Decision];

    public static string Name(ModelRole role) => role switch
    {
        ModelRole.Embedding => "embedding",
        ModelRole.Reranker => "reranker",
        ModelRole.Decision => "decision",
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };

    internal static bool Configured(ModelsConfig models, ModelRole role) => role switch
    {
        ModelRole.Embedding => models.Embedding is not null,
        ModelRole.Reranker => models.Reranker is not null,
        ModelRole.Decision => models.Decision is not null,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };

    internal static IReadOnlyList<ModelRole> Unconfigured(ModelsConfig models) =>
        All.Where(role => !Configured(models, role)).ToList();
}
