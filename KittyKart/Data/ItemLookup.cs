using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using KittyKart.Core;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using LuminaSupplemental.Excel.Model;
using LuminaSupplemental.Excel.Services;

namespace KittyKart.Data;

/// <summary>
/// Works out where items come from, using the game's own data plus the community's LuminaSupplemental lists
/// (monster drops, spawn points, duty loot, ventures). Slow to build, so do it off the main thread.
/// </summary>
public sealed class ItemLookup
{
    private const int MostNotesOfAKind = 4;
    private const uint OpenWorld = 1; // TerritoryIntendedUse
    private const float SameHerd = 2f; // Map coordinates.

    private readonly ExcelModule excel;
    private readonly Dictionary<uint, Item> items;
    private readonly HashSet<uint> gilItems = [];
    private readonly Dictionary<uint, List<Monster>> monsters = [];
    private readonly Dictionary<uint, List<string>> notes = [];
    private readonly Dictionary<uint, FishInfo> fish = [];

    public ItemLookup(ExcelModule excel)
    {
        this.excel = excel;
        this.items = excel.GetSheet<Item>().ToDictionary(i => i.RowId);
        this.AddMonsters();
        this.AddFish();
        this.AddBait();
        this.AddShops();
        this.AddDuties();
        this.AddFates();
        this.AddOtherItems();
        this.AddVentures();
        this.AddVoyages();
    }

    public ItemOrigin Find(uint itemId)
    {
        var gil = this.gilItems.Contains(itemId);
        return new ItemOrigin(gil, gil && this.items.TryGetValue(itemId, out var item) ? item.PriceMid : 0,
            this.monsters.GetValueOrDefault(itemId) ?? [], this.notes.GetValueOrDefault(itemId) ?? []) { Fish = this.fish.GetValueOrDefault(itemId) };
    }

    /// <summary>Every item with a known source, for checking the data.</summary>
    public IEnumerable<uint> KnownMonsterDrops => this.monsters.Keys;

    // ---- monsters ----------------------------------------------------------------------------------

    private void AddMonsters()
    {
        var names = this.excel.GetSheet<BNpcName>();
        var territories = this.excel.GetSheet<TerritoryType>();
        var sightings = Load<MobSpawnPosition>(CsvLoader.MobSpawnResourceName).ToLookup(s => s.BNpcNameId);
        var known = new Dictionary<uint, (Monster? Monster, string? Elsewhere)>();
        foreach (var drop in Load<MobDrop>(CsvLoader.MobDropResourceName))
        {
            if (!known.TryGetValue(drop.BNpcNameId, out var found))
                known[drop.BNpcNameId] = found = Describe(drop.BNpcNameId);
            if (found.Monster is { } monster)
            {
                if (!this.monsters.TryGetValue(drop.ItemId, out var list)) this.monsters[drop.ItemId] = list = [];
                if (list.All(m => m.NameId != monster.NameId)) list.Add(monster);
            }
        }

        // Dungeon versions only matter when nothing in the open world drops it.
        foreach (var drop in Load<MobDrop>(CsvLoader.MobDropResourceName))
            if (!this.monsters.ContainsKey(drop.ItemId) && known[drop.BNpcNameId].Elsewhere is { } text)
                this.Note(drop.ItemId, text);

        (Monster?, string?) Describe(uint nameId)
        {
            if (names.GetRowOrDefault(nameId) is not { } row || row.Singular.IsEmpty) return default;
            var name = Capital(row.Singular.ExtractText());
            var spots = new List<MonsterSpot>();
            var elsewhere = new SortedSet<string>();
            foreach (var zone in sightings[nameId].GroupBy(s => s.TerritoryTypeId))
            {
                if (territories.GetRowOrDefault(zone.Key) is not { } territory || territory.Map.ValueNullable is not { } map) continue;
                var place = territory.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
                if (place.Length == 0) continue;
                if (territory.TerritoryIntendedUse.RowId != OpenWorld)
                {
                    elsewhere.Add(place);
                    continue;
                }

                var points = zone.Select(s => OnMap(s.Position, map)).Where(p => p.X is >= 1 and <= 44 && p.Y is >= 1 and <= 44);
                spots.AddRange(MapMath.Group(points, SameHerd).Select(g => new MonsterSpot(zone.Key, map.RowId, place, g.Position,
                    new Vector2(MapMath.ToWorld(g.Position.X, map.SizeFactor, map.OffsetX), MapMath.ToWorld(g.Position.Y, map.SizeFactor, map.OffsetY)), g.Sightings)));
            }

            if (spots.Count > 0) return (new Monster(nameId, name, spots), null);
            return (null, elsewhere.Count > 0 ? $"Dropped by {name} in {string.Join(", ", elsewhere.Take(MostNotesOfAKind))}" : $"Dropped by {name} (place unknown)");
        }
    }

