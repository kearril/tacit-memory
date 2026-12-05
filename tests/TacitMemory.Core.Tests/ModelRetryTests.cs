namespace TacitMemory.Core.Tests;

public sealed class ModelRetryTests : CoreTestBase
{
    private static readonly TimeSpan[] Schedule = [TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)];
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);

    public ModelRetryTests() => InitReady(withModels: true);

    private FixedTime Clock => Home.Clock;

    private Task<ToolResult> Recall() => RecallAsync(query: "部署").WaitAsync(Guard);

    private Task<ToolResult> WriteRecent(string text) => Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = text }).WaitAsync(Guard);

    private async Task PassPauses(params TimeSpan[] pauses)
    {
        foreach (var pause in pauses)
        {
            await Clock.NextTimerAsync(pause);
            Clock.Elapse(pause);
        }
    }

    private async Task TimeOut(int attempt, TimeSpan limit)
    {
        await Clock.NextTimerAsync(limit);
        await Models.EmbeddingRequestsReached(attempt);
        Clock.Elapse(limit);
    }

    public static IEnumerable<object[]> RetryableFailures() =>
        from kind in new[] { "429", "500", "503", "dropped" }
        from failures in Enumerable.Range(1, 4)
        select new object[] { kind, failures };

    [Theory]
    [MemberData(nameof(RetryableFailures))]
    public async Task Retryable_failure_retries_with_backoff_until_success(string kind, int failures)
    {
        ModelReply reply = kind switch
        {
            "429" => ModelReply.Status(429),
            "500" => ModelReply.Status(500),
            "503" => ModelReply.Status(503),
            _ => ModelReply.Drop(),
        };
        Models.ScriptEmbedding(Enumerable.Range(0, failures).Select(_ => reply).ToArray());

        var recall = Recall();
        await PassPauses(Schedule.Take(failures).ToArray());
        var result = await recall;

        Assert.Equal(failures + 1, Models.EmbeddingCalls);
        Assert.DoesNotContain("embedding model is unavailable", result.Text);
        Assert.DoesNotContain("Unavailable auxiliary models", await Service.Tools.ServerInstructionsAsync());
    }

    [Theory]
    [InlineData(15, false)]
    [InlineData(30, true)]
    public async Task Retry_after_waits_within_budget_or_fails_immediately_beyond_budget(int retryAfterSeconds, bool exceedsBudget)
    {
        Models.ScriptEmbedding(ModelReply.Status(429, retryAfterSeconds: retryAfterSeconds));

        var recall = Recall();
        if (!exceedsBudget)
            await PassPauses(TimeSpan.FromSeconds(retryAfterSeconds));
        var result = await recall;

        Assert.Equal(exceedsBudget ? 1 : 2, Models.EmbeddingCalls);
        if (exceedsBudget)
        {
            Assert.Contains("embedding model is unavailable", result.Text);
            Assert.Contains("- Unavailable auxiliary models: embedding.", await Service.Tools.ServerInstructionsAsync());
        }
        else
        {
            Assert.DoesNotContain("embedding model is unavailable", result.Text);
        }
    }

    [Fact]
    public async Task Twenty_second_budget_cuts_remaining_attempt_timeout_short()
    {
        Models.ScriptEmbedding(ModelReply.Status(429, 8), ModelReply.Status(429, 8), ModelReply.Hang());

        var recall = Recall();
        await PassPauses(TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(8));
        // Third attempt gets 20 - 16 = 4s remaining instead of the full 5s attempt limit.
        await TimeOut(3, TimeSpan.FromSeconds(4));
        var result = await recall;

        Assert.Equal(3, Models.EmbeddingCalls);
        Assert.Contains("embedding model is unavailable", result.Text);
    }

    public static IEnumerable<object[]> LaterAttempts() => Enumerable.Range(2, 4).Select(attempt => new object[] { attempt });

    [Theory]
    [MemberData(nameof(LaterAttempts))]
    public async Task Attempt_timeout_is_retried_until_a_later_attempt_succeeds(int attempt)
    {
        Models.ScriptEmbedding([ModelReply.Hang(), .. Enumerable.Repeat(ModelReply.Status(503), attempt - 2)]);

        var recall = Recall();
        await TimeOut(1, TimeSpan.FromSeconds(5));
        await PassPauses(Schedule.Take(attempt - 1).ToArray());
        var result = await recall;

        Assert.Equal(attempt, Models.EmbeddingCalls);
        Assert.DoesNotContain("embedding model is unavailable", result.Text);
        Assert.DoesNotContain("Unavailable auxiliary models", await Service.Tools.ServerInstructionsAsync());
    }

    [Fact]
    public async Task Hung_attempts_consume_budget_and_last_attempt_is_cut_to_remainder()
    {
        Models.ScriptEmbedding(Enumerable.Repeat(ModelReply.Hang(), 4).ToArray());

        var recall = Recall();
        await TimeOut(1, TimeSpan.FromSeconds(5));
        await PassPauses(TimeSpan.FromSeconds(0.5));
        await TimeOut(2, TimeSpan.FromSeconds(5));
        await PassPauses(TimeSpan.FromSeconds(1));
        await TimeOut(3, TimeSpan.FromSeconds(5));
        await PassPauses(TimeSpan.FromSeconds(2));
        // 3 hung attempts (15s) + 3 pauses (3.5s) leave 1.5s of the 20s budget.
        await TimeOut(4, TimeSpan.FromSeconds(1.5));
        var result = await recall;

        Assert.Equal(4, Models.EmbeddingCalls);
        Assert.Contains("embedding model is unavailable", result.Text);
        Assert.Contains("- Unavailable auxiliary models: embedding.", await Service.Tools.ServerInstructionsAsync());
    }

    [Fact]
    public async Task Five_failed_attempts_trigger_thirty_second_cooldown()
    {
        Models.ScriptEmbedding(Enumerable.Repeat(ModelReply.Status(503), 5).ToArray());

        var recall = Recall();
        await PassPauses(Schedule);
        var failed = await recall;
        Assert.Equal(5, Models.EmbeddingCalls);
        Assert.Contains("embedding model is unavailable", failed.Text);
        Assert.Contains("- Unavailable auxiliary models: embedding.", await Service.Tools.ServerInstructionsAsync());

        var during = await Recall();
        Assert.Equal(5, Models.EmbeddingCalls);
        Assert.Contains("embedding model is unavailable", during.Text);

        Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.DoesNotContain("Unavailable auxiliary models", await Service.Tools.ServerInstructionsAsync());
        var after = await Recall();
        Assert.Equal(6, Models.EmbeddingCalls);
        Assert.DoesNotContain("embedding model is unavailable", after.Text);
    }

    [Theory]
    [InlineData(400, null)]
    [InlineData(401, null)]
    [InlineData(403, null)]
    [InlineData(404, null)]
    [InlineData(422, null)]
    [InlineData(200, "{}")]
    [InlineData(200, "{\"data\":[{\"index\":0,\"embedding\":[]}]}")]
    [InlineData(200, "not json")]
    public async Task Client_errors_and_malformed_answers_are_not_retried(int status, string? body)
    {
        Models.ScriptEmbedding(body is null ? ModelReply.Status(status) : ModelReply.Body(body));

        var result = await Recall();

        Assert.Equal(1, Models.EmbeddingCalls);
        Assert.Contains("embedding model is unavailable", result.Text);
        Assert.Contains("- Unavailable auxiliary models: embedding.", await Service.Tools.ServerInstructionsAsync());
    }

    [Fact]
    public async Task Write_judgment_is_retried_before_deciding()
    {
        // EmbeddingDown avoids background vector fill timers on Clock.
        Models.EmbeddingDown = true;
        await WriteRecent("先查了索引");
        Models.Choose = (_, options) => options.ToDictionary(
            option => option.Key,
            option => option.Key != options.Keys.Last() && option.Value.Contains("先查了索引", StringComparison.Ordinal) ? 0.95 : 0.0);
        Models.ScriptDecision(ModelReply.Status(503));

        var write = WriteRecent("索引查完了，问题在分词器");
        await PassPauses(TimeSpan.FromSeconds(0.5));
        var result = await write;

        Assert.Equal(2, Models.DecisionCalls);
        Assert.Contains("one merged sentence", result.Text);
    }
}
