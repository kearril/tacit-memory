namespace TacitMemory.Core.Configuration;

internal static class SecretVariables
{
    public const string EmbeddingApiKey = "TACIT_EMBEDDING_API_KEY";

    public const string RerankerApiKey = "TACIT_RERANKER_API_KEY";

    public const string DecisionApiKey = "TACIT_DECISION_API_KEY";

    public const string WebDavPassword = "TACIT_WEBDAV_PASSWORD";

    public static readonly IReadOnlyList<string> All = [EmbeddingApiKey, RerankerApiKey, DecisionApiKey, WebDavPassword];
}
