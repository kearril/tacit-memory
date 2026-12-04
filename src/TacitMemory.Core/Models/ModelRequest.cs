using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace TacitMemory.Core.Models;

internal static class ModelRequest
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { TypeInfoResolver = CoreJson.Default };

    public static HttpRequestMessage Post<T>(ModelConfig config, T body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, config.Url) { Content = JsonContent.Create(body, Json.For<T>()) };
        if (config.ApiKey is { } key)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Value);
        return request;
    }
}