    /// <summary>Most sightings are map coordinates already. A few are world positions.</summary>
    private static Vector2 OnMap(Vector3 at, Map map) => at.X is > 0 and < 50 && at.Y is > 0 and < 50
        ? new Vector2(at.X, at.Y)
        : new Vector2(MapMath.ToMap(at.X, map.SizeFactor, map.OffsetX), MapMath.ToMap(at.Z, map.SizeFactor, map.OffsetY));

    // ---- fishing -----------------------------------------------------------------------------------

    private void AddFish()
    {
        var found = new List<(uint, string)>();
        foreach (var spot in this.excel.GetSheet<FishingSpot>())
        {
            var place = spot.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
            var zone = spot.TerritoryType.ValueNullable?.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
            if (place.Length == 0 || zone.Length == 0) continue;
            found.AddRange(spot.Item.Where(i => i.RowId != 0).Select(i => (i.RowId, $"{place}, {zone} (level {spot.GatheringLevel})")));
        }

        this.NoteAll("Fish at", found);
        this.NoteAll("Caught by spearfishing", this.excel.GetSheet<SpearfishingItem>().Where(f => f.Item.RowId != 0)
            .Select(f => (f.Item.RowId, f.TerritoryType.ValueNullable?.PlaceName.ValueNullable?.Name.ExtractText() is { Length: > 0 } zone ? $"in {zone}" : "(zone unknown)")));
    }

