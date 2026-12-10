using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi;
using TacitMemory.Core;
using TacitMemory.Core.Documents;
using TacitMemory.Core.Logging;
using TacitMemory.Core.Models;
using TacitMemory.Core.Search;
using TacitMemory.Core.Service;
using TacitMemory.Core.Settings;
using TacitMemory.Core.Sync;
using TacitMemory.Core.Transcripts;
using TacitMemory.Core.Updates;
using TacitMemory.Core.Writing;

namespace TacitMemory.Host.Api;

internal sealed record SearchBody(string Query, SearchScope Scope = SearchScope.All, string? Tag = null, string? Type = null, int? Limit = null);

internal sealed record SearchHit(
    string Label, string Source, string Layer, int? LineFrom, int? LineTo, string Text, string? Title, string? Type, DateOnly? Verified,
    bool Deprecated, IReadOnlyList<string> ReplacedBy, IReadOnlyList<string> Links, double? Probability);

internal sealed record SearchReply(IReadOnlyList<SearchHit> Items, IReadOnlyList<string> Notes, string Text);

internal sealed record PageBody(
    string? Slug = null, string? Title = null, string? Type = null, string? Body = null, IReadOnlyList<string>? Tags = null,
    IReadOnlyList<string>? Sources = null, string? Section = null, bool Append = false, bool Force = false, bool ConfirmNoSecret = false);

internal sealed record CorroborateBody(IReadOnlyList<string>? Sources = null, bool ConfirmNoSecret = false);

internal sealed record SectionBody(string Section, string Body, string? Summary = null, bool ConfirmNoSecret = false);

internal sealed record LogBody(string Body, bool ConfirmNoSecret = false);

internal sealed record StatusBody(string Status, string? Summary = null);

internal sealed record RuleBody(
    string Section, string Body, string? Domain = null, string? Trigger = null, string? When = null, bool Confirmed = false, bool Force = false,
    bool ConfirmNoSecret = false);

/// <summary>Candidates by 1-based number; <see cref="Expected"/>, when sent, holds the text each number showed, and the review is refused if one changed.</summary>
internal sealed record NumbersBody(IReadOnlyList<int> Numbers, IReadOnlyList<string>? Expected = null);

internal sealed record SyncBody(SyncTarget Repo = SyncTarget.All);

internal sealed record ScanBody(bool DryRun = false, bool Force = false);

internal sealed record SettingsBody(string Hash, SettingsChanges Changes);

internal sealed record RestartReply(string Message);

internal sealed record PagesReply(IReadOnlyList<PageItem> Pages);

internal sealed record HistoryReply(string Slug, string Text);

internal sealed record WorkstreamsReply(IReadOnlyList<WorkstreamItem> Workstreams);

internal sealed record PersonaReply(string Text);

internal sealed record DomainsReply(IReadOnlyList<DomainItem> Domains);

internal sealed record CandidatesReply(IReadOnlyList<CandidateItem> Candidates);

internal sealed record RawSessionsReply(IReadOnlyList<RawItem> Sessions);

internal sealed record SyncReply(IReadOnlyList<RepoStatus> Repos);

internal sealed record ReindexReply(int Pages, int Transcripts);

internal sealed record ProbeReply(IReadOnlyList<ProbeResult> Results);

internal sealed record ApiFailure([property: JsonConverter(typeof(JsonStringEnumConverter<TacitError>))] TacitError Error, string Message);

/// <summary>
/// The v2 HTTP API under /api, for the CLI and the web interface. No login: a request from another device on a private
/// network is served, but every request must come from the service's own origin, name a host that belongs to this
/// machine (DNS rebinding), and send JSON when it writes.
/// </summary>
internal static class TacitApi
{
    private const string Prefix = "/api";

    // Port is not checked: only the hostname matters for DNS rebinding defense.
    private static readonly Regex LoopbackHost = new(@"^(?:127\.0\.0\.1|localhost|\[::1\])(?::\d{1,5})?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static JsonSerializerOptions Json { get; } = CreateJson();

    public static void ApplyJson(JsonSerializerOptions options)
    {
        options.TypeInfoResolverChain.Insert(0, ApiJson.Default);
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.NumberHandling = JsonNumberHandling.Strict;
        // A body without a required field, or with null where the contract has none, is a bad request, not a null.
        options.RespectRequiredConstructorParameters = true;
        options.RespectNullableAnnotations = true;
    }

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        ApplyJson(options);
        options.TypeInfoResolver = ApiJson.Default;
        return options;
    }

