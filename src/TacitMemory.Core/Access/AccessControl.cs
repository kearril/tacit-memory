using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;

namespace TacitMemory.Core;

public sealed record SessionGrant(string Value, DateTimeOffset Expires);

public sealed class AccessControl
{
    internal const int MinimumLength = 8;

    internal static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(30);

    internal const int FailuresAllowed = 5;

    internal static readonly TimeSpan LoginPause = TimeSpan.FromSeconds(60);

    internal const int MaximumTrackedAddresses = 1024;

    internal const string FileName = "access.json";

    private const int Iterations = 600_000;
    private const int MinimumIterations = 100_000;
    private const int MaximumIterations = 10_000_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    private const int KeyBytes = 32;

    private readonly TacitOptions _options;
    private readonly TacitConfig _config;
    private readonly ServiceLog _log;
    private readonly string _path;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Failures> _failures = [];

    internal AccessControl(TacitOptions options, TacitConfig config, ILogger logger)
    {
        _options = options;
        _config = config;
        _log = new ServiceLog(logger, config.Language);
        _path = Path.Combine(options.TacitHome, FileName);
        if (File.Exists(_path) && ReadState() is null)
            _log.Record(LogLevel.Warning, AccessMessages.StateDamaged, _path);
    }

    internal int TrackedAddresses
    {
        get
        {
            lock (_gate)
                return _failures.Count;
        }
    }

    public bool PasswordSet => ReadState() is not null;

    public SessionGrant Login(string password, IPAddress? peer)
    {
        var address = Address(peer);
        Reserve(address);
        var state = ReadState();
        if (state is null || !Matches(password, state))
            throw WrongPassword();
        Forget(address);
        return Issue(state);
    }

    public SessionGrant SetPassword(string password, string? current, bool local, IPAddress? peer)
    {
        if (!local)
        {
            var address = Address(peer);
            Reserve(address);
            var existing = ReadState();
            if (existing is null || current is null || !Matches(current, existing))
                throw WrongPassword();
            Forget(address);
        }
        if (password.EnumerateRunes().Count() < MinimumLength)
            throw new TacitException(TacitError.PasswordTooShort, AccessMessages.PasswordTooShort.In(_config.Language));

        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var state = new State(Hash(password, salt, Iterations), salt, Iterations, RandomNumberGenerator.GetBytes(KeyBytes));
        lock (_gate)
            Write(state);
        return Issue(state);
    }

    public void ClearPassword(bool local)
    {
        lock (_gate)
        {
            if (!local)
                throw new TacitException(TacitError.PasswordClearRemoteRefused, AccessMessages.PasswordClearRemoteRefused.In(_config.Language));
            if (_config.ExtraAddress is { } extra)
                throw new TacitException(
                    TacitError.PasswordClearRefused,
                    AccessMessages.PasswordClearRefused.Format(_config.Language, extra));
            if (File.Exists(_path))
                File.Delete(_path);
        }
    }

