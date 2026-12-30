using System.Reflection;
using System.Security.Claims;
using FluentAssertions;
using Materia.Application.Contracts.Inventory;
using Materia.Application.Contracts.Stores;
using Materia.Application.DTOs.Inventory;
using Materia.Infrastructure.Inventory;
using Materia.Infrastructure.Sales;
using Materia.Infrastructure.Stores;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;

namespace Materia.Tests.Inventory;

/// <summary>
/// Two stores share one API and one Redis. A cashier must only ever see their own store's
/// catalog, regardless of which store warmed the cache first.
///
/// The cache, the voice matcher, and the claim-based store resolution are the real classes.
/// Only Redis and the product read model are replaced with in-memory stand-ins.
/// </summary>
public class ProductSearchCacheStoreIsolationTests
{
    private const string SharedBarcode = "8991234567890";

    private static readonly Guid StoreA = Guid.NewGuid();
    private static readonly Guid StoreB = Guid.NewGuid();

    private static readonly ProductDto CementAtStoreA = Product("Semen Tiga Roda 50kg", 65_000m, SharedBarcode);
    private static readonly ProductDto CementAtStoreB = Product("Semen Tiga Roda 50kg", 72_000m, SharedBarcode);
    private static readonly ProductDto PlywoodAtStoreB = Product("Triplek 9mm", 135_000m);

    private readonly IConnectionMultiplexer _redis = InMemoryRedis.Create();
    private readonly Dictionary<Guid, ProductDto[]> _productsByStore = new()
    {
        [StoreA] = [CementAtStoreA],
        [StoreB] = [CementAtStoreB, PlywoodAtStoreB],
    };

    // ── Controls: the stand-ins behave, so a failure below is the cache's doing ───────

    [Fact]
    public async Task Search_WhenCacheIsCold_ReturnsOwnCatalog()
    {
        var results = await RequestFrom(StoreB).Cache.SearchAsync(string.Empty, 25);

        results.Select(p => p.Id).Should().BeEquivalentTo([CementAtStoreB.Id, PlywoodAtStoreB.Id]);
    }

    [Fact]
    public async Task Search_WhenSameStoreSearchesAgain_IsServedFromCache()
    {
        await RequestFrom(StoreA).Cache.SearchAsync(string.Empty, 25);
        var second = RequestFrom(StoreA);

        var results = await second.Cache.SearchAsync(string.Empty, 25);

        results.Select(p => p.Id).Should().Equal(CementAtStoreA.Id);
        second.Products.LoadCount.Should().Be(0);
    }

    // ── Isolation: store A warms the cache, then store B uses the PoS ─────────────────

    [Fact]
    public async Task Search_AfterAnotherStoreWarmedCache_ReturnsOwnCatalog()
    {
        await RequestFrom(StoreA).Cache.SearchAsync(string.Empty, 25);

        var results = await RequestFrom(StoreB).Cache.SearchAsync(string.Empty, 25);

        results.Select(p => p.Id).Should().BeEquivalentTo([CementAtStoreB.Id, PlywoodAtStoreB.Id]);
    }

    [Fact]
    public async Task Search_ByBarcodeBothStoresSell_ReturnsOwnPrice()
    {
        await RequestFrom(StoreA).Cache.SearchAsync(SharedBarcode, 1);

        var results = await RequestFrom(StoreB).Cache.SearchAsync(SharedBarcode, 1);

        results.Should().ContainSingle().Which.SalePrice.Should().Be(CementAtStoreB.SalePrice);
    }

    [Fact]
    public async Task VoiceMatch_AfterAnotherStoreWarmedCache_ReturnsOwnPrice()
    {
        await RequestFrom(StoreA).Cache.SearchAsync(string.Empty, 25);

        var candidates = await new VoiceProductMatcher(RequestFrom(StoreB).Cache)
            .MatchAsync("semen tiga roda");

        candidates.Should().ContainSingle().Which.SalePrice.Should().Be(CementAtStoreB.SalePrice);
    }

