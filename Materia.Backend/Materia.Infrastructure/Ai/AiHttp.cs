using System.Net;
using Materia.Application.Contracts.Ai;

namespace Materia.Infrastructure.Ai;

internal static class AiHttp
{
    /// <summary>
    /// Sends a paid provider request. Once sent it is billed even if the caller gives up, so it is
    /// waited for regardless of <paramref name="ct"/>, up to the client's own timeout; callers check
    /// the token again after recording the usage. If no response comes back (timeout, dropped
    /// connection) the provider may still bill it, so <paramref name="unanswered"/> is recorded
    /// before the original exception continues to the caller.
    /// </summary>
    public static async Task<(HttpStatusCode Status, string Body)> SendMeteredAsync(
        this HttpClient http,
        HttpRequestMessage request,
        IAiUsageRecorder usageRecorder,
        AiUsageEntry unanswered,
        CancellationToken ct)
    {
        // Nothing has been sent yet, so there is nothing to record.
        ct.ThrowIfCancellationRequested();

        try
        {
            using var response = await http.SendAsync(request, CancellationToken.None);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(CancellationToken.None));
        }
        catch
        {
            await usageRecorder.RecordAsync(unanswered);
            throw;
        }
    }
}