    public static void AddOpenApi(IServiceCollection services)
    {
        services.ConfigureHttpJsonOptions(options => ApplyJson(options.SerializerOptions));
        services.AddOpenApi(options =>
        {
            // The frontend's type generator reads OpenAPI 3.0 and 3.1 only.
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "TacitMemory API";
                // A relative server keeps the snapshot the same on every port the service runs on.
                document.Servers = [new OpenApiServer { Url = "/" }];
                // The generator writes null into a shared enum's values when it first meets the enum as nullable.
                foreach (var schema in document.Components?.Schemas?.Values.OfType<OpenApiSchema>() ?? [])
                {
                    if (schema.Enum is { } values)
                        schema.Enum = [.. values.Where(value => value is not null && value.GetValueKind() != JsonValueKind.Null)];
                }
                return Task.CompletedTask;
            });
        });
    }

    public static void Map(
        WebApplication app, TacitService service, TacitOptions options, ReleaseCheck releases, Func<IPAddress?, bool> isLocal, HostNames names,
        Action? restart, ILogger logger)
    {
        app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments(Prefix, StringComparison.OrdinalIgnoreCase))
            {
                await next(context);
                return;
            }

            if (Refusal(context, isLocal(context.Connection.RemoteIpAddress), names) is { } refusal)
            {
                await Reply(new ApiFailure(refusal.Error, refusal.Message), refusal.Status).ExecuteAsync(context);
                return;
            }

            try
            {
                await next(context);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                var failure = e switch
                {
                    TacitException refused => new ApiFailure(refused.Error, refused.Message),
                    IOException or UnauthorizedAccessException => new ApiFailure(TacitError.FileSystemFailed, e.Message),
                    _ => new ApiFailure(TacitError.InternalFailure, "The service failed; see its log."),
                };
                if (failure.Error == TacitError.InternalFailure)
                    logger.LogError(e, "{Method} {Path} failed", context.Request.Method, context.Request.Path);
                await Reply(failure, StatusOf(failure.Error)).ExecuteAsync(context);
            }
        });

        var api = app.MapGroup(Prefix).WithTags("tacit");
        var reads = service.Reads;
        var writes = service.Writes;

        api.MapGet("/status", () => Reply(service.Status())).Produces<TacitStatus>().Errors();
        // With no body, the models config.yaml holds; with a draft of one model, that model as the settings page has it.
        api.MapPost("/probe", async Task<IResult> (HttpContext context) =>
        {
            var hasBody = context.Request.ContentLength > 0 || context.Request.Headers.TransferEncoding.Count > 0;
            var draft = hasBody ? await Body<ModelDraft>(context) : null;
            var settings = draft is null ? SettingsLoader.Load(options) : SettingsEditor.WithDraft(options, draft);
            return Reply(new ProbeReply(await ModelProbe.RunAsync(settings, draft?.Role, options.Time, context.RequestAborted)));
        }).Accepts<ModelDraft>(isOptional: true, "application/json").Produces<ProbeReply>()
            .Errors(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict, StatusCodes.Status415UnsupportedMediaType);
        api.MapPost("/reindex", () =>
        {
            var (pages, transcripts) = service.Reindex();
            return Reply(new ReindexReply(pages, transcripts));
        }).Produces<ReindexReply>().Errors(StatusCodes.Status415UnsupportedMediaType);
        api.MapPost("/sync", async Task<IResult> (HttpContext context) =>
        {
            var body = await Body<SyncBody>(context);
            return Reply(new SyncReply(await service.SyncAsync(body.Repo, context.RequestAborted)));
        }).Accepts<SyncBody>("application/json").Produces<SyncReply>().Errors(StatusCodes.Status400BadRequest, StatusCodes.Status415UnsupportedMediaType);
        api.MapPost("/raw/scan", async Task<IResult> (HttpContext context) =>
        {
            var body = await Body<ScanBody>(context);
            return Reply(await service.ScanAsync(body.DryRun, context.RequestAborted, body.Force));
        }).Accepts<ScanBody>("application/json").Produces<TranscriptScan>().Errors(StatusCodes.Status400BadRequest, StatusCodes.Status415UnsupportedMediaType);
        api.MapGet("/update-check", async (bool? refresh, HttpContext context) =>
            Reply(await releases.LatestAsync(refresh ?? false, context.RequestAborted)))
            .Produces<LatestRelease>().Errors(StatusCodes.Status502BadGateway);
        api.MapGet("/logs", () => Reply(new ServiceLogDays(Today(options), ServiceLogReader.Days(options.TacitHome))))
            .Produces<ServiceLogDays>().Errors();
        api.MapGet("/logs/{date}", (string date, int? after) =>
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                throw new TacitException(TacitError.RequestInvalid, $"\"{date}\" is not a date (YYYY-MM-DD).");
            var today = Today(options);
            var entries = ServiceLogReader.Read(options.TacitHome, day)
                ?? (day == today ? [] : throw new TacitException(TacitError.LogDateNotFound, $"There is no log for {date}."));
            return Reply(new ServiceLogDay(day, today, [.. entries.Skip(Math.Max(0, after ?? 0))], entries.Count));
        }).Produces<ServiceLogDay>().Errors(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);
        api.MapGet("/settings", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Reply(SettingsEditor.Read(options, service.RestartNeeded()));
        }).Produces<SettingsDocument>().Errors(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);
        api.MapPut("/settings", async Task<IResult> (HttpContext context) =>
        {
            var body = await Body<SettingsBody>(context);
            return Reply(new SettingsSaved(SettingsEditor.Save(options, body.Hash, body.Changes), service.RestartNeeded()));
        }).Accepts<SettingsBody>("application/json").Produces<SettingsSaved>()
            .Errors(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict, StatusCodes.Status415UnsupportedMediaType);
        api.MapPost("/restart", (HttpContext context) =>
        {
            if (restart is null)
                throw new TacitException(TacitError.RequestInvalid, "This service cannot restart itself.");
            // An earlier failure no longer stands: whoever waits on this restart reads its own outcome from the status.
            service.RestartProblem = null;
            // After the answer has gone out: the restart stops the listener this request came in on.
            context.Response.OnCompleted(() =>
            {
                restart();
                return Task.CompletedTask;
            });
            return Reply(new RestartReply("Restarting with the saved settings."), StatusCodes.Status202Accepted);
        }).Produces<RestartReply>(StatusCodes.Status202Accepted).Errors(StatusCodes.Status400BadRequest, StatusCodes.Status415UnsupportedMediaType);

        api.MapPost("/search", async Task<IResult> (HttpContext context) =>
        {
            var body = await Body<SearchBody>(context);
            var query = new MemoryQuery(body.Query, body.Scope, body.Tag, body.Type, body.Limit ?? service.TopK);
            if (query.Problem is { } problem)
                throw new TacitException(TacitError.RequestInvalid, problem);
            service.RequireModels();
            var answer = await service.Search.SearchAsync(query, context.RequestAborted);
            return Reply(new SearchReply(answer.Items.Select(Hit).ToList(), answer.Notes, answer.Render()));
        }).Accepts<SearchBody>("application/json").Produces<SearchReply>()
            .Errors(StatusCodes.Status400BadRequest, StatusCodes.Status415UnsupportedMediaType, StatusCodes.Status503ServiceUnavailable);

        api.MapGet("/persona", () => Reply(new PersonaReply(reads.Persona() ?? throw NotFound("persona.md is missing or not valid UTF-8."))))
            .Produces<PersonaReply>().Errors(StatusCodes.Status404NotFound);
        api.MapGet("/rules", () => Reply(new DomainsReply(reads.Domains()))).Produces<DomainsReply>().Errors();
        api.MapGet("/rules/{domain}", (string domain, string? client, bool? all) =>
            Reply(reads.Rules(domain, client, all ?? false) ?? throw NotFound($"There is no domain {domain} in persona.md.")))
            .Produces<DomainRules>().Errors(StatusCodes.Status404NotFound);
        api.MapPost("/rules", async Task<IResult> (HttpContext context) =>
        {
            var body = await Body<RuleBody>(context);
            ApplyTags? tags = null;
            if (body.When is { } when && (tags = ApplyTags.Parse(when)) is null)
                throw new TacitException(TacitError.RequestInvalid, $"\"{when}\" is not a tag expression such as workstation,claude|omp.");
            var rule = new RuleInput(SectionName(body.Section), body.Domain, body.Trigger, tags, body.Body);
            return Written(await writes.AddRuleAsync(rule, body.Confirmed, body.Force, body.ConfirmNoSecret, context.RequestAborted));
        }).Accepts<RuleBody>("application/json").Writes(service);
        api.MapGet("/candidates", () => Reply(new CandidatesReply(reads.Candidates() ?? throw new TacitException(TacitError.FileNotUtf8, "candidates.md is not valid UTF-8."))))
            .Produces<CandidatesReply>().Errors(StatusCodes.Status409Conflict);
        api.MapPost("/candidates/approve", async Task<IResult> (HttpContext context) =>
        {
            var body = await Body<NumbersBody>(context);
            return Written(await writes.ApproveAsync(body.Numbers, context.RequestAborted, body.Expected));
        })
            .Accepts<NumbersBody>("application/json").Writes(service).Produces<WriteResult>(StatusCodes.Status412PreconditionFailed);
        api.MapPost("/candidates/reject", async Task<IResult> (HttpContext context) =>
        {
            var body = await Body<NumbersBody>(context);
            return Written(await writes.RejectAsync(body.Numbers, context.RequestAborted, body.Expected));
        })
            .Accepts<NumbersBody>("application/json").Writes(service).Produces<WriteResult>(StatusCodes.Status412PreconditionFailed);

        api.MapGet("/workstreams", (string? status) => Reply(new WorkstreamsReply(reads.Workstreams(status))))
            .Produces<WorkstreamsReply>().Errors();
        api.MapGet("/workstreams/{name}", (string name) => Reply(reads.Workstream(name) ?? throw NotFound($"There is no workstream {name}.")))
            .Produces<WorkstreamDocument>().Errors(StatusCodes.Status404NotFound);
        api.MapPut("/workstreams/{name}/section", async (string name, HttpContext context) =>
        {
            var body = await Body<SectionBody>(context);
            return Written(await writes.SetWorkstreamAsync(name, body.Section, body.Body, body.Summary, body.ConfirmNoSecret, context.RequestAborted));
        }).Accepts<SectionBody>("application/json").Writes(service);
        api.MapPost("/workstreams/{name}/log", async (string name, HttpContext context) =>
        {
            var body = await Body<LogBody>(context);
            return Written(await writes.LogWorkstreamAsync(name, body.Body, body.ConfirmNoSecret, context.RequestAborted));
        }).Accepts<LogBody>("application/json").Writes(service);
        api.MapPut("/workstreams/{name}/status", async (string name, HttpContext context) =>
        {
            var body = await Body<StatusBody>(context);
            return Written(await writes.SetWorkstreamStatusAsync(name, body.Status, body.Summary, context.RequestAborted));
        }).Accepts<StatusBody>("application/json").Writes(service);

        api.MapGet("/pages", (string? tag, string? type, bool? deprecated) => Reply(new PagesReply(reads.Pages(tag, type, deprecated ?? false))))
            .Produces<PagesReply>().Errors();
        api.MapPost("/pages", async Task<IResult> (HttpContext context) =>
        {
            var body = await Body<PageBody>(context);
            return Written(await writes.NewPageAsync(Input(body.Slug ?? "", body), context.RequestAborted));
        }).Accepts<PageBody>("application/json").Writes(service);
        api.MapGet("/pages/{slug}", (string slug) => Reply(reads.Page(slug) ?? throw NotFound($"There is no page {slug}.")))
            .Produces<PageDocument>().Errors(StatusCodes.Status404NotFound);
        api.MapPut("/pages/{slug}", async (string slug, HttpContext context) =>
            Written(await writes.UpdatePageAsync(Input(slug, await Body<PageBody>(context)), context.RequestAborted)))
            .Accepts<PageBody>("application/json").Writes(service);
        api.MapGet("/pages/{slug}/history", async (string slug, int? limit, HttpContext context) =>
            Reply(new HistoryReply(slug, await reads.PageHistoryAsync(slug, limit ?? 10, context.RequestAborted) ?? throw NotFound($"Page {slug} has no history."))))
            .Produces<HistoryReply>().Errors(StatusCodes.Status404NotFound);
        api.MapPost("/pages/{slug}/corroborate", async (string slug, HttpContext context) =>
        {
            var body = await Body<CorroborateBody>(context);
            return Written(await writes.CorroboratePageAsync(slug, body.Sources ?? [], body.ConfirmNoSecret, context.RequestAborted));
        }).Accepts<CorroborateBody>("application/json").Writes(service);
        api.MapPost("/pages/{slug}/supersede", async (string slug, HttpContext context) =>
        {
            var body = await Body<PageBody>(context);
            return Written(await writes.SupersedePageAsync(Input(body.Slug ?? "", body), slug, context.RequestAborted));
        }).Accepts<PageBody>("application/json").Writes(service);

        api.MapGet("/raw", (string? machine, string? client, string? month, int? limit) =>
        {
            if (limit is <= 0)
                throw new TacitException(TacitError.RequestInvalid, "The limit must be at least 1.");
            return Reply(new RawSessionsReply(reads.RawSessions(machine, client, month, limit)));
        }).Produces<RawSessionsReply>().Errors(StatusCodes.Status400BadRequest);
        api.MapGet("/raw/lines", (string id, int? from, int? limit) => Reply(reads.Raw(id, from, limit) ?? throw NotFound($"There is no transcript {id}.")))
            .Produces<RawLines>().Errors(StatusCodes.Status404NotFound);

        api.MapGet("/activity/days", (string from, string to, string? zone) =>
            Reply(service.Activity.Days(Date(from), Date(to), Zone(zone, options))))
            .Produces<ActivityDays>().Errors(StatusCodes.Status400BadRequest)
            .WithDescription($"Sessions per local day from `from` to `to`, both included. A range covers 1 to {ActivityReads.MaxDays} days; a longer or reversed one is refused with 400.");
        api.MapGet("/activity/{date}", async (string date, string? zone, HttpContext context) =>
            Reply(await service.Activity.DayAsync(Date(date), Zone(zone, options), context.RequestAborted)))
            .Produces<ActivityDay>().Errors(StatusCodes.Status400BadRequest);

        app.MapOpenApi(Prefix + "/openapi.json");
    }

    // The section names of the CLI, or the names persona.md uses.
    private static string SectionName(string section) => section.Trim().ToLowerInvariant() switch
    {
        "about" => PersonaText.AboutMe,
        _ => section,
    };

    private static PageInput Input(string slug, PageBody body) => new(
        slug, body.Title, body.Type, body.Body, body.Tags, body.Sources, body.Section, body.Append, body.Force, body.ConfirmNoSecret);

    private static SearchHit Hit(SearchItem item) => new(
        item.Label, item.Chunk.Source, item.Page is null ? Layers.Raw : Layers.Page, item.Chunk.LineFrom, item.Chunk.LineTo, item.Chunk.Text,
        item.Page?.Title ?? item.RawTitle, item.Page?.Type, item.Page?.Verified, item.Page?.Deprecated ?? false, item.ReplacedBy, item.Links, item.Probability);

    private static DateOnly Date(string text) =>
        // The first and last years are left out: reading a day needs days on both sides of it, in any time zone.
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year is > 1 and < 9999
            ? day
            : throw new TacitException(TacitError.RequestInvalid, $"\"{text}\" is not a date (YYYY-MM-DD).");

    // The browser's time zone, as an IANA name such as Asia/Shanghai; the service's own when the request names none.
    private static TimeZoneInfo Zone(string? zone, TacitOptions options)
    {
        if (zone is null)
            return options.Time.LocalTimeZone;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(zone);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new TacitException(TacitError.RequestInvalid, $"\"{zone}\" is not a time zone (an IANA name such as Asia/Shanghai).");
        }
    }

    private static DateOnly Today(TacitOptions options) => DateOnly.FromDateTime(options.Time.GetLocalNow().DateTime);

    private static TacitException NotFound(string message) => new(TacitError.MemoryNotFound, message);

    /// <summary>
    /// A write answers with its result: 200 written, 422 refused, 409 blocked as a likely duplicate, 412 when a review's
    /// candidates moved since they were read, 503 when the decision model is down.
    /// </summary>
    private static IResult Written(WriteResult result) => Reply(result, result.Status switch
    {
        WriteStatus.Written => StatusCodes.Status200OK,
        WriteStatus.Blocked => StatusCodes.Status409Conflict,
        WriteStatus.DecisionDown => StatusCodes.Status503ServiceUnavailable,
        WriteStatus.Stale => StatusCodes.Status412PreconditionFailed,
        _ => StatusCodes.Status422UnprocessableEntity,
    });

    // A write goes through the same gate as a search: memory is not written without both models.
    private static RouteHandlerBuilder Writes(this RouteHandlerBuilder builder, TacitService service) =>
        builder.AddEndpointFilter((context, next) =>
            {
                service.RequireModels();
                return next(context);
            })
            .Produces<WriteResult>()
            .Produces<WriteResult>(StatusCodes.Status409Conflict)
            .Produces<WriteResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<WriteResult>(StatusCodes.Status503ServiceUnavailable)
            .Errors(StatusCodes.Status400BadRequest, StatusCodes.Status415UnsupportedMediaType, StatusCodes.Status503ServiceUnavailable);

    private static RouteHandlerBuilder Errors(this RouteHandlerBuilder builder, params int[] statuses)
    {
        foreach (var status in statuses.Append(StatusCodes.Status403Forbidden).Append(StatusCodes.Status500InternalServerError))
            builder.Produces<ApiFailure>(status);
        return builder;
    }

    internal static IResult Reply<T>(T value, int statusCode = StatusCodes.Status200OK) =>
        Results.Text(JsonSerializer.Serialize(value, Json.For<T>()), "application/json; charset=utf-8", statusCode: statusCode);

    private static async Task<T> Body<T>(HttpContext context) where T : class
    {
        try
        {
            return await JsonSerializer.DeserializeAsync(context.Request.Body, Json.For<T>(), context.RequestAborted) ?? throw new JsonException();
        }
        catch (JsonException e)
        {
            var field = e.Path?.TrimStart('$').TrimStart('.');
            throw new TacitException(TacitError.RequestInvalid, string.IsNullOrEmpty(field) ? "The request body is not valid JSON for this call." : $"The request body's {field} is not valid.");
        }
    }

    internal static (TacitError Error, string Message, int Status)? Refusal(HttpContext context, bool local, HostNames names)
    {
        if (context.Request.Headers.TryGetValue("Origin", out var origin)
            && !string.Equals(origin.ToString(), $"{context.Request.Scheme}://{context.Request.Headers.Host}", StringComparison.OrdinalIgnoreCase))
            return (TacitError.ApiOriginRefused, "Requests from another origin are refused.", StatusCodes.Status403Forbidden);
        var host = context.Request.Headers.Host.ToString();
        if (local && !LoopbackHost.IsMatch(host))
            return (TacitError.ApiHostRefused, "A local request must name 127.0.0.1, localhost or [::1] as its host.", StatusCodes.Status403Forbidden);
        if (!local && !names.Allows(HostName(host), context.Connection.LocalIpAddress))
            return (TacitError.ApiHostRefused,
                "A request from another device must name this machine: its IP address, its name (with .local or a .ts.net name after it), or an entry in server.allowedHosts.",
                StatusCodes.Status403Forbidden);
        var method = context.Request.Method;
        if ((HttpMethods.IsPost(method) || HttpMethods.IsPut(method))
            && context.Request.ContentType?.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase) != true)
            return (TacitError.ApiContentTypeRefused, "Writes must send application/json.", StatusCodes.Status415UnsupportedMediaType);
        return null;
    }

    // The Host header without its port; an IPv6 literal without its brackets.
    private static string HostName(string host) =>
        !host.StartsWith('[') ? host.Split(':')[0]
            : host.IndexOf(']', StringComparison.Ordinal) is > 0 and var end ? host[1..end] : "";

    private static int StatusOf(TacitError error) => error switch
    {
        TacitError.GitFailed or TacitError.FileSystemFailed or TacitError.InternalFailure => StatusCodes.Status500InternalServerError,
        TacitError.RequestInvalid or TacitError.ConfigInvalid => StatusCodes.Status400BadRequest,
        TacitError.ApiSourceRefused or TacitError.SettingNotEditable => StatusCodes.Status403Forbidden,
        TacitError.ModelsNotConfigured => StatusCodes.Status503ServiceUnavailable,
        TacitError.LogDateNotFound or TacitError.MemoryNotFound => StatusCodes.Status404NotFound,
        TacitError.UpdateCheckUnreachable or TacitError.UpdateCheckRefused or TacitError.UpdateCheckUnrecognized => StatusCodes.Status502BadGateway,
        _ => StatusCodes.Status409Conflict,
    };
}
