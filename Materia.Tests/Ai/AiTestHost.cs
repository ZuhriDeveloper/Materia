using System.Net;
using System.Security.Claims;
using System.Text;
using Materia.Application.Contracts.Ai;
using Materia.Application.Contracts.Purchasing;
using Materia.Application.Contracts.Sales;
using Materia.Application.Contracts.Stores;
using Materia.Infrastructure.Ai;
using Materia.Infrastructure.Persistence;
using Materia.Infrastructure.Persistence.Projections;
using Materia.Infrastructure.Purchasing;
using Materia.Infrastructure.Sales;
using Materia.Infrastructure.Stores;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Materia.Tests.Ai;

/// <summary>
/// One HTTP request's worth of the real AI services, credential provider, recorder and claim-based
/// store resolution. Only the providers (HTTP) and the database write are replaced.
/// </summary>
internal sealed class AiTestHost : IDisposable
{
    public const string GroqKey = "gsk-secret-groq";
    public const string DeepSeekKey = "sk-secret-deepseek";
    public const string AnthropicKey = "sk-ant-secret";

    private readonly ServiceProvider _root;
    private readonly IServiceScope _request;

    public Guid? StoreId { get; }
    public FakeProviders Providers { get; } = new();
    public FakeUsageDatabase Database { get; }
    public CapturingLoggerProvider Logs { get; } = new();

    public AiTestHost(
        Guid? storeId = null,
        bool noStore = false,
        AiSettings? settings = null,
        IReadOnlyDictionary<string, string?>? keys = null,
        FakeUsageDatabase? database = null,
        bool noHttpContext = false,
        params Claim[] claims)
    {
        StoreId = noStore ? null : storeId ?? Guid.NewGuid();
        Database = database ?? new FakeUsageDatabase();

        var allClaims = claims.ToList();
        if (StoreId is Guid id)
            allClaims.Add(new Claim(StoreConstants.StoreClaimType, id.ToString()));

        var accessor = new HttpContextAccessorStub(noHttpContext
            ? null
            : new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(allClaims, "Test")),
            });

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(keys ?? new Dictionary<string, string?>
            {
                ["Groq:ApiKey"] = GroqKey,
                ["DeepSeek:ApiKey"] = DeepSeekKey,
                ["Anthropic:ApiKey"] = AnthropicKey,
            })
            .Build();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=unused;Database=unused")
            .Options;

        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(Logs));
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHttpContextAccessor>(accessor);
        services.AddSingleton<IHttpClientFactory>(Providers);
        services.AddSingleton(settings ?? Prices());
        services.AddScoped<ICurrentStore, CurrentStore>();
        services.AddScoped<AppDbContext>(sp =>
            new CapturingDbContext(options, sp.GetRequiredService<ICurrentStore>(), Database));
        services.AddScoped<IAiCredentialProvider, AiCredentialProvider>();
        services.AddScoped<IAiUsageRecorder, AiUsageRecorder>();
        services.AddScoped<IAudioTranscriptionService, GroqWhisperTranscriptionService>();
        services.AddScoped<IVoiceOrderParser, DeepSeekVoiceOrderParser>();
        services.AddScoped<IInvoiceOcrService, ClaudeInvoiceOcrService>();

        _root = services.BuildServiceProvider(validateScopes: true);
        _request = _root.CreateScope();
    }

    public T Get<T>() where T : notnull => _request.ServiceProvider.GetRequiredService<T>();

    public IAudioTranscriptionService Groq => Get<IAudioTranscriptionService>();
    public IVoiceOrderParser DeepSeek => Get<IVoiceOrderParser>();
    public IInvoiceOcrService Claude => Get<IInvoiceOcrService>();
    public List<AiUsageRecord> Rows => Database.Rows;

    public void Dispose()
    {
        _request.Dispose();
        _root.Dispose();
    }

    public static AiSettings Prices(
        decimal usdToIdr = 16_500m, decimal deepSeekOutput = 1.20m, decimal priceMultiplier = 1.5m) => new()
        {
            UsdToIdr = usdToIdr,
            PriceMultiplier = priceMultiplier,
            Prices = new Dictionary<string, AiModelPrice>
            {
                ["whisper-large-v3-turbo"] = new() { PerAudioHour = 0.04m, MinimumAudioSeconds = 10m },
                ["deepseek-v4-flash"] = new()
                {
                    InputPerMillion = 0.30m,
                    CachedInputPerMillion = 0.006m,
                    OutputPerMillion = deepSeekOutput,
                },
                ["claude-sonnet-4-6"] = new() { InputPerMillion = 3m, OutputPerMillion = 15m },
                ["claude-haiku-5-5"] = new() { InputPerMillion = 0.10m, OutputPerMillion = 0.50m },
            },
        };

    /// <summary>Plain property, unlike HttpContextAccessor whose AsyncLocal is shared by all instances.</summary>
    private sealed class HttpContextAccessorStub(HttpContext? context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }
}

