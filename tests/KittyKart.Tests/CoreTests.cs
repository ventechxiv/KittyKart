using System.Numerics;
using KittyKart.Core;

namespace KittyKart.Tests;

public class CoreTests
{
    [Fact]
    public void AddingTheSameThingMakesMoreOfIt()
    {
        var list = new List<CartEntry>();
        Cart.Add(list, 1, 10, 3);
        Cart.Add(list, 1, 10, 2);
        Assert.Equal(5, Assert.Single(list).Quantity);
        list[0].Made = 5;
        Cart.Add(list, 1, 10, 2);
        Assert.Equal((2, 0), (list[0].Quantity, list[0].Made));
    }

    [Fact]
    public void AStoppedRunCrossesOffOnlyWhatWasMade()
    {
        var list = new List<CartEntry> { new() { RecipeId = 1, Quantity = 5 }, new() { RecipeId = 2, Quantity = 1 } };
        Cart.CrossOff(list, new RunReply { State = "stopped", Items = [new() { RecipeId = 1, GainedNq = 1, GainedHq = 2 }, new() { RecipeId = 2, GainedNq = 3 }] });
        Assert.Equal((2, 0), (list[0].Remaining, list[1].Remaining));
    }

    [Fact]
    public void AFinishedRunCrossesOffIngredientsThatGotUsedUpButNotSkippedOnes()
    {
        var list = new List<CartEntry> { new() { RecipeId = 1, Quantity = 5 }, new() { RecipeId = 2, Quantity = 1 } };
        Cart.CrossOff(list, new RunReply { State = "completed", Items = [new() { RecipeId = 1 }, new() { RecipeId = 2, Skipped = true }] });
        Assert.Equal((0, 1), (list[0].Remaining, list[1].Remaining));
    }

    [Theory]
    [InlineData(100u, 0)]
    [InlineData(200u, -175)]
    [InlineData(95u, 40)]
    public void MapCoordinatesSurviveARoundTrip(uint size, int offset)
    {
        foreach (var map in new[] { 1f, 12.5f, 21.4f, 30f })
            Assert.Equal(map, MapMath.ToMap(MapMath.ToWorld(map, size, offset), size, offset), 0.001);
        Assert.Equal(-offset, MapMath.ToWorld(1 + (41f / (size / 100f) / 2), size, offset), 0.01);
    }

    [Fact]
    public void NearbySightingsBecomeOneSpotBiggestFirst()
    {
        var spots = MapMath.Group([new(30, 30), new(10, 10), new(10.5f, 10), new(11, 10)], 2);
        Assert.Equal([(new Vector2(10.5f, 10), 3), (new Vector2(30, 30), 1)], spots);
        Assert.Empty(MapMath.Group([], 2));
    }

    [Fact]
    public void RequestsUseTheNamesGatherBuddyExpects()
    {
        var json = GatherBuddyMessages.CraftRequest([new() { RecipeId = 7, Quantity = 3, Made = 1 }, new() { RecipeId = 8, Quantity = 1, Made = 1 }], new(false, true, false));
        Assert.Equal("""{"name":"KittyKart","recipes":[{"recipeId":7,"items":2}],"skipIfEnough":true,"skipFinalIfEnough":false,"useAllHq":false,"repair":true,"extractMateria":false}""", json);
        Assert.Equal("""{"name":"KittyKart","items":[{"itemId":5,"quantity":9}],"gilOnly":true}""", GatherBuddyMessages.VendorRequest([new() { ItemId = 5, Required = 9, Missing = 4 }]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("oops")]
    [InlineData("""{"ok":false,"error":"no"}""")]
    public void BadAnswersAreNeverOk(string? json)
    {
        var reply = GatherBuddyMessages.Read<PlanReply>(json);
        Assert.False(reply.Ok);
        Assert.NotNull(reply.Error);
    }

    [Fact]
    public void TheShippedChangelogHasThisVersion() => Assert.Contains(ReleaseNotes.LoadEmbedded(), e => e.Version == new Version(0, 1, 0, 0) && e.Lines.Count > 0);
}
