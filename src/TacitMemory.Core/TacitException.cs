namespace TacitMemory.Core;

internal enum TacitError
{
    MemoryDirectoryNotEmpty,

    ConflictsWithConfig,

    NotInitialized,

    ConfigInvalid,

    MarkersBroken,

    FileNotUtf8,

    GitFailed,

    RequestInvalid,

    FileSystemFailed,

    InternalFailure,

    ConfigChanged,

    LogDateNotFound,

    MemoryNotFound,

    ApiOriginRefused,

    ApiHostRefused,

    ApiContentTypeRefused,

    ApiSourceRefused,

    SettingNotEditable,

    ModelsNotConfigured,

    UpdateCheckUnreachable,

    UpdateCheckRefused,

    UpdateCheckUnrecognized,
}

internal sealed class TacitException(TacitError error, string message, Exception? inner = null) : Exception(message, inner)
{
    public TacitError Error { get; } = error;
}