    public bool IsSession(string? value)
    {
        if (string.IsNullOrEmpty(value) || ReadState() is not { } state)
            return false;
        var dot = value.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || dot == value.Length - 1)
            return false;
        if (!long.TryParse(value.AsSpan(0, dot), NumberStyles.None, CultureInfo.InvariantCulture, out var expiry))
            return false;
        if (!TryFromHex(value[(dot + 1)..], out var signature))
            return false;
        var expected = Sign(state, expiry);
        if (!CryptographicOperations.FixedTimeEquals(signature, expected))
            return false;
        return _options.Time.GetUtcNow() < DateTimeOffset.FromUnixTimeSeconds(expiry);
    }

    private SessionGrant Issue(State state)
    {
        var expires = DateTimeOffset.FromUnixTimeSeconds((_options.Time.GetUtcNow() + SessionLifetime).ToUnixTimeSeconds());
        var expiry = expires.ToUnixTimeSeconds();
        return new SessionGrant($"{expiry.ToString(CultureInfo.InvariantCulture)}.{Convert.ToHexString(Sign(state, expiry))}", expires);
    }

    // Count under the lock before verifying so concurrent attempts cannot all bypass the failure limit.
    private void Reserve(string address)
    {
        lock (_gate)
        {
            var now = _options.Time.GetUtcNow();
            Prune(now);
            if (_failures.TryGetValue(address, out var paused) && paused.PausedUntil is { } until)
                throw LoginLimited(until - now);

            var count = (_failures.TryGetValue(address, out var counted) ? counted.Count : 0) + 1;
            _failures[address] = count >= FailuresAllowed
                ? new Failures(0, now, now + LoginPause)
                : new Failures(count, now, null);
            Prune(now);
        }
    }

    private void Forget(string address)
    {
        lock (_gate)
        {
            Prune(_options.Time.GetUtcNow());
            _failures.Remove(address);
        }
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var (address, failures) in _failures.ToArray())
        {
            var expired = failures.PausedUntil is { } until ? now >= until : now - failures.LastFailure >= LoginPause;
            if (expired)
                _failures.Remove(address);
        }
        while (_failures.Count > MaximumTrackedAddresses)
            _failures.Remove(_failures.MinBy(entry => entry.Value.LastFailure).Key);
    }

    private TacitException WrongPassword() =>
        new(TacitError.PasswordWrong, AccessMessages.PasswordWrong.In(_config.Language));

    private TacitException LoginLimited(TimeSpan remaining)
    {
        var seconds = (int)Math.Ceiling(remaining.TotalSeconds);
        return new TacitException(TacitError.LoginLimited, AccessMessages.LoginLimited.Format(_config.Language, seconds)) { RetryAfterSeconds = seconds };
    }

    private static bool Matches(string password, State state) =>
        CryptographicOperations.FixedTimeEquals(Hash(password, state.Salt, state.Iterations), state.Hash);

    private static byte[] Hash(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, HashBytes);

    private static byte[] Sign(State state, long expiry) =>
        HMACSHA256.HashData(state.Key, Encoding.UTF8.GetBytes(expiry.ToString(CultureInfo.InvariantCulture)));

    private static bool TryFromHex(string text, out byte[] bytes)
    {
        try
        {
            bytes = Convert.FromHexString(text);
            return true;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }

    private State? ReadState()
    {
        if (!File.Exists(_path))
            return null;
        try
        {
            var stored = JsonSerializer.Deserialize(File.ReadAllText(_path), StateJson.For<StoredState>());
            if (stored?.PasswordHash is null || stored.Salt is null || stored.SigningKey is null || stored.Iterations is not { } iterations)
                return null;
            if (iterations is < MinimumIterations or > MaximumIterations)
                return null;
            var hash = Decode(stored.PasswordHash, HashBytes);
            var salt = Decode(stored.Salt, SaltBytes);
            var key = Decode(stored.SigningKey, KeyBytes);
            return hash is null || salt is null || key is null ? null : new State(hash, salt, iterations, key);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static byte[]? Decode(string base64, int length)
    {
        try
        {
            var bytes = Convert.FromBase64String(base64);
            return bytes.Length == length ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private void Write(State state)
    {
        var stored = new StoredState(
            Convert.ToBase64String(state.Hash), Convert.ToBase64String(state.Salt), state.Iterations, Convert.ToBase64String(state.Key));
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(stored, StateJson.For<StoredState>()));
        File.Move(temporary, _path, overwrite: true);
    }

    private static string Address(IPAddress? peer) => peer?.ToString() ?? "";

    private static readonly JsonSerializerOptions StateJson = new(JsonSerializerDefaults.Web) { WriteIndented = true, TypeInfoResolver = CoreJson.Default };

    // Nullable properties so a file missing any field decodes as no state instead of throwing.
    internal sealed record StoredState(string? PasswordHash, string? Salt, int? Iterations, string? SigningKey);

    private sealed record State(byte[] Hash, byte[] Salt, int Iterations, byte[] Key);

    private sealed record Failures(int Count, DateTimeOffset LastFailure, DateTimeOffset? PausedUntil);
}
