namespace TacitMemory.Core;

public enum TacitError
{
    MemoryDirectoryNotEmpty,

    ConflictsWithConfig,

    RemoteEmpty,

    RemoteMoved,

    NotInitialized,

    ConfigInvalid,

    PromptInvalid,

    NoBuiltInText,

    MarkersBroken,

    FileNotUtf8,

    BindingsInvalid,

    SkillLinkRefused,

    ClientNameInvalid,

    BindingConflict,

    BindingNotFound,

    FolderIsAFile,

    GitFailed,

    BackupExists,

    RequestInvalid,

    CloudBackupNotConfigured,

    CloudBackupFailed,

    FileSystemFailed,

    InternalFailure,

    RestoreInvalid,

    RestoreFailed,

    ConfigRejected,

    ConfigChanged,

    ReloadFailed,

    PromptUnknown,

    PromptRejected,

    PromptChanged,

    LogDateNotFound,

    MemoryNotFound,

    ApiOriginRefused,

    ApiHostRefused,

    ApiContentTypeRefused,

    ApiUnauthorized,

    McpRemoteRefused,

    RemotePathRefused,

    PasswordTooShort,

    PasswordWrong,

    LoginLimited,

    PasswordClearRefused,

    PasswordClearRemoteRefused,

    UpdateCheckUnreachable,

    UpdateCheckRefused,

    UpdateCheckUnrecognized,
}

public sealed class TacitException(TacitError error, string message, Exception? inner = null) : Exception(message, inner)
{
    public TacitError Error { get; } = error;

    public int? RetryAfterSeconds { get; init; }

    public IReadOnlyList<ConfigProblem>? Problems { get; init; }
}
