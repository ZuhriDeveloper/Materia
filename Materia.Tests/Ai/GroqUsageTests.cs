using System.Net;
using FluentAssertions;
using Materia.Application.Contracts.Ai;
using Microsoft.Extensions.Logging;

namespace Materia.Tests.Ai;

public class GroqUsageTests
{
    private static Task<string> Transcribe(AiTestHost host, CancellationToken ct = default)
        => host.Groq.TranscribeAsync([1, 2, 3], "audio/webm", ct);

    [Fact]
    public async Task Transcribe_AsksForVerboseJsonSoTheDurationComesBack()
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.Groq, ProviderReplies.Groq());

        var transcript = await Transcribe(host);

        transcript.Should().Be("dua sak semen");
        host.Providers.Requests.Single().Body.Should().Contain("verbose_json");
    }

    [Theory]
    [InlineData("""{"text":"a","duration":4.0}""", 4, 10)]
    [InlineData("""{"text":"a","duration":25}""", 25, 25)]
    [InlineData("""{"text":"a","duration":"25.0"}""", 25, 25)]
    [InlineData("""{"text":"a","segments":[{"end":7.0},{"end":31.0}]}""", 31, 31)]
    public async Task Transcribe_RecordsMeasuredSecondsAndBillsAtLeastTen(string reply, int stored, int billed)
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.Groq, reply);

        await Transcribe(host);

        var row = host.Rows.Should().ContainSingle().Subject;
        row.Feature.Should().Be(AiFeature.VoiceTranscription);
        row.Provider.Should().Be(AiProvider.Groq);
        row.Model.Should().Be("whisper-large-v3-turbo");
        row.Outcome.Should().Be(AiOutcome.Succeeded);
        row.AudioSeconds.Should().Be(stored);
        row.CostUsd.Should().Be(billed * 0.04m / 3600m);
        host.Logs.At(LogLevel.Warning).Should().BeEmpty();
        row.InputTokens.Should().BeNull();
    }

    [Theory]
    [InlineData("""{"text":"a"}""")]
    [InlineData("""{"text":"a","duration":null,"segments":[]}""")]
    [InlineData("""{"text":"a","duration":-5}""")]
    [InlineData("""{"text":"a","duration":100000000}""")]   // would not fit the column
    [InlineData("not json")]
    public async Task Transcribe_WithoutAUsableDuration_AssumesTenSecondsAndWarns(string reply)
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.Groq, reply);

        await Transcribe(host);

        var row = host.Rows.Should().ContainSingle().Subject;
        row.Outcome.Should().Be(AiOutcome.Succeeded);
        row.AudioSeconds.Should().Be(10m);
        host.Logs.At(LogLevel.Warning).Should().ContainSingle().Which.Should().Contain("duration");
    }

    [Fact]
    public async Task Transcribe_ParsesAStringDurationInvariantly()
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("id-ID");
        try
        {
            using var host = new AiTestHost();
            host.Providers.Reply(FakeProviders.Groq, """{"text":"a","duration":"12.5"}""");

            await Transcribe(host);

            host.Rows.Single().AudioSeconds.Should().Be(12.5m);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Transcribe_ErrorStatus_RecordsAFailedCallAndStillThrows(HttpStatusCode status)
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.Groq, """{"error":"boom"}""", status);

        await FluentActions.Awaiting(() => Transcribe(host))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage($"*{(int)status}*");

        var row = host.Rows.Should().ContainSingle().Subject;
        row.Outcome.Should().Be(AiOutcome.Failed);
        row.CostUsd.Should().Be(0m);
        row.CostIdr.Should().Be(0m);
    }

    public static TheoryData<Exception> TransportFailures => new()
    {
        new HttpRequestException("connection reset"),
        new TaskCanceledException("timed out"),
    };

    [Theory]
    [MemberData(nameof(TransportFailures))]
    public async Task Transcribe_NoResponse_RecordsUnknownAndRethrowsTheSameException(Exception failure)
    {
        using var host = new AiTestHost();
        host.Providers.Fail(FakeProviders.Groq, _ => failure);

        var thrown = await FluentActions.Awaiting(() => Transcribe(host)).Should().ThrowAsync<Exception>();

        thrown.Which.Should().BeSameAs(failure);
        var row = host.Rows.Should().ContainSingle().Subject;
        row.Outcome.Should().Be(AiOutcome.Unknown);
        row.CostUsd.Should().Be(0m);
    }

    [Fact]
    public async Task Transcribe_CancelledWhileWaiting_RecordsTheFullCostAndThenStops()
    {
        using var host = new AiTestHost();
        using var request = new CancellationTokenSource();
        host.Providers.ReplyAfterCancelling(FakeProviders.Groq, request, ProviderReplies.Groq(duration: "25.0"));

        await FluentActions.Awaiting(() => Transcribe(host, request.Token))
            .Should().ThrowAsync<OperationCanceledException>();

        var row = host.Rows.Should().ContainSingle().Subject;
        row.Outcome.Should().Be(AiOutcome.Succeeded);
        row.CostUsd.Should().Be(25 * 0.04m / 3600m);
        host.Logs.At(LogLevel.Error).Should().BeEmpty();
    }

    [Fact]
    public async Task Transcribe_AlreadyCancelled_SendsAndRecordsNothing()
    {
        using var host = new AiTestHost();

        await FluentActions.Awaiting(() => Transcribe(host, new CancellationToken(canceled: true)))
            .Should().ThrowAsync<OperationCanceledException>();

        host.Providers.Requests.Should().BeEmpty();
        host.Rows.Should().BeEmpty();
    }
}
