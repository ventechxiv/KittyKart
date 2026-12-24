using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace KittyKart.Core;

/// <summary>One thing to make. <see cref="Made"/> grows as crafting runs finish.</summary>
[Serializable]
public sealed class CartEntry
{
    public const int Most = 9999;

    public uint RecipeId { get; set; }
    public uint ItemId { get; set; }
    public int Quantity { get; set; } = 1;
    public int Made { get; set; }

    public int Remaining => Math.Max(0, this.Quantity - this.Made);
    public bool Done => this.Remaining == 0;
}

/// <param name="CatchFish">False when the player wants to fish themselves, or can't fish automatically.</param>
public sealed record CraftOptions(bool UseHqIngredients, bool Repair, bool ExtractMateria, bool CatchFish = false);

public sealed record Bait(uint ItemId, string Name);

/// <summary>A fish that can be caught in the open world.</summary>
/// <param name="Timed">Only bites at certain times or in certain weather.</param>
/// <param name="Baits">Empty for spearfishing.</param>
public sealed record FishInfo(bool Spear, bool Timed, IReadOnlyList<Bait> Baits)
{
    /// <summary>Works in place of any bait, and never runs out.</summary>
    public const uint VersatileLure = 29717;
}

/// <summary>A place where a monster lives.</summary>
/// <param name="MapPosition">The X and Y shown on the in-game map.</param>
/// <param name="WorldPosition">The same place as world X and Z.</param>
public sealed record MonsterSpot(uint Territory, uint Map, string Zone, Vector2 MapPosition, Vector2 WorldPosition, int Sightings);

public sealed record Monster(uint NameId, string Name, IReadOnlyList<MonsterSpot> Spots);

/// <summary>Everything we know about where an item comes from.</summary>
/// <param name="Notes">Ready to show: duties, trades, ventures and so on.</param>
public sealed record ItemOrigin(bool SoldForGil, uint GilPrice, IReadOnlyList<Monster> Monsters, IReadOnlyList<string> Notes)
{
    public static readonly ItemOrigin Unknown = new(false, 0, [], []);

    /// <summary>Null when it isn't a fish, or when only special trips like ocean fishing have it.</summary>
    public FishInfo? Fish { get; init; }
}

/// <summary>Who fetches an ingredient, and how.</summary>
public enum Aisle { InBag, Buy, Gather, Hunt, Fish, FetchYourself }

public static class Cart
{
    /// <param name="cantFetch">Items that a shopping or fishing trip already failed to get.</param>
    public static Aisle AisleOf(PlanMaterial material, ItemOrigin origin, ICollection<uint> cantFetch, bool catchFish)
    {
        if (material.Missing <= 0) return Aisle.InBag;
        // Fish get their own trip, because they need bait first.
        if (material.VulcanGathers && material.Source != "Fish" && !cantFetch.Contains(material.ItemId)) return Aisle.Gather;
        if (material.VendorBuyable && origin.SoldForGil && !cantFetch.Contains(material.ItemId)) return Aisle.Buy;
        if (catchFish && material.VulcanGathers && origin.Fish != null && !cantFetch.Contains(material.ItemId)) return Aisle.Fish;
        return origin.Monsters.Count > 0 ? Aisle.Hunt : Aisle.FetchYourself;
    }

    /// <summary>Adding something that's already listed makes more of it.</summary>
    public static void Add(List<CartEntry> list, uint recipeId, uint itemId, int quantity)
    {
        quantity = Math.Clamp(quantity, 1, CartEntry.Most);
        var entry = list.Find(e => e.RecipeId == recipeId);
        if (entry == null)
        {
            list.Add(new CartEntry { RecipeId = recipeId, ItemId = itemId, Quantity = quantity });
            return;
        }

        if (entry.Done) (entry.Quantity, entry.Made) = (0, 0);
        entry.Quantity = Math.Min(CartEntry.Most, entry.Quantity + quantity);
    }

    /// <summary>Crosses off what a crafting run made.</summary>
    public static void CrossOff(List<CartEntry> list, RunReply result)
    {
        foreach (var item in result.Items)
        {
            if (list.Find(e => e.RecipeId == item.RecipeId) is not { } entry) continue;
            // Something made for this list can be used up by another recipe on it, so a finished run counts as all made.
            entry.Made = result.Completed && !item.Skipped
                ? entry.Quantity
                : Math.Min(entry.Quantity, entry.Made + item.GainedNq + item.GainedHq);
        }
    }
}

/// <summary>Turns map coordinates into world positions and back.</summary>
public static class MapMath
{
    public static float ToWorld(float map, uint sizeFactor, int offset)
    {
        var scale = sizeFactor / 100f;
        return ((((map - 1) * scale / 41f * 2048f) - 1024f) / scale) - offset;
    }

    public static float ToMap(float world, uint sizeFactor, int offset)
    {
        var scale = sizeFactor / 100f;
        return (41f / scale * ((((world + offset) * scale) + 1024f) / 2048f)) + 1;
    }

    /// <summary>Groups sightings that are close together. The biggest group comes first, each shown as its most central sighting.</summary>
    public static List<(Vector2 Position, int Sightings)> Group(IEnumerable<Vector2> sightings, float reach)
    {
        var groups = new List<List<Vector2>>();
        foreach (var at in sightings.OrderBy(p => p.X).ThenBy(p => p.Y))
        {
            var home = groups.Where(g => Vector2.Distance(Middle(g), at) <= reach).MinBy(g => Vector2.Distance(Middle(g), at));
            if (home == null) groups.Add([at]);
            else home.Add(at);
        }

        return groups.Select(g => (g.MinBy(p => Vector2.Distance(p, Middle(g))), g.Count)).OrderByDescending(g => g.Count).ToList();
    }

    private static Vector2 Middle(List<Vector2> points) => points.Aggregate(Vector2.Zero, (sum, p) => sum + p) / points.Count;
}
