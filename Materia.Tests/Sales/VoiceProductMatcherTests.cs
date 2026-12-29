using FluentAssertions;
using Materia.Application.Contracts.Inventory;
using Materia.Application.Contracts.Sales;
using Materia.Infrastructure.Sales;

namespace Materia.Tests.Sales;

/// <summary>
/// The matcher is the answer to "the cashier never says the exact catalog name".
/// These cases mirror how a hardware-store cashier actually speaks.
/// </summary>
public class VoiceProductMatcherTests
{
    // ── Catalog fixture ───────────────────────────────────────────────────────

    private static ProductSearchResult P(
        string name, string baseUnit = "pcs", decimal price = 10_000m,
        string? barcode = null, params string[] aliases) =>
        new(Guid.NewGuid(), name, name[..Math.Min(8, name.Length)].ToUpperInvariant(),
            baseUnit, price, barcode,
            [new ProductUnitPrice(baseUnit, price)], null, aliases);

    private static readonly List<ProductSearchResult> Catalog =
    [
        P("Semen Tiga Roda 50kg", "sak", 65_000m, "8991234567890"),
        P("Semen Instan MU-380 40kg", "sak", 78_000m),
        P("Cat Tembok Avitex Putih 5L", "kaleng", 145_000m),
        P("Cat Tembok Avitex Biru 5L", "kaleng", 145_000m),
        P("Cat Kayu Avian Hitam 1L", "kaleng", 62_000m),
        P("Bata Merah Press", "pcs", 900m),
        P("Besi Beton Polos 8mm", "batang", 42_000m),
        P("Triplek 9mm 122x244", "lembar", 135_000m, aliases: "plywood"),
        P("Paku Beton 5cm", "kg", 25_000m),
        P("Keramik Roman 40x40 Putih", "dus", 68_000m),
    ];

    private static VoiceProductMatcher Matcher() =>
        new(new FakeCatalog(Catalog));

    private static async Task<IReadOnlyList<VoiceMatchCandidate>> MatchAsync(string spoken) =>
        await Matcher().MatchAsync(spoken);

    private static async Task<string?> TopNameAsync(string spoken) =>
        (await MatchAsync(spoken)).FirstOrDefault()?.Name;

    // ── Partial phrase: the core problem ──────────────────────────────────────

    [Theory]
    [InlineData("semen tiga roda", "Semen Tiga Roda 50kg")]
    [InlineData("cat tembok avitex putih", "Cat Tembok Avitex Putih 5L")]
    [InlineData("bata merah", "Bata Merah Press")]
    [InlineData("besi beton 8", "Besi Beton Polos 8mm")]
    [InlineData("keramik roman putih", "Keramik Roman 40x40 Putih")]
    public async Task Match_WithPartialSpokenPhrase_ResolvesToFullCatalogName(
        string spoken, string expected)
    {
        (await TopNameAsync(spoken)).Should().Be(expected);
    }

    // ── Typos from imperfect transcription ────────────────────────────────────

    [Theory]
    [InlineData("smen tiga roda", "Semen Tiga Roda 50kg")]
    [InlineData("cat tembok avitex biru", "Cat Tembok Avitex Biru 5L")]
    [InlineData("triplex 9mm", "Triplek 9mm 122x244")]
    public async Task Match_WithTypo_StillResolves(string spoken, string expected)
    {
        (await TopNameAsync(spoken)).Should().Be(expected);
    }

    // ── Word order and filler words ───────────────────────────────────────────

    [Fact]
    public async Task Match_IgnoresWordOrder()
    {
        (await TopNameAsync("avitex cat putih tembok"))
            .Should().Be("Cat Tembok Avitex Putih 5L");
    }

    [Fact]
    public async Task Match_TolerantOfPunctuation()
    {
        (await TopNameAsync("semen, tiga roda."))
            .Should().Be("Semen Tiga Roda 50kg");
    }

    // ── Distinguishing near-identical products ────────────────────────────────

    [Fact]
    public async Task Match_ColorWordSelectsTheRightVariantProduct()
    {
        (await TopNameAsync("cat tembok avitex biru"))
            .Should().Be("Cat Tembok Avitex Biru 5L");
    }

    [Fact]
    public async Task Match_DistinguishesSemenInstanFromSemenTigaRoda()
    {
        (await TopNameAsync("semen instan")).Should().Be("Semen Instan MU-380 40kg");
    }

    // ── Aliases: the learning mechanism ───────────────────────────────────────

    [Fact]
    public async Task Match_LearnedAlias_WinsWithMaxScore()
    {
        // "plywood" shares no meaningful characters with "Triplek" — fuzzy alone cannot do this.
        var top = (await MatchAsync("plywood")).First();

        top.Name.Should().Be("Triplek 9mm 122x244");
        top.Score.Should().Be(100);
        top.Strategy.Should().Be("alias");
    }

    [Fact]
    public async Task Match_WithoutAlias_SynonymIsNotFound()
    {
        // Documents the gap aliases exist to close: no alias for "rebar" is registered.
        var results = await MatchAsync("rebar");

        results.Should().NotContain(c => c.Name == "Besi Beton Polos 8mm");
    }

    // ── Exact identifiers ─────────────────────────────────────────────────────

    [Fact]
    public async Task Match_ExactBarcode_ScoresMax()
    {
        var top = (await MatchAsync("8991234567890")).First();

        top.Name.Should().Be("Semen Tiga Roda 50kg");
        top.Score.Should().Be(100);
        top.Strategy.Should().Be("barcode");
    }

    [Fact]
    public async Task Match_ExactName_ScoresMax()
    {
        var top = (await MatchAsync("Semen Tiga Roda 50kg")).First();

        top.Score.Should().Be(100);
        top.Strategy.Should().Be("name");
    }

    // ── Rejection: never guess ────────────────────────────────────────────────

    [Theory]
    [InlineData("xyz123 qwerty")]
    [InlineData("zzzzzzzz")]
    public async Task Match_WithUnrelatedPhrase_ReturnsNothing(string spoken)
    {
        (await MatchAsync(spoken)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Match_WithBlankPhrase_ReturnsNothing(string spoken)
    {
        (await MatchAsync(spoken)).Should().BeEmpty();
    }

    // ── Result shape ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Match_RespectsLimitAndOrdersByScoreDescending()
    {
        var results = await Matcher().MatchAsync("cat", limit: 2);

        results.Should().HaveCountLessThanOrEqualTo(2);
        results.Should().BeInDescendingOrder(c => c.Score);
    }

    [Fact]
    public async Task Match_AllReturnedCandidatesAreAboveTheFloor()
    {
        var results = await MatchAsync("semen");

        results.Should().NotBeEmpty();
        results.Should().OnlyContain(c => c.Score >= VoiceMatchConfidence.Floor);
    }

    [Fact]
    public async Task Match_CarriesPricingSoTheDialogCanShowIt()
    {
        var top = (await MatchAsync("semen tiga roda")).First();

        top.SalePrice.Should().Be(65_000m);
        top.BaseUnit.Should().Be("sak");
    }

    // ── Test double ───────────────────────────────────────────────────────────

    private sealed class FakeCatalog(IReadOnlyList<ProductSearchResult> items) : IProductSearchCache
    {
        public Task<IReadOnlyList<ProductSearchResult>> SearchAsync(
            string term, int limit, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ProductSearchResult>>(items.Take(limit).ToList());

        public Task InvalidateAsync(CancellationToken ct = default) => Task.CompletedTask;
    }
}
