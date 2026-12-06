using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TacitMemory.Core.Backup;
using TacitMemory.Core.ClientRecords;
using TacitMemory.Core.Clients;
using TacitMemory.Core.Consolidation;
using TacitMemory.Core.Models;

namespace TacitMemory.Core;

// Source-generated JSON contracts for Core so serialization never relies on reflection under trimming.
[JsonSerializable(typeof(AccessControl.StoredState))]
[JsonSerializable(typeof(BackupManifest))]
[JsonSerializable(typeof(CloudBackupRecord))]
[JsonSerializable(typeof(SyncRecord))]
[JsonSerializable(typeof(List<Sync.JournalEntry>))]
[JsonSerializable(typeof(ClientRecordStore.ClientRecordFile))]
[JsonSerializable(typeof(BindingStore.BindingsFile))]
[JsonSerializable(typeof(JudgmentPool.CacheKeyContent))]
[JsonSerializable(typeof(Dictionary<string, double>))]
[JsonSerializable(typeof(Dictionary<string, Transcripts.TranscriptMark>))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(EmbeddingModel.Request), TypeInfoPropertyName = "EmbeddingRequest")]
[JsonSerializable(typeof(EmbeddingModel.Response), TypeInfoPropertyName = "EmbeddingResponse")]
[JsonSerializable(typeof(RerankerModel.Request), TypeInfoPropertyName = "RerankerRequest")]
[JsonSerializable(typeof(RerankerModel.Response), TypeInfoPropertyName = "RerankerResponse")]
[JsonSerializable(typeof(RerankerModel.CloudflareRequest))]
[JsonSerializable(typeof(CloudflareEnvelope<RerankerModel.CloudflareResult>))]
[JsonSerializable(typeof(CloudflareEnvelope<JsonObject>))]
[JsonSerializable(typeof(JsonObject))]
internal sealed partial class CoreJson : JsonSerializerContext;

public static class JsonContracts
{
    public static JsonTypeInfo<T> For<T>(this JsonSerializerOptions options) => (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
}
