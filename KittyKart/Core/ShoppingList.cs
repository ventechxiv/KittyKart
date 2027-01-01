using System;
using System.Collections.Generic;
using System.Linq;

namespace KittyKart.Core;

/// <summary>The list the kitty is working on: your own, or one shared with friends.</summary>
public interface IShoppingList
{
    IReadOnlyList<CartEntry> Entries { get; }

    /// <summary>What everybody still needs together, or null on your own list, where GatherBuddy Reborn plans it.</summary>
    IReadOnlyList<PlanMaterial>? TeamMaterials { get; }

    /// <summary>True for things this player is getting.</summary>
    bool IsMine(uint itemId);

    /// <summary>False until the bag has been counted at or after this time. After a trip, an old count would miss what it got.</summary>
    bool CountedSince(DateTime when);

    void CraftingStarted();
    /// <summary>The crafting run ended.</summary>
    /// <param name="made">How many it made, by recipe.</param>
    void CrossOff(IReadOnlyDictionary<uint, int> made);
}

public sealed class OwnList(List<CartEntry> entries) : IShoppingList
{
    public IReadOnlyList<CartEntry> Entries => entries;
    public IReadOnlyList<PlanMaterial>? TeamMaterials => null;
    public bool IsMine(uint itemId) => true;
    public bool CountedSince(DateTime when) => true;
    public void CraftingStarted() { }
    public void CrossOff(IReadOnlyDictionary<uint, int> made) => Cart.CrossOff(entries, made);
}
