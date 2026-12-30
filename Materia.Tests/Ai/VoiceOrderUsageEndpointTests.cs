using System.Net;
using FluentAssertions;
using Materia.Application.Commands.Inventory.LearnAlias;
using Materia.Application.Contracts.Ai;
using Materia.Application.Contracts.Sales;
using Materia.WebApi.Controllers.Sales;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Materia.Tests.Ai;

/// <summary>The voice endpoints over the real AI services and recorder.</summary>
public class VoiceOrderUsageEndpointTests
{
    private const string Transcript = "dua sak semen rahasia";

    private static VoiceOrderController Controller(AiTestHost host) => new(
        host.Groq, host.DeepSeek, new NoMatches(), new LearnProductAliasCommandHandler(null!),
        host.Get<ILogger<VoiceOrderController>>());

    private static AiTestHost HealthyProviders(AiTestHost? host = null)
    {
        host ??= new AiTestHost();
        host.Providers.Reply(FakeProviders.Groq, ProviderReplies.Groq(Transcript));
        host.Providers.Reply(FakeProviders.DeepSeek, ProviderReplies.DeepSeek());
        return host;
    }

    private static Task<IActionResult> Transcribe(AiTestHost host, CancellationToken ct = default)
        => Controller(host).Transcribe(
            new TranscribeVoiceOrderRequest(Convert.ToBase64String([1, 2, 3]), "audio/webm"), ct);

    private static Task<IActionResult> Match(AiTestHost host)
        => Controller(host).Match(new MatchVoiceOrderRequest(Transcript), default);

    [Fact]
    public async Task Transcribe_Success_RecordsTranscriptionAndParsingForTheCallersStore()
    {
        using var storeA = HealthyProviders();
        using var storeB = HealthyProviders();

        (await Transcribe(storeA)).Should().BeOfType<OkObjectResult>();
        (await Transcribe(storeB)).Should().BeOfType<OkObjectResult>();

        foreach (var host in new[] { storeA, storeB })
        {
            host.Rows.Select(r => r.Feature)
                .Should().Equal(AiFeature.VoiceTranscription, AiFeature.VoiceParsing);
            host.Rows.Should().OnlyContain(r => r.StoreId == host.StoreId!.Value);
        }
    }

    [Fact]
    public async Task Match_Success_RecordsOnlyParsing()
    {
        using var host = HealthyProviders();

        (await Match(host)).Should().BeOfType<OkObjectResult>();

        host.Rows.Should().ContainSingle().Which.Feature.Should().Be(AiFeature.VoiceParsing);
    }

    [Fact]
    public async Task Transcribe_EmptyTranscript_RecordsOnlyTheTranscription()
    {
        using var host = HealthyProviders();
        host.Providers.Reply(FakeProviders.Groq, ProviderReplies.Groq(text: ""));

        (await Transcribe(host)).Should().BeOfType<OkObjectResult>();

        host.Rows.Should().ContainSingle().Which.Feature.Should().Be(AiFeature.VoiceTranscription);
    }

    [Fact]
    public async Task Transcribe_CancelledDuringTranscription_RecordsItAndDoesNotPayForParsing()
    {
        using var host = HealthyProviders();
        using var request = new CancellationTokenSource();
        host.Providers.ReplyAfterCancelling(FakeProviders.Groq, request, ProviderReplies.Groq(Transcript));

        await FluentActions.Awaiting(() => Transcribe(host, request.Token))
            .Should().ThrowAsync<OperationCanceledException>();

        var row = host.Rows.Should().ContainSingle().Subject;
        row.Feature.Should().Be(AiFeature.VoiceTranscription);
        row.Outcome.Should().Be(AiOutcome.Succeeded);
        host.Providers.CallsTo(FakeProviders.DeepSeek).Should().Be(0);
    }

    [Theory]
    [InlineData(FakeProviders.Groq, AiFeature.VoiceTranscription)]
    [InlineData(FakeProviders.DeepSeek, AiFeature.VoiceParsing)]
    public async Task Transcribe_Provider500_RecordsFailedAndStillReturns503(string provider, AiFeature feature)
    {
        using var host = HealthyProviders();
        host.Providers.Reply(provider, "{}", HttpStatusCode.InternalServerError);

        var result = await Transcribe(host);

        result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(503);
        var row = host.Rows.Should().ContainSingle(r => r.Feature == feature).Subject;
        row.Outcome.Should().Be(AiOutcome.Failed);
        row.CostUsd.Should().Be(0m);
        row.CostIdr.Should().Be(0m);
    }

    [Fact]
    public async Task Match_Provider500_RecordsFailedAndStillReturns503()
    {
        using var host = HealthyProviders();
        host.Providers.Reply(FakeProviders.DeepSeek, "{}", HttpStatusCode.InternalServerError);

        var result = await Match(host);

        result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(503);
        host.Rows.Should().ContainSingle().Which.Outcome.Should().Be(AiOutcome.Failed);
    }

    [Fact]
    public async Task Transcribe_WhenTheUsageWriteThrows_StillReturnsTheResultAndLogsAnError()
    {
        using var host = HealthyProviders();
        host.Database.BeforeSave = _ => throw new InvalidOperationException("database is down");

        var result = await Transcribe(host);

        var response = result.Should().BeOfType<OkObjectResult>().Which.Value
            .Should().BeOfType<VoiceOrderResponse>().Subject;
        response.Transcript.Should().Be(Transcript);
        response.Items.Should().ContainSingle();
        host.Logs.At(LogLevel.Error).Should().HaveCount(2);
        host.Logs.Text.Should().NotContainAny(
            Transcript, "semen", AiTestHost.GroqKey, AiTestHost.DeepSeekKey);
    }

    private sealed class NoMatches : IVoiceProductMatcher
    {
        public Task<IReadOnlyList<VoiceMatchCandidate>> MatchAsync(
            string spokenName, int limit = 5, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<VoiceMatchCandidate>>([]);
    }
}
