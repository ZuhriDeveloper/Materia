using Materia.Application.Contracts.Ai;

namespace Materia.Infrastructure.Ai;

/// <summary>The single source of provider API keys; a per-store key would be resolved here.</summary>
public interface IAiCredentialProvider
{
    /// <summary>
    /// Call before every paid request. Throws <see cref="InvalidOperationException"/> when the key
    /// is blank or no store is in scope to charge the call to.
    /// </summary>
    string GetApiKey(AiProvider provider);
}
