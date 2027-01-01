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
        var tally = Tally("stopped", new() { Asked = new() { [1] = 5, [2] = 1 } }, new() { RecipeId = 1, ItemId = 10, GainedNq = 1, GainedHq = 2 }, new() { RecipeId = 2, ItemId = 20, GainedNq = 3 });
        Cart.CrossOff(list, tally.Made);
        Assert.Equal((2, 0), (list[0].Remaining, list[1].Remaining));
    }

    private static CraftTally Tally(string state, CraftNotes notes, params RunItem[] items) => CraftTally.Of(new() { State = state, Items = [.. items] }, notes);

    [Fact]
    public void ARunThatGaveUpIsNotCrossedOff()
    {
        var tally = Tally("completed", new() { Asked = new() { [1] = 5, [2] = 2 } }, new() { RecipeId = 1, ItemId = 10, Name = "Sword", GainedNq = 2 }, new() { RecipeId = 2, ItemId = 20, Name = "Shield", Skipped = true });
        Assert.Equal(new() { [1] = 2 }, tally.Made);
        Assert.Equal(["Sword", "Shield"], tally.Short);
    }

    [Fact]
    public void IngredientsUsedUpByAnotherRecipeCountOnlyWhenTheyWereMade()
    {
        CraftNotes notes = new() { Asked = new() { [1] = 5, [3] = 1 }, Has = new() { [10] = 0 } };
        var tally = Tally("completed", notes, new() { RecipeId = 1, ItemId = 10, Name = "Ingot" }, new() { RecipeId = 3, ItemId = 40, GainedHq = 1 });
        Assert.Equal(["Ingot"], tally.Short);
        foreach (var now in new[] { 2, 5, 0 }) notes.Count(_ => now);
        tally = Tally("completed", notes, new() { RecipeId = 1, ItemId = 10 }, new() { RecipeId = 3, ItemId = 40, GainedHq = 1 });
        Assert.Equal(new() { [1] = 5, [3] = 1 }, tally.Made);
        Assert.Empty(tally.Short);
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("stopped")]
    public void WhatCameInCountsAsMadeEvenWhenItLeftTheBagAgain(string state)
    {
        CraftNotes notes = new() { Asked = new() { [5] = 120 }, Has = new() { [30] = 3 } };
        foreach (int? now in new int?[] { 3, 50, null, 103, 0, 20 }) notes.Count(_ => now); // Handed in a hundred on the way.
        var tally = Tally(state, notes, new RunItem { RecipeId = 5, ItemId = 30, GainedNq = 17 });
        Assert.Equal(new() { [5] = 120 }, tally.Made);
        Assert.Empty(tally.Short);
    }

    [Fact]
    public void TwoRecipesForTheSameItemShareWhatWasMade()
    {
        var tally = Tally("stopped", new() { Asked = new() { [1] = 3, [2] = 3 } }, new() { RecipeId = 1, ItemId = 10, GainedNq = 4 }, new() { RecipeId = 2, ItemId = 10, GainedNq = 4 });
        Assert.Equal(new() { [1] = 3, [2] = 1 }, tally.Made);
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
        var json = GatherBuddyMessages.CraftRequest([new() { RecipeId = 7, Quantity = 3, Made = 1 }, new() { RecipeId = 8, Quantity = 1, Made = 1 }], new(false));
        Assert.Equal("""{"name":"KittyKart","recipes":[{"recipeId":7,"items":2}],"skipIfEnough":true,"skipFinalIfEnough":false,"useAllHq":false}""", json);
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
    public void TheShippedChangelogHasThisVersion() => Assert.Contains(ReleaseNotes.LoadEmbedded(), e => e.Version == new Version(0, 3, 0, 0) && e.Lines.Count > 0);
}
