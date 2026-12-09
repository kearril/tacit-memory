using System.Text.Json.Serialization;
using TacitMemory.Core;
using TacitMemory.Core.Service;
using TacitMemory.Core.Settings;
using TacitMemory.Core.Transcripts;
using TacitMemory.Core.Writing;

namespace TacitMemory.Host.Api;

// Source-generated contracts of the v2 API (no reflection under trimming); the CLI reads its replies with them too.
[JsonSerializable(typeof(ApiFailure))]
[JsonSerializable(typeof(TacitStatus))]
[JsonSerializable(typeof(ProbeReply))]
[JsonSerializable(typeof(ModelDraft))]
[JsonSerializable(typeof(ReindexReply))]
[JsonSerializable(typeof(SyncBody))]
[JsonSerializable(typeof(SyncReply))]
[JsonSerializable(typeof(ScanBody))]
[JsonSerializable(typeof(TranscriptScan))]
[JsonSerializable(typeof(LatestRelease))]
[JsonSerializable(typeof(ServiceLogDays))]
[JsonSerializable(typeof(ServiceLogDay))]
[JsonSerializable(typeof(SettingsDocument))]
[JsonSerializable(typeof(SettingsBody))]
[JsonSerializable(typeof(SettingsSaved))]
[JsonSerializable(typeof(RestartReply))]
[JsonSerializable(typeof(SearchBody))]
[JsonSerializable(typeof(SearchReply))]
[JsonSerializable(typeof(PersonaReply))]
[JsonSerializable(typeof(DomainsReply))]
[JsonSerializable(typeof(DomainRules))]
[JsonSerializable(typeof(RuleBody))]
[JsonSerializable(typeof(CandidatesReply))]
[JsonSerializable(typeof(NumbersBody))]
[JsonSerializable(typeof(WorkstreamsReply))]
[JsonSerializable(typeof(WorkstreamDocument))]
[JsonSerializable(typeof(SectionBody))]
[JsonSerializable(typeof(LogBody))]
[JsonSerializable(typeof(StatusBody))]
[JsonSerializable(typeof(PagesReply))]
[JsonSerializable(typeof(PageDocument))]
[JsonSerializable(typeof(PageBody))]
[JsonSerializable(typeof(HistoryReply))]
[JsonSerializable(typeof(CorroborateBody))]
[JsonSerializable(typeof(RawSessionsReply))]
[JsonSerializable(typeof(RawLines))]
[JsonSerializable(typeof(WriteResult))]
[JsonSerializable(typeof(ActivityDays))]
[JsonSerializable(typeof(ActivityDay))]
// Query parameters: the OpenAPI document reads their schemas from this context too, and a trimmed release has no other.
[JsonSerializable(typeof(bool?))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(string))]
internal sealed partial class ApiJson : JsonSerializerContext;
