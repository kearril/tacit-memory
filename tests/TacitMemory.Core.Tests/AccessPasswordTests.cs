using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace TacitMemory.Core.Tests;

public sealed class AccessPasswordTests : CoreTestBase
{
    private const string Password = "correct horse";
    private static readonly IPAddress Peer = IPAddress.Parse("192.0.2.10");
    private static readonly IPAddress OtherPeer = IPAddress.Parse("192.0.2.11");

    private readonly CapturingLoggerFactory _logs = new();

    public AccessPasswordTests() => InitReady();

    private string StateFile => Path.Combine(Home.TacitHome, "access.json");
    private AccessControl Access(CapturingLoggerFactory? logs = null) => Home.Tacit().OpenAccess(logs ?? _logs);

    private static IPAddress NumberedPeer(int number) =>
        new([(byte)10, (byte)(number >> 16), (byte)(number >> 8), (byte)number]);

    private static void RefusedWith(TacitError expected, Action act)
    {
        var error = Assert.Throws<TacitException>(act);
        Assert.Equal(expected, error.Error);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Fact]
    public void Password_setup_checks_length_runes_spaces_login_and_leaves_config_untouched()
    {
        var configBefore = File.ReadAllText(Path.Combine(Home.TacitHome, "config.yaml"));
        Assert.False(File.Exists(StateFile));
        var access = Access();
        Assert.False(access.PasswordSet);

        RefusedWith(TacitError.PasswordTooShort, () => access.SetPassword("1234567", current: null, local: true, Peer));
        Assert.False(access.PasswordSet);
        access.SetPassword("12345678", current: null, local: true, Peer);
        Assert.True(access.PasswordSet);

        // Seven CJK chars + one surrogate pair = 8 runes (accepted); 6 + 1 = 7 runes (refused).
        access.SetPassword("一二三四五六七😀", current: null, local: true, Peer);
        Assert.True(access.PasswordSet);
        RefusedWith(TacitError.PasswordTooShort, () => Access().SetPassword("一二三四五六😀", current: null, local: true, Peer));

        access.SetPassword(" spaced one ", current: null, local: true, Peer);
        Assert.NotNull(access.Login(" spaced one ", Peer));
        RefusedWith(TacitError.PasswordWrong, () => access.Login("spaced one", Peer));

        access.SetPassword(Password, current: null, local: true, Peer);
        Assert.NotNull(access.Login(Password, Peer));
        RefusedWith(TacitError.PasswordWrong, () => access.Login("correct horsf", Peer));
        RefusedWith(TacitError.PasswordWrong, () => access.Login(Password + " ", Peer));

        access.ClearPassword(local: true);
        Assert.Equal(configBefore, File.ReadAllText(Path.Combine(Home.TacitHome, "config.yaml")));
    }

    [Fact]
    public void Local_and_remote_changes_session_invalidation_and_clear_restrictions_are_enforced()
    {
        var access = Access();
        access.SetPassword(Password, current: null, local: true, Peer);
        var earlier = access.Login(Password, Peer);
        Assert.True(access.IsSession(earlier.Value));

        access.SetPassword("second password", current: null, local: true, Peer);
        Assert.False(access.IsSession(earlier.Value));
        Assert.NotNull(access.Login("second password", Peer));

        RefusedWith(TacitError.PasswordWrong, () => access.SetPassword("third password", current: null, local: false, Peer));
        RefusedWith(TacitError.PasswordWrong, () => access.SetPassword("third password", current: "not it", local: false, Peer));
        Assert.NotNull(access.Login("second password", Peer));

        var remoteGrant = access.SetPassword("third password", current: "second password", local: false, Peer);
        Assert.True(access.IsSession(remoteGrant.Value));
        Assert.NotNull(access.Login("third password", Peer));

        RefusedWith(TacitError.PasswordClearRemoteRefused, () => access.ClearPassword(local: false));
        Assert.True(access.PasswordSet);

        access.ClearPassword(local: true);
        Assert.False(access.PasswordSet);
        Assert.False(File.Exists(StateFile));
        Assert.False(Access().IsSession(remoteGrant.Value));
        RefusedWith(TacitError.PasswordWrong, () => access.Login("third password", Peer));

        access.SetPassword("third password", current: null, local: true, Peer);
        Assert.False(access.IsSession(remoteGrant.Value));
        Assert.True(access.IsSession(access.Login("third password", Peer).Value));

        InitReady("server:\n  host: 127.0.0.2\n");
        var extraAccess = Access();
        extraAccess.SetPassword(Password, current: null, local: true, Peer);
        RefusedWith(TacitError.PasswordClearRefused, () => extraAccess.ClearPassword(local: true));
        Assert.True(extraAccess.PasswordSet);
    }

