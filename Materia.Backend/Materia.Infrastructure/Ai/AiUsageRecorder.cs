using System.Security.Claims;
using Materia.Application.Contracts.Ai;
using Materia.Application.Contracts.Stores;
using Materia.Application.Services;
using Materia.Infrastructure.Persistence;
using Materia.Infrastructure.Persistence.Projections;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Materia.Infrastructure.Ai;

/// <summary>
/// Writes usage rows through its own scope and <see cref="AppDbContext"/>, so saving one neither
/// flushes nor is affected by whatever the request's context is tracking.
/// </summary>
public class AiUsageRecorder(
    IServiceScopeFactory scopeFactory,
    ICurrentStore currentStore,
    IHttpContextAccessor httpContextAccessor,
    AiSettings settings,
    ILogger<AiUsageRecorder> logger) : IAiUsageRecorder
{
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(5);

    public async Task RecordAsync(AiUsageEntry entry)
    {
        AiUsageRecord? record = null;
        try
        {
            // Kept before pricing, so that a failure there still logs whose call it was.
            record = ToRecord(entry);
            SetCost(record, entry);

            using var timeout = new CancellationTokenSource(WriteTimeout);
            await using var scope = scopeFactory.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.AiUsageRecords.Add(record);
            await context.SaveChangesAsync(timeout.Token);
        }
        catch (Exception ex)
        {
            // The provider has already been paid and the user is waiting for the result, so keep
            // every field in the log for the row to be reconstructed from. Reuse the logged Id: a
            // write that timed out may still have been committed, and must not be charged twice.
            logger.LogError(ex,
                "Failed to save AI usage. Id={Id} StoreId={StoreId} UserId={UserId} UserName={UserName} "
                + "Feature={Feature} Provider={Provider} Model={Model} Outcome={Outcome} "
                + "InputTokens={InputTokens} CachedInputTokens={CachedInputTokens} "
                + "OutputTokens={OutputTokens} AudioSeconds={AudioSeconds} "
                + "CostUsd={CostUsd} CostIdr={CostIdr} PriceIdr={PriceIdr} OccurredAt={OccurredAt:O}",
                record?.Id, record?.StoreId, record?.UserId, record?.UserName,
                entry.Feature, entry.Provider, entry.Model, entry.Outcome,
                entry.InputTokens, entry.CachedInputTokens,
                entry.OutputTokens, entry.AudioSeconds,
                record?.CostUsd, record?.CostIdr, record?.PriceIdr, record?.OccurredAt);
        }
    }

    private AiUsageRecord ToRecord(AiUsageEntry entry)
    {
        var user = httpContextAccessor.HttpContext?.User;

        return new AiUsageRecord
        {
            Id = Guid.NewGuid(),
            StoreId = currentStore.StoreId,
            UserId = user?.FindFirstValue(ClaimTypes.NameIdentifier),
            // Same fallback order as the controllers' CurrentUser.
            UserName =
                user?.FindFirstValue("fullName") is { Length: > 0 } fullName ? fullName :
                user?.FindFirstValue(ClaimTypes.Email) ??
                user?.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown",
            Feature = entry.Feature,
            Provider = entry.Provider,
            Model = entry.Model,
            Outcome = entry.Outcome,
            InputTokens = entry.InputTokens,
            CachedInputTokens = entry.CachedInputTokens,
            OutputTokens = entry.OutputTokens,
            AudioSeconds = entry.AudioSeconds,
            OccurredAt = DateTime.UtcNow,
        };
    }

    private void SetCost(AiUsageRecord record, AiUsageEntry entry)
    {
        var cost = AiCostCalculator.Calculate(entry, settings);
        if (entry.Outcome == AiOutcome.Succeeded)
            ReportMissingPricing(entry.Model);

        record.CostUsd = cost.Usd;
        record.CostIdr = cost.Idr;
        record.PriceIdr = cost.PriceIdr;
    }

    private void ReportMissingPricing(string model)
    {
        if (!settings.Prices.ContainsKey(model))
            logger.LogError("No price is configured for model {Model}; its cost is recorded as 0.", model);
        else if (settings.UsdToIdr <= 0m)
            logger.LogError("Ai:UsdToIdr is missing or invalid; the rupiah cost is recorded as 0.");
    }
}