/// <summary>Fake provider endpoints, answering by host and keeping what was sent.</summary>
internal sealed class FakeProviders : HttpMessageHandler, IHttpClientFactory
{
    public const string Groq = "api.groq.com";
    public const string DeepSeek = "api.deepseek.com";
    public const string Anthropic = "api.anthropic.com";

    private readonly Dictionary<string, Func<CancellationToken, HttpResponseMessage>> _replies = [];

    public List<(string Host, string Body)> Requests { get; } = [];

    public int CallsTo(string host) => Requests.Count(r => r.Host == host);

    public void Reply(string host, string json, HttpStatusCode status = HttpStatusCode.OK)
        => _replies[host] = _ =>
        {
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            // Keeps the Anthropic SDK's retry backoff out of the test run.
            response.Headers.Add("retry-after-ms", "1");
            return response;
        };

    /// <summary>The caller gives up while the provider is working, and then the reply arrives.</summary>
    public void ReplyAfterCancelling(
        string host, CancellationTokenSource caller, string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        Reply(host, json, status);
        var reply = _replies[host];
        _replies[host] = ct =>
        {
            caller.Cancel();
            ct.ThrowIfCancellationRequested();
            return reply(ct);
        };
    }

    public void Fail(string host, Func<CancellationToken, Exception> failure)
        => _replies[host] = ct => throw failure(ct);

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var host = request.RequestUri!.Host;
        Requests.Add((host, request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken)));
        return _replies[host](cancellationToken);
    }
}

internal sealed class FakeUsageDatabase
{
    public List<AiUsageRecord> Rows { get; } = [];

    /// <summary>Runs in place of the write; throw or block here to simulate a broken database.</summary>
    public Func<CancellationToken, Task>? BeforeSave { get; set; }
}

/// <summary>The real model and change tracker, with the write captured instead of sent to PostgreSQL.</summary>
internal sealed class CapturingDbContext(
    DbContextOptions<AppDbContext> options, ICurrentStore currentStore, FakeUsageDatabase database)
    : AppDbContext(options, currentStore)
{
    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        if (database.BeforeSave is not null)
            await database.BeforeSave(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        var added = ChangeTracker.Entries<AiUsageRecord>()
            .Where(e => e.State == EntityState.Added)
            .Select(e => e.Entity)
            .ToList();
        database.Rows.AddRange(added);
        ChangeTracker.AcceptAllChanges();
        return added.Count;
    }
}

internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

    public IEnumerable<string> At(LogLevel level)
        => Entries.Where(e => e.Level == level).Select(e => e.Message);

    /// <summary>Everything a log sink could show, including exception text.</summary>
    public string Text => string.Join('\n', Entries.Select(e => $"{e.Message} {e.Exception}"));

    public ILogger CreateLogger(string categoryName) => new Logger(this);

    public void Dispose() { }

    private sealed class Logger(CapturingLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => owner.Entries.Add((logLevel, formatter(state, exception), exception));
    }
}

/// <summary>Provider response bodies in the shapes the real APIs document.</summary>
internal static class ProviderReplies
{
    public static string Groq(string text = "dua sak semen", string duration = "25.0")
        => $$"""{"text":"{{text}}","duration":{{duration}}}""";

    public static string DeepSeek(
        string content = """{"items":[{"name":"semen","quantity":2,"unit":"sak"}]}""",
        int cached = 100, int uncached = 300, int output = 500)
        => $$$"""
            {"choices":[{"message":{"content":{{{System.Text.Json.JsonSerializer.Serialize(content)}}}}}],
             "usage":{"prompt_tokens":{{{cached + uncached}}},"prompt_cache_hit_tokens":{{{cached}}},
                      "prompt_cache_miss_tokens":{{{uncached}}},"completion_tokens":{{{output}}}}}
            """;

    public static string Claude(
        string text = """{"supplierName":"PT Semen","items":[]}""",
        string? usage = """{"input_tokens":1000,"output_tokens":200}""")
        => $$$"""
            {"id":"msg_1","type":"message","role":"assistant","model":"claude-sonnet-4-6",
             "content":[{"type":"text","text":{{{System.Text.Json.JsonSerializer.Serialize(text)}}}}],
             "stop_reason":"end_turn","stop_sequence":null{{{(usage is null ? "" : $",\"usage\":{usage}")}}}}
            """;
}
