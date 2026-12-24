using System;
using System.Collections.Generic;
using System.Linq;

namespace KittyKart.Core;

[Serializable]
public sealed class SavedList
{
    public string Name { get; set; } = "";
    public List<CartEntry> Entries { get; set; } = [];
}

/// <summary>
/// All of your own lists. The open one lives in its own collection, which everything else works on, and the rest wait in
/// here with their progress. Nothing needs saving by hand.
/// </summary>
[Serializable]
public sealed class ListBook
{
    public const string FirstName = "My list";
    public const int LongestName = 40;

    /// <summary>The open list's name.</summary>
    public string Name { get; set; } = FirstName;

    /// <summary>The lists that aren't open, the last used one first.</summary>
    public List<SavedList> Others { get; set; } = [];

    /// <summary>Puts the open list away and starts an empty one.</summary>
    public void StartNew(List<CartEntry> open, string name)
    {
        this.PutAway(open);
        this.Name = this.Free(name);
    }

    public void Open(List<CartEntry> open, SavedList list)
    {
        if (!this.Others.Remove(list)) return;
        this.PutAway(open);
        open.AddRange(list.Entries);
        this.Name = list.Name;
    }

    public void Rename(string name)
    {
        this.Name = ""; // A list can't clash with itself.
        this.Name = this.Free(name);
    }

    /// <summary>Deletes the open list and goes back to the one used before it.</summary>
    public void DeleteOpen(List<CartEntry> open)
    {
        open.Clear();
        if (this.Others.FirstOrDefault() is { } last) this.Open(open, last);
        else this.Name = FirstName;
    }

    /// <summary>Keeps what's still to be made on somebody else's list. Saving it again replaces the earlier copy.</summary>
    /// <returns>False when there was nothing left to make.</returns>
    public bool KeepCopy(string name, IEnumerable<CartEntry> entries)
    {
        var left = entries.Where(e => !e.Done).Select(e => new CartEntry { RecipeId = e.RecipeId, ItemId = e.ItemId, Quantity = e.Quantity, Made = e.Made }).ToList();
        if (left.Count == 0) return false;
        this.Others.RemoveAll(l => Same(l.Name, name));
        this.Others.Insert(0, new SavedList { Name = this.Free(name), Entries = left });
        return true;
    }

    private void PutAway(List<CartEntry> open)
    {
        // An empty list has nothing worth keeping.
        if (open.Count > 0) this.Others.Insert(0, new SavedList { Name = this.Name, Entries = [.. open] });
        this.Name = "";
        open.Clear();
    }

    /// <summary>Tidies a name, and adds a number when it's taken.</summary>
    private string Free(string name)
    {
        name = name.Trim();
        if (name.Length == 0) name = FirstName;
        if (name.Length > LongestName) name = name[..LongestName].Trim();
        var free = name;
        for (var i = 2; Same(free, this.Name) || this.Others.Any(l => Same(l.Name, free)); i++) free = $"{name} ({i})";
        return free;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);
}
