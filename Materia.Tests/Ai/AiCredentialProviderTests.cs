using FluentAssertions;
using Materia.Application.Contracts.Ai;
using Materia.Infrastructure.Ai;

namespace Materia.Tests.Ai;

public class AiCredentialProviderTests
{
    [Theory]
    [InlineData(AiProvider.Groq, AiTestHost.GroqKey)]
    [InlineData(AiProvider.DeepSeek, AiTestHost.DeepSeekKey)]
    [InlineData(AiProvider.Anthropic, AiTestHost.AnthropicKey)]
    public void GetApiKey_ReadsTheExistingConfigurationName(AiProvider provider, string expected)
    {
        using var host = new AiTestHost();

        host.Get<IAiCredentialProvider>().GetApiKey(provider).Should().Be(expected);
    }

    private static Task Call(AiTestHost host, AiProvider provider) => provider switch
    {
        AiProvider.Groq => host.Groq.TranscribeAsync([1, 2, 3], "audio/webm"),
        AiProvider.DeepSeek => host.DeepSeek.ParseAsync("dua sak semen"),
        _ => host.Claude.ScanAsync([1, 2, 3], "image/png"),
    };

    [Theory]
    [InlineData(AiProvider.Groq, "")]
    [InlineData(AiProvider.Groq, "   ")]
    [InlineData(AiProvider.Groq, null)]
    [InlineData(AiProvider.DeepSeek, "")]
    [InlineData(AiProvider.DeepSeek, null)]
    [InlineData(AiProvider.Anthropic, "")]
    [InlineData(AiProvider.Anthropic, "   ")]
    [InlineData(AiProvider.Anthropic, null)]
    public async Task BlankKey_MakesNoHttpCallAndRecordsNothing(AiProvider provider, string? key)
    {
        using var host = new AiTestHost(keys: new Dictionary<string, string?> { [$"{provider}:ApiKey"] = key });

        await FluentActions.Awaiting(() => Call(host, provider))
            .Should().ThrowAsync<InvalidOperationException>();

        host.Providers.Requests.Should().BeEmpty();
        host.Rows.Should().BeEmpty();
    }

    [Theory]
    [InlineData(AiProvider.Groq)]
    [InlineData(AiProvider.DeepSeek)]
    [InlineData(AiProvider.Anthropic)]
    public async Task NoStoreInScope_MakesNoHttpCallAndDoesNotLeakTheKey(AiProvider provider)
    {
        using var host = new AiTestHost(noStore: true);

        var failure = await FluentActions.Awaiting(() => Call(host, provider))
            .Should().ThrowAsync<InvalidOperationException>();

        failure.Which.ToString().Should().NotContainAny(
            AiTestHost.GroqKey, AiTestHost.DeepSeekKey, AiTestHost.AnthropicKey);
        host.Providers.Requests.Should().BeEmpty();
        host.Rows.Should().BeEmpty();
    }

    [Fact]
    public void OnlyTheCredentialProviderReadsTheKeys()
    {
        var backend = Path.Combine(AiUsageRecorderTests.RepositoryRoot(), "Materia.Backend");
        string[] settings = ["Groq:ApiKey", "DeepSeek:ApiKey", "Anthropic:ApiKey"];

        var readers = Directory.EnumerateFiles(backend, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(file => settings.Any(File.ReadAllText(file).Contains))
            .Select(Path.GetFileName);

        readers.Should().Equal("AiCredentialProvider.cs");
    }
}
