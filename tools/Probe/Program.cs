using System;
using System.Diagnostics;
using System.Linq;
using KittyKart.Core;
using KittyKart.Data;
using Lumina;
using Lumina.Excel.Sheets;

// dotnet run -- <path to sqpack> [item name...]
var game = new GameData(args[0]);
var watch = Stopwatch.StartNew();
var lookup = new ItemLookup(game.Excel);
Console.WriteLine($"Built in {watch.Elapsed.TotalSeconds:0.0} s");
var items = game.GetExcelSheet<Item>()!;
foreach (var name in args.Skip(1))
{
    if (items.FirstOrDefault(i => i.Name.ExtractText().Equals(name, StringComparison.OrdinalIgnoreCase)) is not { RowId: > 0 } item) { Console.WriteLine($"?? {name}"); continue; }
    var origin = lookup.Find(item.RowId);
    Console.WriteLine($"\n{name} [{item.RowId}] gil: {(origin.SoldForGil ? origin.GilPrice : "no")}");
    foreach (var m in origin.Monsters) Console.WriteLine($"  {m.Name}: {string.Join("; ", m.Spots.Take(3).Select(s => $"{s.Zone} ({s.MapPosition.X:0.0}, {s.MapPosition.Y:0.0}) x{s.Sightings} world {s.WorldPosition}"))}");
    foreach (var n in origin.Notes) Console.WriteLine($"  - {n}");
}

// Every raw ingredient in the game: how many have no known source?
var made = game.GetExcelSheet<Recipe>()!.Where(r => r.ItemResult.RowId > 0).ToList();
var makeable = made.Select(r => r.ItemResult.RowId).ToHashSet();
var gathered = game.GetExcelSheet<GatheringItem>()!.Select(g => g.Item.RowId).ToHashSet();
var raw = made.SelectMany(r => r.Ingredient.Zip(r.AmountIngredient).Where(i => i.Second > 0 && i.First.RowId > 0).Select(i => i.First.RowId)).Distinct().Where(i => !makeable.Contains(i) && !gathered.Contains(i)).ToList();
var origins = raw.ToDictionary(i => i, lookup.Find);
var blank = origins.Where(o => !o.Value.SoldForGil && o.Value.Monsters.Count == 0 && o.Value.Notes.Count == 0).Select(o => o.Key).ToList();
Console.WriteLine($"\nRaw ingredients that aren't mined or logged: {raw.Count}; gil {origins.Count(o => o.Value.SoldForGil)}, overworld monsters {origins.Count(o => o.Value.Monsters.Count > 0)}, notes only {origins.Count(o => !o.Value.SoldForGil && o.Value.Monsters.Count == 0 && o.Value.Notes.Count > 0)}, no source {blank.Count}");
Console.WriteLine("No source: " + string.Join(", ", blank.Take(40).Select(i => items.GetRow(i).Name.ExtractText())));
Console.WriteLine("Special currency left unnamed: " + origins.Count(o => o.Value.Notes.Any(n => n.Contains("a special currency"))));
var fish = raw.Concat(gathered).Concat(made.SelectMany(r => r.Ingredient.Select(i => i.RowId))).Distinct().Where(i => i != 0 && !makeable.Contains(i) && items.GetRowOrDefault(i)?.ItemUICategory.RowId == 47).ToDictionary(i => i, lookup.Find);
Console.WriteLine($"Seafood ingredients: {fish.Count}; catchable {fish.Count(f => f.Value.Fish != null)} (spear {fish.Count(f => f.Value.Fish?.Spear == true)}, timed {fish.Count(f => f.Value.Fish?.Timed == true)}), needing bait no gil vendor sells {fish.Count(f => f.Value.Fish?.Baits.Any(b => !lookup.Find(b.ItemId).SoldForGil) == true)}");
Console.WriteLine("Not catchable: " + string.Join(", ", fish.Where(f => f.Value.Fish == null).Take(30).Select(f => items.GetRow(f.Key).Name.ExtractText())));
