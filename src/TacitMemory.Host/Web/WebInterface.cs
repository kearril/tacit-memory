using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using TacitMemory.Core;
using TacitMemory.Host.Localization;

namespace TacitMemory.Host.Web;

internal static class WebInterface
{
    private const string Prefix = "/ui";
    private const string EntryFile = "index.html";
    private const string HashedFolder = "assets";
    private const string NoStore = "no-store";
    private const string NoCache = "no-cache";
    private const string LongLived = "public, max-age=31536000, immutable";

    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    public static void Map(WebApplication app, MemoryService service, string webRoot)
    {
        var root = Path.GetFullPath(webRoot).TrimEnd(Path.DirectorySeparatorChar);
        app.Use(async (context, next) =>
        {
            if (context.Request.Method is not ("GET" or "HEAD"))
            {
                await next(context);
                return;
            }

            var path = context.Request.Path.Value ?? "";
            if (path == "/")
            {
                context.Response.Redirect(Prefix + "/");
                return;
            }
            if (!path.Equals(Prefix, StringComparison.OrdinalIgnoreCase) && !path.StartsWith(Prefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                await next(context);
                return;
            }

            if (!File.Exists(Path.Combine(root, EntryFile)))
            {
                await Results.Text(HostMessages.WebNotBuilt.In(service.Language), "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound)
                    .ExecuteAsync(context);
                return;
            }

            var segments = path.Length == Prefix.Length
                ? Array.Empty<string>()
                : path[(Prefix.Length + 1)..].Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (!segments.All(IsPlainSegment))
            {
                await NotFound(context);
                return;
            }

            var file = segments.Length == 0 ? null : FileWithin(root, segments);
            if (file is not null)
            {
                await Serve(context, file, CacheControlFor(root, file, segments));
                return;
            }
            // Missing paths with a file extension return 404 so a missing script/asset is not answered with index.html.
            if (segments.Length > 0 && Path.HasExtension(segments[^1]))
            {
                await NotFound(context);
                return;
            }
            await Serve(context, Path.Combine(root, EntryFile), NoStore);
        });
    }

    private static bool IsPlainSegment(string segment) =>
        segment is not ("." or "..") && !segment.Contains('\\') && !segment.Contains('/') && !segment.Contains(':') && !segment.Contains('\0');

    private static string? FileWithin(string root, string[] segments)
    {
        var full = Path.GetFullPath(Path.Combine([root, .. segments]));
        // The separator in the check stops a sibling directory that starts with the same name from passing.
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return null;
        return File.Exists(full) ? full : null;
    }

    private static string CacheControlFor(string root, string file, string[] segments)
    {
        if (string.Equals(file, Path.Combine(root, EntryFile), StringComparison.OrdinalIgnoreCase))
            return NoStore;
        return segments.Length > 1 && string.Equals(segments[0], HashedFolder, StringComparison.OrdinalIgnoreCase) ? LongLived : NoCache;
    }

    private static Task Serve(HttpContext context, string file, string cacheControl)
    {
        context.Response.Headers.CacheControl = cacheControl;
        var contentType = ContentTypes.TryGetContentType(file, out var type) ? type : "application/octet-stream";
        return Results.File(file, contentType).ExecuteAsync(context);
    }

    private static Task NotFound(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    }
}