    [Fact]
    public async Task Invalidate_ReloadsOwnCatalogAndKeepsOtherStoresCached()
    {
        await RequestFrom(StoreA).Cache.SearchAsync(string.Empty, 25);
        await RequestFrom(StoreB).Cache.SearchAsync(string.Empty, 25);

        await RequestFrom(StoreA).Cache.InvalidateAsync();

        var requestA = RequestFrom(StoreA);
        var requestB = RequestFrom(StoreB);
        await requestA.Cache.SearchAsync(string.Empty, 25);
        await requestB.Cache.SearchAsync(string.Empty, 25);
        requestA.Products.LoadCount.Should().Be(1);
        requestB.Products.LoadCount.Should().Be(0);
    }

    // ── Fixture ───────────────────────────────────────────────────────────────────────

    /// <summary>Scoped services for one HTTP request by a cashier of <paramref name="storeId"/>.</summary>
    private (RedisProductSearchCache Cache, StoreScopedProducts Products) RequestFrom(Guid storeId)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(StoreConstants.StoreClaimType, storeId.ToString())], "Test"));
        var currentStore = new CurrentStore(new HttpContextAccessorStub(user));
        var products = new StoreScopedProducts(_productsByStore, currentStore);

        return (new RedisProductSearchCache(
            _redis, products, currentStore, NullLogger<RedisProductSearchCache>.Instance), products);
    }

    private static ProductDto Product(string name, decimal price, string? barcode = null) =>
        new(Guid.NewGuid(), name, null, "sak", price, barcode, true, "test", DateTime.UtcNow,
            null, null, [], [], []);

    /// <summary>Plain property, unlike HttpContextAccessor whose AsyncLocal is shared by all instances.</summary>
    private sealed class HttpContextAccessorStub(ClaimsPrincipal user) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = new DefaultHttpContext { User = user };
    }

    /// <summary>Mirrors the per-store query filter on the real read model.</summary>
    private sealed class StoreScopedProducts(
        IReadOnlyDictionary<Guid, ProductDto[]> productsByStore, ICurrentStore currentStore)
        : IProductQueryRepository
    {
        public int LoadCount { get; private set; }

        public Task<PagedResult<ProductDto>> GetPagedAsync(
            int page, int pageSize, bool? isActive, string? search = null, Guid? categoryId = null,
            CancellationToken ct = default)
        {
            LoadCount++;
            var items = productsByStore[currentStore.StoreId];
            return Task.FromResult(new PagedResult<ProductDto>(items, items.Length, page, pageSize));
        }

        public Task<ProductDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<ProductDto>> GetAllAsync(
            bool? isActive, string? search = null, Guid? categoryId = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(
            IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> ExistsByNameAsync(string name, Guid? excludeId = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> ExistsByBarcodeAsync(string barcode, Guid? excludeId = null, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Key/value subset of Redis. A proxy because the StackExchange.Redis interfaces have
    /// hundreds of members; any call outside the subset throws instead of passing silently.
    /// </summary>
    public class InMemoryRedis : DispatchProxy
    {
        private readonly Dictionary<string, RedisValue> _values = [];
        private IDatabase? _database;

        public static IConnectionMultiplexer Create()
        {
            var multiplexer = Create<IConnectionMultiplexer, InMemoryRedis>();
            ((InMemoryRedis)(object)multiplexer)._database = Create<IDatabase, InMemoryRedis>();
            return multiplexer;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            nameof(IConnectionMultiplexer.GetDatabase) => _database,
            nameof(IDatabase.StringGetAsync) when args![0] is RedisKey key
                => Task.FromResult(_values.GetValueOrDefault(key.ToString(), RedisValue.Null)),
            nameof(IDatabase.StringSetAsync) when args![0] is RedisKey key => Set(key, (RedisValue)args[1]!),
            nameof(IDatabase.KeyDeleteAsync) when args![0] is RedisKey key
                => Task.FromResult(_values.Remove(key.ToString())),
            _ => throw new NotSupportedException($"Redis call '{method?.Name}' is not faked."),
        };

        private Task<bool> Set(RedisKey key, RedisValue value)
        {
            _values[key.ToString()] = value;
            return Task.FromResult(true);
        }
    }
}