    /// <summary>Which bait each fish needs. The list is made by tools/FishData.</summary>
    private void AddBait()
    {
        using var reader = new StreamReader(typeof(ItemLookup).Assembly.GetManifestResourceStream("KittyKart.fish.csv")!);
        var craftable = this.excel.GetSheet<Recipe>().Select(r => r.ItemResult.RowId).ToHashSet();
        reader.ReadLine();
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split(',');
            var baits = parts[3].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(uint.Parse).Where(this.items.ContainsKey).Select(b => new Bait(b, this.items[b].Name.ExtractText())).ToList();
            if (parts[1] == "away" || (parts[1] == "rod" && baits.Count == 0)) continue;
            this.fish[uint.Parse(parts[0])] = new FishInfo(parts[1] == "spear", parts[2] == "1", baits);
            foreach (var bait in baits.Where(b => craftable.Contains(b.ItemId))) this.Note(bait.ItemId, "Can be crafted, so you can add it to your list and make it first");
            if (baits.Count > 0) this.Note(uint.Parse(parts[0]), $"Bait: {string.Join(", ", baits.Select(b => b.Name))}{(parts[2] == "1" ? ". Only bites at certain times or in certain weather" : "")}");
        }
    }

    // ---- shops -------------------------------------------------------------------------------------

    private void AddShops()
    {
        foreach (var shop in this.excel.GetSubrowSheet<GilShopItem>())
        foreach (var row in shop)
            this.gilItems.Add(row.Item.RowId);

        var keepers = this.Shopkeepers();
        var tomestones = this.excel.GetSheet<TomestonesItem>().Where(t => t.Tomestones.RowId > 0).GroupBy(t => t.Tomestones.RowId).ToDictionary(g => g.Key, g => g.First().Item.RowId);
        var trades = new Dictionary<(uint Item, string Price), string?>();
        foreach (var shop in this.excel.GetSheet<SpecialShop>())
        foreach (var offer in shop.Item)
        {
            var prices = new List<string>();
            foreach (var cost in offer.ItemCosts.Where(c => c.ItemCost.RowId != 0 && c.CurrencyCost != 0))
            {
                var currency = Currency(cost.ItemCost.RowId, shop.UseCurrencyType, tomestones);
                prices.Add(currency != 0 && this.items.TryGetValue(currency, out var c2) ? $"{cost.CurrencyCost:N0} × {c2.Name.ExtractText()}" : "a special currency");
            }

            if (prices.Count == 0) continue;
            foreach (var goods in offer.ReceiveItems.Where(r => r.Item.RowId != 0 && r.ReceiveCount != 0))
            {
                var key = (goods.Item.RowId, $"Trade {string.Join(" and ", prices)}{(goods.ReceiveCount > 1 ? $" for {goods.ReceiveCount}" : "")}");
                if (!trades.TryGetValue(key, out var keeper) || keeper == null) trades[key] = keepers.GetValueOrDefault(shop.RowId);
            }
        }

        // Trades with a known shopkeeper are more useful, so list them first.
        foreach (var group in trades.GroupBy(t => t.Key.Item))
        foreach (var ((item, price), keeper) in group.OrderBy(t => t.Value == null).Take(MostNotesOfAKind))
            this.Note(item, keeper == null ? price : $"{price}, from {keeper}");
    }

    /// <summary>Tomestones and scrips are written as small numbers that depend on the kind of shop.</summary>
    private static uint Currency(uint id, byte type, Dictionary<uint, uint> tomestones) => type switch
    {
        16 => id switch { 1 => 28, 2 => 33913, 4 => 33914, 6 => 41784, 7 => 41785, _ => id >= 8 ? id : 0 },
        8 => id < 8 ? 1u : id,
        4 => id < 8 ? tomestones.GetValueOrDefault(id) : id,
        _ => id < 8 ? 0 : id,
    };

    /// <summary>Which NPC runs each shop, and where they stand if we know.</summary>
    private Dictionary<uint, string> Shopkeepers()
    {
        var places = new Dictionary<uint, string>();
        foreach (var level in this.excel.GetSheet<Level>())
        {
            if (level.Type != 8 || places.ContainsKey(level.Object.RowId) || level.Map.ValueNullable is not { } map) continue;
            var zone = level.Territory.ValueNullable?.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
            if (zone.Length > 0) places[level.Object.RowId] = Place(zone, new Vector2(MapMath.ToMap(level.X, map.SizeFactor, map.OffsetX), MapMath.ToMap(level.Z, map.SizeFactor, map.OffsetY)));
        }

        var territories = this.excel.GetSheet<TerritoryType>();
        foreach (var place in Load<ENpcPlace>(CsvLoader.ENpcPlaceResourceName))
        {
            var zone = territories.GetRowOrDefault(place.TerritoryTypeId)?.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
            if (zone.Length > 0) places.TryAdd(place.ENpcResidentId, Place(zone, place.Position));
        }

        var residents = this.excel.GetSheet<ENpcResident>();
        var topics = this.excel.GetSheet<TopicSelect>();
        var handlers = this.excel.GetSheet<PreHandler>();
        var keepers = new Dictionary<uint, string>();
        foreach (var npc in this.excel.GetSheet<ENpcBase>())
        {
            var name = residents.GetRowOrDefault(npc.RowId)?.Singular.ExtractText() ?? "";
            if (name.Length == 0 || !places.TryGetValue(npc.RowId, out var place)) continue;
            foreach (var data in npc.ENpcData) Visit(data.RowId, 0, $"{Capital(name)} in {place}");
        }

        foreach (var shop in Load<ENpcShop>(CsvLoader.ENpcShopResourceName))
        {
            var name = residents.GetRowOrDefault(shop.ENpcResidentId)?.Singular.ExtractText() ?? "";
            if (name.Length > 0 && places.TryGetValue(shop.ENpcResidentId, out var place)) Visit(shop.ShopId, 0, $"{Capital(name)} in {place}");
        }

        return keepers;

        void Visit(uint id, int depth, string keeper)
        {
            if (id == 0 || depth > 4) return;
            keepers.TryAdd(id, keeper);
            if (topics.GetRowOrDefault(id) is { } topic)
                foreach (var shop in topic.Shop) Visit(shop.RowId, depth + 1, keeper);
            if (handlers.GetRowOrDefault(id) is { } handler) Visit(handler.Target.RowId, depth + 1, keeper);
            if (this.excel.GetSheet<InclusionShop>().GetRowOrDefault(id) is { } counter)
                foreach (var category in counter.Category.Where(c => c.RowId != 0))
                    if (category.ValueNullable is { } c && c.InclusionShopSeries.ValueNullable is { } series)
                        foreach (var row in series) Visit(row.SpecialShop.RowId, depth + 1, keeper);
        }
    }

    private static string Place(string zone, Vector2 at) => at is { X: >= 1 and <= 44, Y: >= 1 and <= 44 } ? FormattableString.Invariant($"{zone} ({at.X:0.0}, {at.Y:0.0})") : zone;

    // ---- duties, FATEs, ventures and items made from other items ---------------------------------------

    private void AddDuties()
    {
        var duties = this.excel.GetSheet<ContentFinderCondition>();
        var chests = Load<DungeonChest>(CsvLoader.DungeonChestResourceName).ToDictionary(c => c.RowId, c => c.ContentFinderConditionId);
        var loot = Load<DungeonDrop>(CsvLoader.DungeonDropItemResourceName).Select(d => (d.ItemId, Duty: d.ContentFinderConditionId))
            .Concat(Load<DungeonBossDrop>(CsvLoader.DungeonBossDropResourceName).Select(d => (d.ItemId, Duty: d.ContentFinderConditionId)))
            .Concat(Load<DungeonBossChest>(CsvLoader.DungeonBossChestResourceName).Select(d => (d.ItemId, Duty: d.ContentFinderConditionId)))
            .Concat(Load<DungeonChestItem>(CsvLoader.DungeonChestItemResourceName).Select(d => (d.ItemId, Duty: chests.GetValueOrDefault(d.ChestId))));
        this.NoteAll("Duty loot:", loot.Distinct()
            .Select(l => (l.ItemId, Duty: duties.GetRowOrDefault(l.Duty)))
            .Where(l => l.Duty is { } d && !d.Name.IsEmpty)
            .Select(l => (l.ItemId, $"{Capital(l.Duty!.Value.Name.ExtractText())} (level {l.Duty.Value.ClassJobLevelRequired})")));
    }

    private void AddFates()
    {
        var fates = this.excel.GetSheet<Fate>();
        this.NoteAll("FATE reward:", Load<FateItem>(CsvLoader.FateItemResourceName)
            .Select(f => (f.ItemId, Fate: fates.GetRowOrDefault(f.FateId)))
            .Where(f => f.Fate is { } fate && !fate.Name.IsEmpty)
            .Select(f => (f.ItemId, $"{f.Fate!.Value.Name.ExtractText()} (level {f.Fate.Value.ClassJobLevel})")));
    }

    private void AddOtherItems()
    {
        foreach (var kind in Load<ItemSupplement>(CsvLoader.ItemSupplementResourceName).GroupBy(s => s.ItemSupplementSource))
        {
            var verb = kind.Key switch
            {
                ItemSupplementSource.Desynth => "Desynthesise",
                ItemSupplementSource.Reduction => "Aetherial reduction of",
                ItemSupplementSource.Gardening => "Grow in a garden from",
                ItemSupplementSource.Loot or ItemSupplementSource.Coffer or ItemSupplementSource.CardPacks => "Open",
                ItemSupplementSource.SkybuilderHandIn => "Firmament hand-in:",
                ItemSupplementSource.PalaceOfTheDead => "Palace of the Dead:",
                ItemSupplementSource.HeavenOnHigh => "Heaven-on-High:",
                ItemSupplementSource.EurekaOrthos => "Eureka Orthos:",
                ItemSupplementSource.PilgrimsTraverse => "Pilgrim's Traverse:",
                ItemSupplementSource.Anemos or ItemSupplementSource.Pagos or ItemSupplementSource.Pyros or ItemSupplementSource.Hydatos => "Eureka:",
                ItemSupplementSource.Bozja => "Bozja:",
                _ => "Comes from",
            };
            this.NoteAll(verb, kind.Where(s => this.items.ContainsKey(s.SourceItemId)).Select(s => (s.ItemId, this.items[s.SourceItemId].Name.ExtractText())));
        }
    }

    private void AddVentures()
    {
        var targeted = this.excel.GetSheet<RetainerTaskNormal>().ToDictionary(t => t.RowId, t => t.Item.RowId);
        foreach (var task in this.excel.GetSheet<RetainerTask>().Where(t => !t.IsRandom && t.RetainerLevel > 0))
            if (targeted.TryGetValue(task.Task.RowId, out var item) && item != 0)
                this.Note(item, $"Retainer venture (level {task.RetainerLevel} {task.ClassJobCategory.ValueNullable?.Name.ExtractText()})");
        var random = this.excel.GetSheet<RetainerTaskRandom>();
        this.NoteAll("Retainer exploration:", Load<RetainerVentureItem>(CsvLoader.RetainerVentureItemResourceName)
            .Select(v => (v.ItemId, random.GetRowOrDefault(v.RetainerTaskRandomId)?.Name.ExtractText() ?? "")).Where(v => v.Item2.Length > 0));
    }

    private void AddVoyages()
    {
        var sectors = this.excel.GetSheet<SubmarineExploration>();
        this.NoteAll("Submarine voyage:", Load<SubmarineDrop>(CsvLoader.SubmarineDropResourceName)
            .Select(d => (d.ItemId, sectors.GetRowOrDefault(d.SubmarineExplorationId)?.Destination.ExtractText() ?? "")));
        var points = this.excel.GetSheet<AirshipExplorationPoint>();
        this.NoteAll("Airship voyage:", Load<AirshipDrop>(CsvLoader.AirshipDropResourceName)
            .Select(d => (d.ItemId, points.GetRowOrDefault(d.AirshipExplorationPointId)?.Name.ExtractText() ?? "")));
    }

    // ---- helpers -----------------------------------------------------------------------------------

    private static List<T> Load<T>(string resource) where T : ICsv, new() => CsvLoader.LoadResource<T>(resource, true, out _, out _);

    private void Note(uint item, string text)
    {
        if (!this.notes.TryGetValue(item, out var list)) this.notes[item] = list = [];
        if (!list.Contains(text)) list.Add(text);
    }

    /// <summary>One line per item, with the first few places named.</summary>
    private void NoteAll(string verb, IEnumerable<(uint Item, string Text)> found)
    {
        foreach (var group in found.Distinct().GroupBy(f => f.Item, f => f.Text))
        {
            var all = group.Where(t => t.Length > 0).ToList();
            if (all.Count == 0) continue;
            var more = all.Count - MostNotesOfAKind;
            this.Note(group.Key, $"{verb} {string.Join(", ", all.Take(MostNotesOfAKind))}{(more > 0 ? $" and {more} more" : "")}");
        }
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
