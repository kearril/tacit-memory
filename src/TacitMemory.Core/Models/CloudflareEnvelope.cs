using System.Text.Json.Serialization;

namespace TacitMemory.Core.Models;

internal sealed record CloudflareEnvelope<T>(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("result")] T? Result) where T : class
{
    public T? Answer => Success ? Result : null;
}
