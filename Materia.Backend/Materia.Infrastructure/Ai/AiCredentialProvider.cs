using Materia.Application.Contracts.Ai;
using Materia.Application.Contracts.Stores;
using Microsoft.Extensions.Configuration;

namespace Materia.Infrastructure.Ai;

public class AiCredentialProvider(IConfiguration configuration, ICurrentStore currentStore)
    : IAiCredentialProvider
{
    public string GetApiKey(AiProvider provider)
    {
        if (currentStore.StoreIdOrNull is null)
            throw new InvalidOperationException("AI features require a store, but no store is in scope.");

        var setting = provider switch
        {
            AiProvider.Groq => "Groq:ApiKey",
            AiProvider.DeepSeek => "DeepSeek:ApiKey",
            AiProvider.Anthropic => "Anthropic:ApiKey",
            _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
        };

        var apiKey = configuration[setting];
        return string.IsNullOrWhiteSpace(apiKey)
            ? throw new InvalidOperationException($"{setting} is not configured.")
            : apiKey;
    }
}
