using System.Diagnostics;
using TacitMemory.Core.Service;
using TacitMemory.Core.Writing;

namespace TacitMemory.Core.Tests;

public sealed class ActivityReadsTests : IDisposable
{
    private static readonly TimeZoneInfo Shanghai = TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai");
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    private readonly TestHome _home = new();

    public ActivityReadsTests()
    {
        Directory.CreateDirectory(Memory);
        TestHome.Git(Memory, "init", "-q", "-b", "main");
        Reads = new ActivityReads(Memory, Raw, TimeProvider.System);
    }

    public void Dispose() => _home.Dispose();

    private string Memory => _home.PathFor("memory");

    private string Raw => _home.PathFor("raw");

    private ActivityReads Reads { get; }

    private static DateTimeOffset Utc(int month, int day, int hour, int minute = 0) => new(2026, month, day, hour, minute, 0, TimeSpan.Zero);

    // A commit made at a given moment, as a write, a hand edit or a sync would make it.
    private void Commit(string file, string text, string message, DateTimeOffset at, string? op = null, DateTimeOffset? committed = null)
    {
        var path = Path.Combine(Memory, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        TestHome.Git(Memory, "add", "--", file);
        var start = new ProcessStartInfo("git") { WorkingDirectory = Memory, RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["GIT_AUTHOR_DATE"] = at.ToString("O");
        start.Environment["GIT_COMMITTER_DATE"] = (committed ?? at).ToString("O");
        string[] args = ["-c", "user.name=tacit", "-c", "user.email=tacit@localhost", "commit", "-q", "-m", message];
        foreach (var arg in op is null ? args : [.. args, "-m", $"{WriteOp.Trailer}: {op}"])
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private void SessionLines(string machine, string client, DateTimeOffset started, params string[] lines)
    {
        var folder = Path.Combine(Raw, machine, client, started.UtcDateTime.ToString("yyyy-MM"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, Guid.NewGuid().ToString("N") + ".jsonl"), string.Join('\n', lines) + "\n");
    }

    private void Session(string machine, string client, DateTimeOffset started, string first) =>
        SessionLines(machine, client, started, $$"""{"ts":"{{started:O}}","role":"user","text":"{{first}}"}""");

    [Fact]
    public async Task Only_service_writes_are_recorded_with_their_time_kind_and_target()
    {
        Commit("pages/db-upgrade.md", "---\ntitle: Database upgrade\ntype: decision\n---\nBody.\n", "page: new db-upgrade", Utc(11, 2, 1), op: "a1");
        Commit("pages/db-upgrade.md", "---\ntitle: Database upgrade\ntype: decision\n---\nEdited by hand.\n", "manual: pages/db-upgrade.md", Utc(11, 2, 2));
        Commit("workstreams/my-app.md", "---\nstatus: active\n---\n", "Merge remote-tracking branch 'origin/main'", Utc(11, 2, 3));
        Commit("workstreams/my-app.md", "---\nstatus: active\n---\n## Log\n- moved on\n", "ws: log my-app", Utc(11, 2, 4), op: "a2");
        Commit("pages/db-upgrade.md", "---\ntitle: Database upgrade\ntype: decision\nverified: 2026-11-02\n---\nEdited by hand.\n", "page: corroborate db-upgrade", Utc(11, 2, 5), op: "a3");
        Commit("pages/other.md", "---\ntitle: Other\n---\n", "page: new other", Utc(11, 3, 1), op: "a4");

        var day = await Reads.DayAsync(new DateOnly(2026, 11, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(
            [(Utc(11, 2, 1), WriteOp.PageNew, "db-upgrade", "Database upgrade"), (Utc(11, 2, 4), WriteOp.WorkstreamLog, "my-app", null)],
            day.Writes.Select(write => (write.At.ToUniversalTime(), write.Kind, write.Target, write.Title)));
    }

    [Fact]
    public async Task A_write_made_offline_and_rebased_days_later_stays_on_the_day_it_was_made()
    {
        Commit("pages/trip-notes.md", "---\ntitle: Trip notes\n---\n", "page: new trip-notes", Utc(11, 6, 18), op: "o1", committed: Utc(11, 9, 8));

        var day = await Reads.DayAsync(new DateOnly(2026, 11, 6), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(["trip-notes"], day.Writes.Select(write => write.Target));
    }

    [Fact]
    public async Task A_session_with_a_broken_opening_is_left_out_without_failing_the_day()
    {
        var at = Utc(11, 2, 10);
        SessionLines("workstation", "claude", at, $$"""{"ts":"{{at:O}}","role":"user","text":"cut \ud83d"}""");
        SessionLines("workstation", "claude", at, "[]");
        Session("workstation", "omp", at, "Still counted.");

        var day = await Reads.DayAsync(new DateOnly(2026, 11, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(["Still counted."], day.Sessions.Select(session => session.First));
    }

    [Fact]
    public async Task A_session_whose_first_turn_cannot_be_read_is_named_by_the_next_one()
    {
        var at = Utc(11, 2, 10);
        SessionLines("workstation", "claude", at,
            "not json",
            $$"""{"ts":"{{at:O}}","role":"user","text":"cut \ud83d"}""",
            $$"""{"ts":"{{at:O}}","role":"user","text":"try again"}""");

        var day = await Reads.DayAsync(new DateOnly(2026, 11, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(["try again"], day.Sessions.Select(session => session.First));
    }

    [Fact]
    public async Task A_waiting_candidate_belongs_to_the_day_of_the_commit_that_added_it()
    {
        Commit("candidates.md", "- [defaults] Prefer small commits.\n", "candidates: add", Utc(11, 1, 23), op: "c1");
        Commit("candidates.md", "- [defaults] Prefer small commits.\n- [must] Ask before deleting a branch.\n", "candidates: add", Utc(11, 2, 9, 30), op: "c2");

        var first = await Reads.DayAsync(new DateOnly(2026, 11, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Reads.DayAsync(new DateOnly(2026, 11, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal([(1, "Prefer small commits.")], first.Candidates.Select(candidate => (candidate.Number, candidate.Text)));
        var added = Assert.Single(second.Candidates);
        Assert.Equal((2, "Must", "Ask before deleting a branch.", Utc(11, 2, 9, 30)), (added.Number, added.Section, added.Text, added.Added.ToUniversalTime()));
        Assert.Empty(second.Writes);
    }

    [Fact]
    public async Task A_candidate_not_yet_committed_counts_from_the_service_clock()
    {
        Commit("candidates.md", "- [defaults] Prefer small commits.\n", "candidates: add", Utc(11, 1, 23), op: "c1");
        File.AppendAllText(Path.Combine(Memory, "candidates.md"), "- [must] Ask before deleting a branch.\n");
        var reads = new ActivityReads(Memory, Raw, new FixedTime(Utc(11, 2, 9, 30)));

        var day = await reads.DayAsync(new DateOnly(2026, 11, 2), TimeZoneInfo.Utc, CancellationToken.None);

        var added = Assert.Single(day.Candidates);
        Assert.Equal(("Ask before deleting a branch.", Utc(11, 2, 9, 30)), (added.Text, added.Added.ToUniversalTime()));
    }

    [Fact]
    public async Task A_session_near_utc_midnight_falls_on_the_local_day_of_the_zone_asked()
    {
        // 2026-11-01 17:30 UTC is the 2nd in Shanghai (01:30) and still the 1st in New York (12:30).
        Session("workstation", "claude", Utc(11, 1, 17, 30), "Why does the build fail?");

        var shanghai = await Reads.DayAsync(new DateOnly(2026, 11, 2), Shanghai, CancellationToken.None);
        var newYork = await Reads.DayAsync(new DateOnly(2026, 11, 1), NewYork, CancellationToken.None);
        var newYorkNext = await Reads.DayAsync(new DateOnly(2026, 11, 2), NewYork, CancellationToken.None);

        Assert.Single(shanghai.Sessions);
        Assert.Single(newYork.Sessions);
        Assert.Empty(newYorkNext.Sessions);
        Assert.Equal(
            [new DayCount(new DateOnly(2026, 11, 2), 1)],
            Reads.Days(new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 30), Shanghai).Days);
    }

    [Fact]
    public async Task A_session_across_a_month_boundary_is_found_in_its_utc_month()
    {
        // 2026-11-30 20:00 New York is 2026-12-01 01:00 UTC: filed under 2026-12.
        Session("workstation", "omp", Utc(12, 1, 1), "Plan the release.");

        var day = await Reads.DayAsync(new DateOnly(2026, 11, 30), NewYork, CancellationToken.None);

        Assert.Equal("omp", Assert.Single(day.Sessions).Client);
    }

    [Fact]
    public async Task The_first_user_turn_is_shown_cut_and_sessions_without_one_are_left_out()
    {
        var filler = new string('x', 300);
        SessionLines("workstation", "claude", Utc(11, 2, 8),
            $$"""{"ts":"{{Utc(11, 2, 8):O}}","role":"assistant","text":"Hello."}""",
            $$"""{"ts":"{{Utc(11, 2, 8, 1):O}}","role":"tool","summary":"bash: ls"}""",
            $$"""{"ts":"{{Utc(11, 2, 8, 2):O}}","role":"user","text":"Fix the\nflaky test {{filler}}"}""");
        SessionLines("dev-box", "agy", Utc(11, 2, 9), $$"""{"ts":"{{Utc(11, 2, 9):O}}","role":"assistant","text":"Only me."}""");

        var day = await Reads.DayAsync(new DateOnly(2026, 11, 2), TimeZoneInfo.Utc, CancellationToken.None);

        var session = Assert.Single(day.Sessions);
        Assert.Equal(("workstation", "claude", Utc(11, 2, 8)), (session.Machine, session.Client, session.Started.ToUniversalTime()));
        Assert.StartsWith("Fix the flaky test xxx", session.First, StringComparison.Ordinal);
        Assert.Equal(ActivityReads.FirstLength, session.First.Length);
        Assert.Equal([new DayCount(new DateOnly(2026, 11, 2), 1)], Reads.Days(new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 2), TimeZoneInfo.Utc).Days);
    }

    [Fact]
    public async Task A_first_turn_is_never_cut_through_an_emoji()
    {
        Session("workstation", "claude", Utc(11, 2, 10), new string('a', ActivityReads.FirstLength - 2) + "\ud83d\ude00 and more");

        var first = (await Reads.DayAsync(new DateOnly(2026, 11, 2), TimeZoneInfo.Utc, CancellationToken.None)).Sessions.Single().First;

        Assert.Equal(new string('a', ActivityReads.FirstLength - 2) + "…", first);
    }

    [Fact]
    public void Counts_cover_at_most_eighteen_weeks()
    {
        var to = new DateOnly(2026, 11, 2);

        var allowed = Reads.Days(to.AddDays(1 - ActivityReads.MaxDays), to, TimeZoneInfo.Utc);
        var refused = Assert.Throws<TacitException>(() => Reads.Days(to.AddDays(-ActivityReads.MaxDays), to, TimeZoneInfo.Utc));

        Assert.Empty(allowed.Days);
        Assert.Equal(TacitError.RequestInvalid, refused.Error);
    }

    [Fact]
    public void The_latest_session_of_each_client_names_its_machine()
    {
        Session("workstation", "claude", Utc(10, 30, 8), "Earlier.");
        Session("dev-box", "claude", Utc(11, 1, 8), "Later, elsewhere.");
        Session("workstation", "omp", Utc(11, 2, 7), "Today.");

        var clients = Reads.Days(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 2), TimeZoneInfo.Utc).Clients;

        Assert.Equal(
            [("claude", "dev-box", Utc(11, 1, 8)), ("omp", "workstation", Utc(11, 2, 7))],
            clients.Select(client => (client.Client, client.Machine, client.Started.ToUniversalTime())));
    }
}
