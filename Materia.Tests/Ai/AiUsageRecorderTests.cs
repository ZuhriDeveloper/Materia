using System.Security.Claims;
using FluentAssertions;
using Materia.Application.Contracts.Ai;
using Materia.Application.Contracts.Sales;
using Materia.Application.Contracts.Stores;
using Materia.Infrastructure;
using Materia.Infrastructure.Ai;
using Materia.Infrastructure.Persistence;
using Materia.Infrastructure.Persistence.Projections;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Materia.Tests.Ai;

public class AiUsageRecorderTests
{
    private static readonly AiUsageEntry Entry = new(
        AiFeature.VoiceParsing, AiProvider.DeepSeek, "deepseek-v4-flash", AiOutcome.Succeeded,
        InputTokens: 300, CachedInputTokens: 100, OutputTokens: 500);

    private static Task Record(AiTestHost host, AiUsageEntry? entry = null)
        => host.Get<IAiUsageRecorder>().RecordAsync(entry ?? Entry);

    [Fact]
    public async Task Record_SavesTheCallAgainstTheCallersStore()
    {
        using var host = new AiTestHost(claims:
        [
            new Claim(ClaimTypes.NameIdentifier, "user-7"),
            new Claim(ClaimTypes.Email, "kasir@toko.test"),
            new Claim("fullName", "Siti Kasir"),
        ]);
        var before = DateTime.UtcNow;

        await Record(host);

        var row = host.Rows.Should().ContainSingle().Subject;
        row.Id.Should().NotBeEmpty();
        row.StoreId.Should().Be(host.StoreId!.Value);
        row.UserId.Should().Be("user-7");
        row.UserName.Should().Be("Siti Kasir");
        row.Feature.Should().Be(AiFeature.VoiceParsing);
        row.Provider.Should().Be(AiProvider.DeepSeek);
        row.Model.Should().Be("deepseek-v4-flash");
        row.Outcome.Should().Be(AiOutcome.Succeeded);
        row.InputTokens.Should().Be(300);
        row.CachedInputTokens.Should().Be(100);
        row.OutputTokens.Should().Be(500);
        row.AudioSeconds.Should().BeNull();
        row.CostUsd.Should().Be(0.0006906m);
        row.CostIdr.Should().Be(0.0006906m * 16_500m);
        row.PriceIdr.Should().Be(0.0006906m * 16_500m * 1.5m);
        row.OccurredAt.Kind.Should().Be(DateTimeKind.Utc);
        row.OccurredAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.UtcNow);
    }

    [Theory]
    [InlineData(ClaimTypes.Email, "kasir@toko.test")]
    [InlineData(ClaimTypes.NameIdentifier, "user-7")]
    public async Task Record_UserName_FallsBackLikeTheControllers(string claimType, string value)
    {
        using var host = new AiTestHost(claims: [new Claim(claimType, value)]);

        await Record(host);

        host.Rows.Single().UserName.Should().Be(value);
    }

    [Fact]
    public async Task Record_WithoutAnHttpContext_StillSavesForTheAmbientStore()
    {
        var storeId = Guid.NewGuid();
        using var host = new AiTestHost(noStore: true, noHttpContext: true);
        using var scope = Materia.Infrastructure.Stores.StoreScope.Begin(storeId);

        await Record(host);

        var row = host.Rows.Should().ContainSingle().Subject;
        row.StoreId.Should().Be(storeId);
        row.UserId.Should().BeNull();
        row.UserName.Should().Be("unknown");
    }

    [Fact]
    public async Task Record_ChangingAPriceLater_LeavesExistingRowsAlone()
    {
        var database = new FakeUsageDatabase();
        using (var before = new AiTestHost(database: database))
            await Record(before);
        using (var after = new AiTestHost(database: database, settings: AiTestHost.Prices(deepSeekOutput: 2.40m)))
            await Record(after);

        database.Rows.Select(r => r.CostUsd).Should().Equal(0.0006906m, 0.0012906m);
    }

    [Fact]
    public async Task Record_ChangingTheMultiplierLater_LeavesExistingRowsAlone()
    {
        var database = new FakeUsageDatabase();
        using (var before = new AiTestHost(database: database))
            await Record(before);
        using (var after = new AiTestHost(database: database, settings: AiTestHost.Prices(priceMultiplier: 1.25m)))
            await Record(after);

        database.Rows.Select(row => row.PriceIdr).Should().Equal(11.3949m * 1.5m, 11.3949m * 1.25m);
        database.Rows.Select(row => row.CostIdr).Should().Equal(11.3949m, 11.3949m);
    }

    [Theory]
    [InlineData(AiOutcome.Failed)]
    [InlineData(AiOutcome.Unknown)]
    public async Task Record_CallThatDidNotSucceed_HasNoPrice(AiOutcome outcome)
    {
        using var host = new AiTestHost();

        await Record(host, Entry with { Outcome = outcome });

        host.Rows.Single().PriceIdr.Should().Be(0m);
    }

    [Fact]
    public async Task Record_WhenTheDatabaseWriteThrows_DoesNotThrowAndLogsEveryField()
    {
        using var host = new AiTestHost(claims: [new Claim("fullName", "Siti Kasir")]);
        host.Database.BeforeSave = _ => throw new DbUpdateException("database is down");

        await FluentActions.Awaiting(() => Record(host)).Should().NotThrowAsync();

        var error = host.Logs.At(LogLevel.Error).Should().ContainSingle().Subject;
        error.Should().ContainAll(
            host.StoreId!.Value.ToString(), "Siti Kasir", "VoiceParsing", "DeepSeek", "deepseek-v4-flash",
            "Succeeded", "300", "100", "500", "0.0006906");
        // Re-entering the row under its own id cannot charge twice if the write did reach the database.
        error.Should().MatchRegex("Id=(?!00000000)[0-9a-f]{8}-[0-9a-f-]{27} StoreId=");
    }

    [Fact]
    public async Task Record_WhenTheCostCannotBeCalculated_StillLogsWhoMadeTheCall()
    {
        // Large enough together to overflow decimal.
        using var host = new AiTestHost(
            settings: AiTestHost.Prices(usdToIdr: 1_000_000m), claims: [new Claim("fullName", "Siti Kasir")]);

        await Record(host, new AiUsageEntry(
            AiFeature.VoiceTranscription, AiProvider.Groq, "whisper-large-v3-turbo", AiOutcome.Succeeded,
            AudioSeconds: decimal.MaxValue));

        host.Rows.Should().BeEmpty();
        host.Logs.At(LogLevel.Error).Should().ContainSingle()
            .Which.Should().ContainAll(host.StoreId!.Value.ToString(), "Siti Kasir");
    }

    [Fact]
    public async Task Record_WhenTheWriteHangs_GivesUpOnItsOwnTimeout()
    {
        using var host = new AiTestHost();
        host.Database.BeforeSave = ct => Task.Delay(Timeout.Infinite, ct);

        var recording = Record(host);
        var finished = await Task.WhenAny(recording, Task.Delay(TimeSpan.FromSeconds(30)));

        finished.Should().BeSameAs(recording);
        await recording;
        host.Rows.Should().BeEmpty();
        host.Logs.At(LogLevel.Error).Should().ContainSingle();
    }

    [Fact]
    public async Task Record_WithoutAnExchangeRate_SavesUsdAndLogsAnError()
    {
        using var host = new AiTestHost(settings: AiTestHost.Prices(usdToIdr: 0));

        await Record(host);

        var row = host.Rows.Single();
        row.CostUsd.Should().Be(0.0006906m);
        row.CostIdr.Should().Be(0m);
        row.PriceIdr.Should().Be(0m);
        host.Logs.At(LogLevel.Error).Should().ContainSingle().Which.Should().Contain("UsdToIdr");
    }

    [Fact]
    public async Task Record_ModelWithoutAPrice_SavesZeroCostAndLogsAnError()
    {
        using var host = new AiTestHost();

        await Record(host, Entry with { Model = "new-model" });

        var row = host.Rows.Single();
        row.CostUsd.Should().Be(0m);
        row.CostIdr.Should().Be(0m);
        host.Logs.At(LogLevel.Error).Should().ContainSingle().Which.Should().Contain("new-model");
    }

    // ── Table mapping, tenant isolation and configuration ────────────────────

    private static AppDbContext Model(AiTestHost host) => host.Get<AppDbContext>();

    [Fact]
    public void Model_MapsTheUsageTableAsSpecified()
    {
        using var host = new AiTestHost();
        var entity = Model(host).Model.FindEntityType(typeof(AiUsageRecord))!;
        string Column(string name) => entity.FindProperty(name)!.GetColumnType();

        entity.GetTableName().Should().Be("AiUsageRecords");
        Column(nameof(AiUsageRecord.Feature)).Should().Be("character varying(30)");
        Column(nameof(AiUsageRecord.Outcome)).Should().Be("character varying(20)");
        Column(nameof(AiUsageRecord.Provider)).Should().StartWith("character varying");
        Column(nameof(AiUsageRecord.Model)).Should().StartWith("character varying");
        Column(nameof(AiUsageRecord.AudioSeconds)).Should().Be("numeric(10,2)");
        Column(nameof(AiUsageRecord.CostUsd)).Should().Be("numeric(18,8)");
        Column(nameof(AiUsageRecord.CostIdr)).Should().Be("numeric(18,4)");
        Column(nameof(AiUsageRecord.PriceIdr)).Should().Be("numeric(18,4)");
        entity.FindProperty(nameof(AiUsageRecord.PriceIdr))!.IsNullable.Should().BeFalse();
        Column(nameof(AiUsageRecord.OccurredAt)).Should().Be("timestamp with time zone");
        entity.GetIndexes().Should().ContainSingle()
            .Which.Properties.Select(p => p.Name).Should().Equal("StoreId", "OccurredAt");
    }

    [Fact]
    public void Model_FiltersUsageRowsByTheCurrentStore()
    {
        using var host = new AiTestHost();

        var sql = Model(host).AiUsageRecords.ToQueryString();

        sql.Should().Contain("\"StoreId\" =").And.Contain(host.StoreId!.Value.ToString());
    }

    [Fact]
    public void AddInfrastructure_BindsPricesAndResolvesTheRecorder()
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(RepositoryRoot(), "Materia.Backend", "Materia.WebApi", "appsettings.json"))
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var settings = scope.ServiceProvider.GetRequiredService<AiSettings>();

        settings.UsdToIdr.Should().Be(18_500m);
        settings.Prices.Should().BeEquivalentTo(AiTestHost.Prices().Prices);
        // Server-side only: the committed file must not carry it.
        configuration.GetSection("Ai:PriceMultiplier").Exists().Should().BeFalse();
        scope.ServiceProvider.GetRequiredService<IAiUsageRecorder>().Should().BeOfType<AiUsageRecorder>();
        scope.ServiceProvider.GetRequiredService<IAiCredentialProvider>().Should().BeOfType<AiCredentialProvider>();
        scope.ServiceProvider.GetRequiredService<IAudioTranscriptionService>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<IVoiceOrderParser>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<Materia.Application.Contracts.Purchasing.IInvoiceOcrService>()
            .Should().NotBeNull();
    }

    [Theory]
    [InlineData("Production", "claude-sonnet-4-6")]
    [InlineData("Development", "claude-haiku-5-5")]
    public void ShippedConfiguration_PicksAPricedInvoiceScanModelPerEnvironment(string environment, string model)
    {
        var webApi = Path.Combine(RepositoryRoot(), "Materia.Backend", "Materia.WebApi");
        var settings = BindAiSettings(new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(webApi, "appsettings.json"))
            .AddJsonFile(Path.Combine(webApi, $"appsettings.{environment}.json"), optional: true)
            .Build());

        settings.InvoiceScanModel.Should().Be(model);
        settings.Prices.Should().ContainKey(model);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void AddInfrastructure_WithoutAnInvoiceScanModel_UsesSonnet(string? model)
    {
        var settings = BindAiSettings(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:InvoiceScanModel"] = model })
            .Build());

        settings.InvoiceScanModel.Should().Be("claude-sonnet-4-6");
    }

    private static AiSettings BindAiSettings(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<AiSettings>();
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("", 1)]      // what an unset variable in the compose file becomes
    [InlineData("1,5", 1)]   // Indonesian decimal comma
    [InlineData("0", 1)]
    [InlineData("-1.5", 1)]
    [InlineData("1.5", 0)]
    public void AddInfrastructure_WarnsOnceWhenThereIsNoPriceMultiplier(string? multiplier, int warnings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:PriceMultiplier"] = multiplier })
            .Build();
        var logs = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(logs));
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();

        for (var call = 0; call < 3; call++)
        {
            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<AiSettings>();
        }

        logs.At(LogLevel.Warning).Where(message => message.Contains("PriceMultiplier"))
            .Should().HaveCount(warnings);
    }

    internal static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Materia.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Materia.slnx not found.");
    }
}