    [Fact]
    public void A_successful_login_clears_prior_wrong_password_attempts()
    {
        var access = Access();
        access.SetPassword(Password, current: null, local: true, Peer);

        for (var i = 0; i < 4; i++)
            RefusedWith(TacitError.PasswordWrong, () => access.Login("wrong wrong", Peer));

        Assert.NotNull(access.Login(Password, Peer));
        Assert.Equal(0, access.TrackedAddresses);

        for (var i = 0; i < 4; i++)
            RefusedWith(TacitError.PasswordWrong, () => access.Login("wrong wrong", Peer));
        Assert.NotNull(access.Login(Password, Peer));
    }

    [Fact]
    public void Rate_limit_pauses_no_password_logins_and_remote_changes_evicts_expired_and_caps_table()
    {
        // No password set: 5 wrong attempts then 6th hits LoginLimited; expired pause drops on next write.
        var noPw = Access();
        for (var i = 0; i < 5; i++)
            RefusedWith(TacitError.PasswordWrong, () => noPw.Login("wrong wrong", Peer));
        RefusedWith(TacitError.LoginLimited, () => noPw.Login("wrong wrong", Peer));
        Assert.Equal(1, noPw.TrackedAddresses);

        Home.Clock.Advance(AccessControl.LoginPause);
        RefusedWith(TacitError.PasswordWrong, () => noPw.Login("wrong wrong", OtherPeer));
        Assert.Equal(1, noPw.TrackedAddresses);

        // Single old failure is also dropped once older than LoginPause.
        Home.Clock.Advance(AccessControl.LoginPause);
        RefusedWith(TacitError.PasswordWrong, () => noPw.Login("wrong wrong", Peer));
        Assert.Equal(1, noPw.TrackedAddresses);

        // Tracked address table caps at MaximumTrackedAddresses (run before SetPassword to avoid PBKDF2 per peer).
        var capped = Access();
        for (var i = 0; i < AccessControl.MaximumTrackedAddresses + 50; i++)
        {
            Home.Clock.Advance(TimeSpan.FromMilliseconds(1));
            RefusedWith(TacitError.PasswordWrong, () => capped.Login("wrong wrong", NumberedPeer(i)));
        }
        Assert.Equal(AccessControl.MaximumTrackedAddresses, capped.TrackedAddresses);

        // Wrong current password on remote change shares the same lockout window.
        var remote = Access();
        remote.SetPassword(Password, current: null, local: true, Peer);
        for (var i = 0; i < 5; i++)
            RefusedWith(TacitError.PasswordWrong, () => remote.SetPassword("second password", current: "wrong wrong", local: false, Peer));
        RefusedWith(TacitError.LoginLimited, () => remote.SetPassword("second password", current: Password, local: false, Peer));
        Home.Clock.Advance(AccessControl.LoginPause);
        var grant = remote.SetPassword("second password", current: Password, local: false, Peer);
        Assert.True(remote.IsSession(grant.Value));
    }

