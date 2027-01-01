using System;
using System.Collections.Generic;
using System.Linq;

namespace KittyKart.Core;

/// <summary>What a crafting run set out to do. Saved, so it can still be checked after a reload.</summary>
[Serializable]
public sealed class CraftNotes
{
    /// <summary>How many to make, by recipe.</summary>
    public Dictionary<uint, int> Asked { get; set; } = [];

    /// <summary>What each recipe makes.</summary>
    public Dictionary<uint, uint> Makes { get; set; } = [];

    /// <summary>How many the player had when last counted, by item.</summary>
    public Dictionary<uint, int> Has { get; set; } = [];

    /// <summary>How many came in since the start, by item.</summary>
    public Dictionary<uint, int> Gained { get; set; } = [];

    /// <summary>
    /// Counts what came in since the last time. Done all through the run, because things can leave the bag again: another
    /// recipe uses them, or GatherBuddy Reborn hands them in.
    /// </summary>
    /// <param name="onPlayer">Null when it can't be read right now.</param>
    /// <returns>True when something came in.</returns>
    public bool Count(Func<uint, int?> onPlayer)
    {
        var more = false;
        foreach (var (item, before) in this.Has.ToList())
        {
            if (onPlayer(item) is not { } now) continue;
            this.Has[item] = now;
            if (now <= before) continue;
            this.Gained[item] = this.Gained.GetValueOrDefault(item) + now - before;
            more = true;
        }

        return more;
    }
}

/// <param name="Made">How many were made, by recipe.</param>
/// <param name="Short">Names of what didn't all get made.</param>
public sealed record CraftTally(Dictionary<uint, int> Made, List<string> Short)
{
    /// <summary>
    /// GatherBuddy Reborn also says "completed" when it gives up, such as without a gearset or dark matter. And it doesn't
    /// look in the armoury chest, where new gear goes. So this goes by what came in.
    /// </summary>
    /// <param name="result">Without items when GatherBuddy Reborn lost the run. Then the notes are all there is.</param>
    public static CraftTally Of(RunReply result, CraftNotes notes)
    {
        var left = new Dictionary<uint, int>();
        var made = new Dictionary<uint, int>();
        var items = result.Items.Count > 0 ? result.Items : notes.Makes.Select(m => new RunItem { RecipeId = m.Key, ItemId = m.Value }).ToList();
        foreach (var item in items)
        {
            // Two recipes can make the same item, and each one that was made counts only once.
            if (!left.TryGetValue(item.ItemId, out var gained))
                gained = Math.Max(item.GainedNq + item.GainedHq, notes.Gained.GetValueOrDefault(item.ItemId));
            var count = Math.Min(gained, notes.Asked.GetValueOrDefault(item.RecipeId, gained));
            (left[item.ItemId], made[item.RecipeId]) = (gained - count, count);
        }

        var unfinished = items.Where(i => i.Skipped || made[i.RecipeId] < notes.Asked.GetValueOrDefault(i.RecipeId));
        return new CraftTally(made.Where(m => m.Value > 0).ToDictionary(m => m.Key, m => m.Value), unfinished.Select(i => i.Name).ToList());
    }
}
