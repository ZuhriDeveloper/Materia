using System.Net;
using FluentAssertions;
using Materia.Application.Contracts.Ai;
using Microsoft.Extensions.Logging;

namespace Materia.Tests.Ai;

public class DeepSeekUsageTests
{
    private const string Transcript = "dua sak semen rahasia";

    [Fact]
    public async Task Parse_RecordsCachedUncachedAndOutputTokens()
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.DeepSeek, ProviderReplies.DeepSeek());

        await host.DeepSeek.ParseAsync(Transcript);

        var row = host.Rows.Should().ContainSingle().Subject;
        row.Feature.Should().Be(AiFeature.VoiceParsing);
        row.Provider.Should().Be(AiProvider.DeepSeek);
        row.Model.Should().Be("deepseek-v4-flash");
        row.Outcome.Should().Be(AiOutcome.Succeeded);
        row.InputTokens.Should().Be(300);
        row.CachedInputTokens.Should().Be(100);
        row.OutputTokens.Should().Be(500);
        row.CostUsd.Should().Be(0.0006906m);
    }

    [Fact]
    public async Task Parse_WithoutCacheFields_TreatsThePromptAsUncached()
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.DeepSeek,
            """{"choices":[],"usage":{"prompt_tokens":400,"completion_tokens":500}}""");

        await host.DeepSeek.ParseAsync(Transcript);

        var row = host.Rows.Single();
        row.InputTokens.Should().Be(400);
        row.CachedInputTokens.Should().Be(0);
        row.Outcome.Should().Be(AiOutcome.Succeeded);
    }

    [Theory]
    [InlineData("sorry, I cannot do that")]
    [InlineData("{\"items\":[")]
    public async Task Parse_ReplyContentThatIsNotJson_IsStillRecordedAtFullCost(string content)
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.DeepSeek, ProviderReplies.DeepSeek(content));

        var items = await host.DeepSeek.ParseAsync(Transcript);

        items.Should().BeEmpty();
        var row = host.Rows.Single();
        row.Outcome.Should().Be(AiOutcome.Succeeded);
        row.CostUsd.Should().Be(0.0006906m);
    }

    [Theory]
    [InlineData("""{"choices":[]}""")]
    [InlineData("""{"choices":[],"usage":null}""")]
    [InlineData("""{"choices":[],"usage":{"prompt_tokens":400}}""")]
    [InlineData("""{"choices":[],"usage":{"completion_tokens":400}}""")]
    [InlineData("""{"choices":[],"usage":{"prompt_tokens":400,"prompt_cache_hit_tokens":500,"completion_tokens":10}}""")]
    [InlineData("""{"choices":[],"usage":{"prompt_cache_miss_tokens":-300,"completion_tokens":10}}""")]
    [InlineData("""{"choices":[],"usage":{"prompt_tokens":400,"completion_tokens":-1}}""")]
    [InlineData("<html>gateway</html>")]
    public async Task Parse_SuccessWithoutUsableUsage_RecordsUnknownAndWarns(string reply)
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.DeepSeek, reply);

        var items = await host.DeepSeek.ParseAsync(Transcript);

        items.Should().BeEmpty();
        var row = host.Rows.Single();
        row.Outcome.Should().Be(AiOutcome.Unknown);
        row.CostUsd.Should().Be(0m);
        host.Logs.At(LogLevel.Warning).Should().ContainSingle();
        host.Logs.Text.Should().NotContain(Transcript);
    }

    [Fact]
    public async Task Parse_ErrorStatus_RecordsFailed()
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.DeepSeek, "{}", HttpStatusCode.InternalServerError);

        await FluentActions.Awaiting(() => host.DeepSeek.ParseAsync(Transcript))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*500*");

        var row = host.Rows.Single();
        row.Outcome.Should().Be(AiOutcome.Failed);
        row.CostUsd.Should().Be(0m);
    }

    [Fact]
    public async Task Parse_Timeout_RecordsUnknownAndRethrowsTheSameException()
    {
        using var host = new AiTestHost();
        var timeout = new TaskCanceledException("timed out");
        host.Providers.Fail(FakeProviders.DeepSeek, _ => timeout);

        var thrown = await FluentActions.Awaiting(() => host.DeepSeek.ParseAsync(Transcript))
            .Should().ThrowAsync<Exception>();

        thrown.Which.Should().BeSameAs(timeout);
        host.Rows.Single().Outcome.Should().Be(AiOutcome.Unknown);
    }

    [Fact]
    public async Task Parse_CancelledWhileWaiting_RecordsTheFullCostAndThenStops()
    {
        using var host = new AiTestHost();
        using var request = new CancellationTokenSource();
        host.Providers.ReplyAfterCancelling(FakeProviders.DeepSeek, request, ProviderReplies.DeepSeek());

        await FluentActions.Awaiting(() => host.DeepSeek.ParseAsync(Transcript, request.Token))
            .Should().ThrowAsync<OperationCanceledException>();

        var row = host.Rows.Should().ContainSingle().Subject;
        row.Outcome.Should().Be(AiOutcome.Succeeded);
        row.CostUsd.Should().Be(0.0006906m);
    }

    [Fact]
    public async Task Parse_BlankTranscript_RecordsNothing()
    {
        using var host = new AiTestHost();

        await host.DeepSeek.ParseAsync("  ");

        host.Rows.Should().BeEmpty();
    }
}
