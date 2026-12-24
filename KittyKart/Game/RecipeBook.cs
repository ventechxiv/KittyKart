using System;
using System.Collections.Generic;
using System.Linq;
using KittyKart.Core;
using Lumina.Excel.Sheets;

namespace KittyKart.Game;

public sealed record RecipeChoice(uint RecipeId, uint JobId, string Job);

public sealed record Craftable(uint ItemId, string Name, uint Icon, IReadOnlyList<RecipeChoice> Recipes);

/// <summary>Everything that can be crafted, by name.</summary>
public sealed class RecipeBook
{
    private const uint FirstCraftingJob = 8;
    private readonly List<Craftable> all;
    private readonly Dictionary<uint, Craftable> byRecipe = [];
    private readonly Dictionary<uint, uint> byItem;
    private readonly Dictionary<uint, RecipeInfo> infos = [];

    public RecipeBook()
    {
        var jobs = Plugin.Data.GetExcelSheet<ClassJob>();
        this.all = Plugin.Data.GetExcelSheet<Recipe>().Where(r => r.ItemResult.RowId > 0 && r.ItemResult.IsValid && !r.ItemResult.Value.Name.IsEmpty)
            .GroupBy(r => r.ItemResult.RowId)
            .Select(g => new Craftable(g.Key, g.First().ItemResult.Value.Name.ExtractText(), g.First().ItemResult.Value.Icon,
                g.Select(r => new RecipeChoice(r.RowId, r.CraftType.RowId + FirstCraftingJob, jobs.GetRow(r.CraftType.RowId + FirstCraftingJob).Abbreviation.ExtractText())).DistinctBy(r => r.JobId).ToList()))
            .OrderBy(c => c.Name.Length).ThenBy(c => c.Name).ToList();
        foreach (var item in this.all)
        foreach (var recipe in item.Recipes)
            this.byRecipe[recipe.RecipeId] = item;
        this.byItem = this.all.ToDictionary(c => c.ItemId, c => c.Recipes.Min(r => r.RecipeId));
    }

    public Craftable? Of(uint recipeId) => this.byRecipe.GetValueOrDefault(recipeId);

    public RecipeInfo? Info(uint recipeId)
    {
        if (this.infos.TryGetValue(recipeId, out var known)) return known;
        if (Plugin.Data.GetExcelSheet<Recipe>().GetRowOrDefault(recipeId) is not { ItemResult.RowId: > 0 } recipe) return null;
        var ingredients = recipe.Ingredient.Zip(recipe.AmountIngredient).Where(i => i.First.RowId is > 0 and not uint.MaxValue && i.Second > 0).Select(i => new Ingredient(i.First.RowId, i.Second)).ToList();
        return this.infos[recipeId] = new RecipeInfo(recipeId, recipe.ItemResult.RowId, Math.Max(1, (int)recipe.AmountResult), ingredients);
    }

    /// <summary>How to make an item. The first recipe wins, so everybody on a shared list picks the same one.</summary>
    public RecipeInfo? For(uint itemId) => this.byItem.TryGetValue(itemId, out var recipe) ? this.Info(recipe) : null;

    /// <summary>Every word has to appear. Names that start with the search come first, then short names.</summary>
    public List<Craftable> Search(string text, int most)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        return this.all.Where(c => words.All(w => c.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderByDescending(c => c.Name.StartsWith(text.Trim(), StringComparison.CurrentCultureIgnoreCase)).Take(most).ToList();
    }
}
