namespace TacitMemory.Core.Tests;

public sealed class MaintenanceTests : CoreTestBase
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(300);

    public MaintenanceTests() => InitReady(withModels: true);

    protected override void DisposeResources() => Models.ReleaseEmbeddings();

    private async Task<Task<ReindexResult>> StartHeldRebuildAsync()
    {
        var seed = await CreatePageAsync("tacit-memory/backup", "备份", "每日自动备份到 zip");
        Assert.False(seed.IsError, seed.Text);
        var reached = Models.EmbeddingCalls + 1;
        Models.HoldEmbeddings();
        var rebuild = Service.Maintenance.ReindexAsync();
        await Models.EmbeddingRequestsReached(reached).WaitAsync(Guard);
        return rebuild;
    }

    [Fact]
    public async Task A_write_a_recall_and_the_server_instructions_that_arrive_during_a_rebuild_wait_for_it_and_then_run()
    {
        var rebuild = await StartHeldRebuildAsync();

        var write = CreatePageAsync("tacit-memory/restore", "恢复", "从备份恢复记忆仓库");
        var recall = RecallAsync(query: "备份");
        var instructions = Service.Tools.ServerInstructionsAsync();
        await Task.Delay(Pause);

        var restorePath = PagePath("tacit-memory/restore");
        Assert.False(File.Exists(restorePath), "The write reached the disk while the rebuild still held the memory.");
        Assert.False(recall.IsCompleted, "The recall returned while the rebuild still held the memory.");
        Assert.False(instructions.IsCompleted, "The server instructions were built while the rebuild still held the memory.");

        Models.ReleaseEmbeddings();

        Assert.False((await rebuild.WaitAsync(Guard)).VectorsPending);
        Assert.False((await write.WaitAsync(Guard)).IsError);
        Assert.Contains("备份", (await recall.WaitAsync(Guard)).Text);
        Assert.NotEmpty(await instructions.WaitAsync(Guard));
        Assert.True(File.Exists(restorePath));
    }

    [Fact]
    public async Task A_second_rebuild_waits_for_the_first_and_both_finish()
    {
        var first = await StartHeldRebuildAsync();

        var second = Service.Maintenance.ReindexAsync();
        await Task.Delay(Pause);

        Assert.False(second.IsCompleted, "The second rebuild started while the first still held the memory.");
        Models.ReleaseEmbeddings();

        var done = await first.WaitAsync(Guard);
        var again = await second.WaitAsync(Guard);
        Assert.Equal(done.Units, again.Units);
        Assert.Equal(done.Vectors, again.Vectors);
    }
}