    [Fact]
    public async Task Wrong_passwords_sent_at_the_same_time_from_one_address_are_counted_before_any_is_checked()
    {
        var access = Access();
        access.SetPassword(Password, current: null, local: true, Peer);

        var refusals = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() =>
        {
            try
            {
                access.Login("wrong wrong", Peer);
                return (TacitError?)null;
            }
            catch (TacitException refusal)
            {
                return refusal.Error;
            }
        })));

        Assert.Equal(5, refusals.Count(error => error == TacitError.PasswordWrong));
        Assert.Equal(15, refusals.Count(error => error == TacitError.LoginLimited));
    }

    [Fact]
    public void State_storage_salting_persistence_30_day_expiry_and_tamper_rejection_hold()
    {
        var access = Access();
        access.SetPassword(Password, current: null, local: true, Peer);
        var firstFile = File.ReadAllText(StateFile);
        Assert.DoesNotContain(Password, firstFile, StringComparison.Ordinal);
        using (var json = JsonDocument.Parse(firstFile))
        {
            var root = json.RootElement;
            Assert.True(root.TryGetProperty("iterations", out var iterations) && iterations.GetInt32() >= 100_000);
            Assert.True(root.EnumerateObject().Count() >= 4);
        }

        access.SetPassword(Password, current: null, local: true, Peer);
        Assert.NotEqual(firstFile, File.ReadAllText(StateFile));

        var grant = access.Login(Password, Peer);
        Assert.Equal(Home.Clock.GetUtcNow() + TimeSpan.FromDays(30), grant.Expires);

        var restarted = Access();
        Assert.True(restarted.PasswordSet);
        Assert.True(restarted.IsSession(grant.Value));

        var dot = grant.Value.IndexOf('.');
        var expiry = long.Parse(grant.Value[..dot]);
        var sig = grant.Value[(dot + 1)..];
        var flipped = sig[..^1] + (sig[^1] == 'A' ? 'B' : 'A');
        Assert.False(restarted.IsSession($"{expiry + 3600}.{sig}"));
        Assert.False(restarted.IsSession($"{expiry}.{flipped}"));
        Assert.False(restarted.IsSession($"{expiry}"));
        Assert.False(restarted.IsSession("not a session"));
        Assert.False(restarted.IsSession(""));
        Assert.False(restarted.IsSession(null));

        Home.Clock.Advance(TimeSpan.FromDays(15));
        Assert.True(restarted.IsSession(grant.Value));
        Home.Clock.Advance(TimeSpan.FromDays(15) - TimeSpan.FromSeconds(2));
        Assert.True(restarted.IsSession(grant.Value));
        Home.Clock.Advance(TimeSpan.FromSeconds(3));
        Assert.False(restarted.IsSession(grant.Value));
    }

    [Fact]
    public async Task Damaged_state_backup_exclusion_and_extra_listener_startup_guard_hold()
    {
        File.WriteAllText(StateFile, "{ this is not the state file");
        var broken = Access();
        Assert.False(broken.PasswordSet);
        var warning = Assert.Single(_logs.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.DoesNotContain(Password, warning.Message, StringComparison.Ordinal);
        RefusedWith(TacitError.PasswordWrong, () => broken.Login(Password, Peer));

        File.WriteAllText(StateFile, """{"iterations": 600000}""");
        Assert.False(Access().PasswordSet);

        File.WriteAllText(StateFile, "garbage");
        Access().SetPassword(Password, current: null, local: true, Peer);
        Assert.True(Access().PasswordSet);
        Assert.NotNull(Access().Login(Password, Peer));

        var service = OpenService(_logs);
        service.CheckExtraListenerAllowed();
        var backup = await service.Maintenance.BackupAsync(BackupTarget.Local);
        using (var zip = ZipFile.OpenRead(backup.Location))
            Assert.DoesNotContain(zip.Entries, entry => entry.FullName.Contains("access.json", StringComparison.Ordinal));

        CloseService();
        File.Delete(StateFile);
        InitReady("server:\n  host: 127.0.0.2\n");
        var extraSvc = OpenService(_logs);
        var refusal = Assert.Throws<TacitException>(extraSvc.CheckExtraListenerAllowed);
        Assert.Equal(TacitError.ConfigInvalid, refusal.Error);
        Assert.Contains("server.host", refusal.Message, StringComparison.Ordinal);
        extraSvc.Access.SetPassword(Password, current: null, local: true, Peer);
        extraSvc.CheckExtraListenerAllowed();
    }
}
