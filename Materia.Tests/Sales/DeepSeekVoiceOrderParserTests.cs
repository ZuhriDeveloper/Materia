using FluentAssertions;
using Materia.Infrastructure.Sales;

namespace Materia.Tests.Sales;

/// <summary>
/// A malformed LLM reply must degrade to "no items found", never throw mid-sale.
/// </summary>
public class DeepSeekVoiceOrderParserTests
{
    [Fact]
    public void ParseItems_WithWellFormedResponse_ReturnsLines()
    {
        const string json = """
            {"items":[
              {"name":"semen tiga roda","quantity":2,"unit":"sak"},
              {"name":"cat tembok putih","quantity":5,"unit":"liter"}
            ]}
            """;

        var items = DeepSeekVoiceOrderParser.ParseItems(json);

        items.Should().HaveCount(2);
        items[0].SpokenName.Should().Be("semen tiga roda");
        items[0].Quantity.Should().Be(2m);
        items[0].Unit.Should().Be("sak");
        items[1].Quantity.Should().Be(5m);
    }

    [Fact]
    public void ParseItems_WithFractionalQuantity_IsPreserved()
    {
        var items = DeepSeekVoiceOrderParser.ParseItems(
            """{"items":[{"name":"pasir","quantity":2.5,"unit":"kubik"}]}""");

        items.Single().Quantity.Should().Be(2.5m);
    }

    [Fact]
    public void ParseItems_WithQuantityAsString_IsCoerced()
    {
        // Models sometimes emit the number as a string despite the schema.
        var items = DeepSeekVoiceOrderParser.ParseItems(
            """{"items":[{"name":"bata merah","quantity":"100","unit":"pcs"}]}""");

        items.Single().Quantity.Should().Be(100m);
    }

    [Theory]
    [InlineData("""{"items":[{"name":"bata merah"}]}""")]
    [InlineData("""{"items":[{"name":"bata merah","quantity":0}]}""")]
    [InlineData("""{"items":[{"name":"bata merah","quantity":-3}]}""")]
    [InlineData("""{"items":[{"name":"bata merah","quantity":"banyak"}]}""")]
    public void ParseItems_WithMissingOrInvalidQuantity_DefaultsToOne(string json)
    {
        DeepSeekVoiceOrderParser.ParseItems(json).Single().Quantity.Should().Be(1m);
    }

    [Fact]
    public void ParseItems_WithNullUnit_YieldsNull()
    {
        var items = DeepSeekVoiceOrderParser.ParseItems(
            """{"items":[{"name":"triplek","quantity":1,"unit":null}]}""");

        items.Single().Unit.Should().BeNull();
    }

    [Fact]
    public void ParseItems_SkipsEntriesWithoutAName()
    {
        var items = DeepSeekVoiceOrderParser.ParseItems(
            """{"items":[{"quantity":2,"unit":"sak"},{"name":"semen","quantity":1}]}""");

        items.Should().ContainSingle().Which.SpokenName.Should().Be("semen");
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"items":[]}""")]
    [InlineData("not json at all")]
    [InlineData("""{"items":"oops"}""")]
    [InlineData("""{"items":[{"name":""}]}""")]
    public void ParseItems_WithUnusableResponse_ReturnsEmptyWithoutThrowing(string json)
    {
        DeepSeekVoiceOrderParser.ParseItems(json).Should().BeEmpty();
    }
}
