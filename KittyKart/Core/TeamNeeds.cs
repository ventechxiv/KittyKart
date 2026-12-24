using System;
using System.Collections.Generic;
using System.Linq;

namespace KittyKart.Core;

public sealed record Ingredient(uint ItemId, int Amount);

public sealed record RecipeInfo(uint RecipeId, uint ItemId, int Yield, IReadOnlyList<Ingredient> Ingredients);

/// <param name="Crafted">Made along the way, like ingots, rather than fetched.</param>
public sealed record Need(uint ItemId, int Required, int Have, bool Crafted)
{
    public int Missing => Math.Max(0, this.Required - this.Have);
}

/// <summary>What a group still needs together. Everybody gets the same answer, because it only uses what's shared.</summary>
public sealed class TeamNeeds(Func<uint, RecipeInfo?> byRecipe, Func<uint, RecipeInfo?> byItem)
{
    /// <summary>Everything that could go into the list. This is what each player reports having.</summary>
    public HashSet<uint> Everything(IEnumerable<CartEntry> entries)
    {
        var found = new HashSet<uint>();
        var todo = new Stack<RecipeInfo>(entries.Where(e => !e.Done).Select(e => byRecipe(e.RecipeId)).OfType<RecipeInfo>());
        while (todo.TryPop(out var recipe))
            foreach (var i in recipe.Ingredients)
                if (found.Add(i.ItemId) && byItem(i.ItemId) is { } inner) todo.Push(inner);
        return found;
    }

    /// <param name="stock">How many of an item everybody has together.</param>
    public List<Need> Of(IEnumerable<CartEntry> entries, Func<uint, int> stock)
    {
        var wanted = new Dictionary<uint, long>();
        var steps = new Dictionary<uint, int>();
        foreach (var entry in entries.Where(e => !e.Done))
            if (byRecipe(entry.RecipeId) is { } recipe) Use(recipe, entry.Remaining);

        // The items with the most crafting steps go first, so an item's total is final before it's broken down.
        var needs = new List<Need>();
        var seen = new HashSet<uint>();
        while (wanted.Count > 0)
        {
            var id = wanted.Keys.MaxBy(this.StepsOf(steps));
            wanted.Remove(id, out var amount);
            if (!seen.Add(id)) continue;
            var required = (int)Math.Min(amount, int.MaxValue);
            var need = new Need(id, required, stock(id), byItem(id) != null);
            needs.Add(need);
            if (need.Missing > 0 && byItem(id) is { } inner) Use(inner, need.Missing);
        }

        return needs;

        void Use(RecipeInfo recipe, long items)
        {
            var crafts = (items + recipe.Yield - 1) / recipe.Yield;
            foreach (var i in recipe.Ingredients) wanted[i.ItemId] = wanted.GetValueOrDefault(i.ItemId) + (crafts * i.Amount);
        }
    }

    private Func<uint, int> StepsOf(Dictionary<uint, int> known)
    {
        return Steps;

        int Steps(uint id)
        {
            if (known.TryGetValue(id, out var steps)) return steps;
            known[id] = 0; // Stops at recipes that lead back to themselves.
            return known[id] = byItem(id) is { Ingredients.Count: > 0 } recipe ? 1 + recipe.Ingredients.Max(i => Steps(i.ItemId)) : 0;
        }
    }
}
