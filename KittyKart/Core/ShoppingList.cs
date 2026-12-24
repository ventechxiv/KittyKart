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

    void CraftingStarted();
    void CrossOff(RunReply result);
}

public sealed class OwnList(List<CartEntry> entries) : IShoppingList
{
    public IReadOnlyList<CartEntry> Entries => entries;
    public IReadOnlyList<PlanMaterial>? TeamMaterials => null;
    public bool IsMine(uint itemId) => true;
    public void CraftingStarted() { }
    public void CrossOff(RunReply result) => Cart.CrossOff(entries, result);
}
