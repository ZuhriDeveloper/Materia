namespace Materia.Application.Contracts.Ai;

/// <summary>
/// Records one provider call against the current store. Implementations never throw, and take no
/// cancellation token: a billed call must be recorded even if the request that made it is gone.
/// </summary>
public interface IAiUsageRecorder
{
    Task RecordAsync(AiUsageEntry entry);
}
