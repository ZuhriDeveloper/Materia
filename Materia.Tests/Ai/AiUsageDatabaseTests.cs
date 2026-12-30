using FluentAssertions;
using Materia.Application.Contracts.Ai;
using Materia.Application.Contracts.Stores;
using Materia.Infrastructure.Ai;
using Materia.Infrastructure.Persistence;
using Materia.Infrastructure.Persistence.Projections;
using Materia.Infrastructure.Stores;
using Materia.Tests.Database;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Materia.Tests.Ai;

/// <summary>The usage table on a real PostgreSQL server.</summary>
public class AiUsageDatabaseTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string PreviousMigration = "20260727040045_AddProductAliases";
    private const string UsageMigration = "20261230093506_AddAiUsage";

    private readonly string _database = DockerFactAttribute.CanRun ? postgres.NewDatabase() : string.Empty;

    private ServiceProvider Services() => new ServiceCollection()
        .AddLogging()
        .AddHttpContextAccessor()
        .AddSingleton(AiTestHost.Prices())
        .AddScoped<ICurrentStore, CurrentStore>()
        .AddScoped<IAiUsageRecorder, AiUsageRecorder>()
        .AddDbContext<AppDbContext>(o => o.UseNpgsql(_database))
        .BuildServiceProvider(validateScopes: true);

    [DockerFact]
    public async Task Migration_UpgradesAnExistingDatabase_AndCanBeRolledBackAndReapplied()
    {
        await using var services = Services();
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync(PreviousMigration);
        context.Roles.Add(new IdentityRole("Existing"));
        await context.SaveChangesAsync();
        var tablesBefore = await Tables(context);

        await context.Database.MigrateAsync();
        (await context.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        (await Tables(context)).Should().BeEquivalentTo([.. tablesBefore, "AiUsageRecords"]);

        await migrator.MigrateAsync(PreviousMigration);
        (await Tables(context)).Should().BeEquivalentTo(tablesBefore);

        await context.Database.MigrateAsync();
        (await context.Database.GetAppliedMigrationsAsync()).Should().Contain(UsageMigration);
        (await context.AiUsageRecords.CountAsync()).Should().Be(0);
        (await context.Roles.CountAsync(r => r.Name == "Existing")).Should().Be(1);
    }

    [DockerFact]
    public async Task Recorder_SavesRowsThatReadBackPerStore()
    {
        var (storeA, storeB) = (Guid.NewGuid(), Guid.NewGuid());
        await using var services = Services();
        await using (var scope = services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();

        await Record(services, storeA, new AiUsageEntry(
            AiFeature.VoiceParsing, AiProvider.DeepSeek, "deepseek-v4-flash", AiOutcome.Succeeded,
            InputTokens: 300, CachedInputTokens: 100, OutputTokens: 500));
        await Record(services, storeB, new AiUsageEntry(
            AiFeature.VoiceTranscription, AiProvider.Groq, "whisper-large-v3-turbo", AiOutcome.Succeeded,
            AudioSeconds: 12.345m));

        var parsing = (await Read(services, storeA)).Should().ContainSingle().Subject;
        parsing.StoreId.Should().Be(storeA);
        parsing.Feature.Should().Be(AiFeature.VoiceParsing);
        parsing.Provider.Should().Be(AiProvider.DeepSeek);
        parsing.Outcome.Should().Be(AiOutcome.Succeeded);
        parsing.InputTokens.Should().Be(300);
        parsing.CachedInputTokens.Should().Be(100);
        parsing.OutputTokens.Should().Be(500);
        parsing.AudioSeconds.Should().BeNull();
        parsing.CostUsd.Should().Be(0.0006906m);
        parsing.CostIdr.Should().Be(11.3949m);
        parsing.PriceIdr.Should().Be(17.0924m); // 17.09235, rounded by the column
        parsing.OccurredAt.Kind.Should().Be(DateTimeKind.Utc);
        parsing.OccurredAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));

        var transcription = (await Read(services, storeB)).Should().ContainSingle().Subject;
        transcription.StoreId.Should().Be(storeB);
        transcription.AudioSeconds.Should().Be(12.35m);
        transcription.InputTokens.Should().BeNull();
    }

    private static async Task Record(ServiceProvider services, Guid storeId, AiUsageEntry entry)
    {
        using var store = StoreScope.Begin(storeId);
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAiUsageRecorder>().RecordAsync(entry);
    }

    private static async Task<List<AiUsageRecord>> Read(ServiceProvider services, Guid storeId)
    {
        using var store = StoreScope.Begin(storeId);
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .AiUsageRecords.AsNoTracking().ToListAsync();
    }

    private static Task<List<string>> Tables(AppDbContext context) => context.Database
        .SqlQuery<string>($"SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public'")
        .ToListAsync();
}
