namespace TacitMemory.Core.Models;

internal static class ProbeInputs
{
    public const string Sentence = "This is a connection check for the embedding model.";

    public const string RerankQuery = "How do I reset my password?";

    public static readonly IReadOnlyList<string> RerankDocuments =
    [
        "Reset your password from the account settings page.",
        "The office kitchen is cleaned every Friday.",
    ];

    public const string DecisionState = "Statement: the sky is blue on a clear day.";

    public const string DecisionInstructions = "Choose the option that says whether the statement is true.";

    public static readonly IReadOnlyDictionary<string, string> DecisionOptions = new Dictionary<string, string>
    {
        ["yes"] = "The statement is true.",
        ["no"] = "The statement is false.",
    };
}
