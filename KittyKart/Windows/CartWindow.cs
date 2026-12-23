using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;
using KittyKart.Core;
using KittyKart.Game;
using Lumina.Excel.Sheets;

namespace KittyKart.Windows;

/// <summary>The whole plugin in one window: the list on top, the ingredients below, and the kitty in charge.</summary>
public sealed class CartWindow : Window
{
    private const int MostResults = 40;
    private static readonly Coat[] Kitties = [Coat.OrangeTabby, Coat.Tuxedo, Coat.Calico, Coat.Siamese, Coat.Grey, Coat.Snow, Coat.Void, Coat.Cream, Coat.Chocolate, Coat.Lilac, Coat.Strawberry, Coat.Matcha, Coat.GalaxyKitty];

    private readonly Plugin plugin;
    private string search = "";
    private string searched = "";
    private List<Craftable> results = [];
    private int quantity = 1;
    private ImRaii.ColorDisposable? colours;
    private ImRaii.StyleDisposable? shapes;

    public CartWindow(Plugin plugin) : base("KittyKart###KittyKart")
    {
        this.plugin = plugin;
        this.Size = new Vector2(520, 700);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(420, 420), MaximumSize = new Vector2(2000, 2000) };
    }

    private static float Scale => ImGuiHelpers.GlobalScale;
    private Configuration Config => this.plugin.Config;
    private Shopper Shopper => this.plugin.Shopper;
    private Theme Theme => Theme.Of(this.Config.Theme);

    public override void PreDraw()
    {
        this.colours = this.Theme.PushColors();
        this.shapes = Theme.PushShapes(Scale);
    }

    public override void PostDraw()
    {
        this.shapes?.Dispose();
        this.colours?.Dispose();
    }

    public override void Draw()
    {
        this.Header();
        this.SearchBox();
        var footer = (40 * Scale) + ImGui.GetStyle().ItemSpacing.Y;
        using (var body = ImRaii.Child("body", new Vector2(0, -footer)))
        {
            if (body.Success)
            {
                this.List();
                this.Ingredients();
            }
        }

        this.Footer();
    }

    // ---- top ---------------------------------------------------------------------------------------

    private void Header()
    {
        var size = 78 * Scale;
        var start = ImGui.GetCursorScreenPos();
        var time = ImGui.GetTime();
        var dl = ImGui.GetWindowDrawList();
        var hunter = this.plugin.Hunter;
        if (hunter.Travelling)
        {
            CatPainter.Trotting(dl, start + new Vector2(size * 0.48f, size * 0.92f), size * 0.55f, this.Config.Kitty, time);
        }
        else
        {
            var mood = this.Config.Entries.Count == 0 ? Mood.Asleep : this.Shopper.Stage == Stage.Idle ? Mood.Awake : Mood.Happy;
            CatPainter.Head(dl, start + new Vector2(size / 2, size * 0.56f), size * 0.8f, this.Config.Kitty, mood, time, lookAt: ImGui.GetMousePos(), accessory: Accessory.BellCollar);
        }

        ImGui.Dummy(new Vector2(size));
        ImGui.SameLine();
        using (ImRaii.Group())
        {
            ImGui.Text(this.Title());
            using (ImRaii.PushColor(ImGuiCol.Text, this.Theme.Soft)) ImGui.TextWrapped(this.Speech());
            if (ImGui.SmallButton("Settings")) ImGui.OpenPopup("settings");
            this.SettingsPopup();
        }
    }

    private string Title() => this.Shopper.Stage switch
    {
        Stage.Buying => "Shopping!",
        Stage.Hunting => "On the prowl!",
        Stage.Fishing => "Fishy fishy fishy!",
        Stage.WaitingForYou => "Your turn, hooman!",
        Stage.Crafting => "Making biscuits!",
        _ => "What are we making?",
    };

    private string Speech()
    {
        if (this.plugin.Hunter is { Message.Length: > 0 } hunter && (hunter.Travelling || this.Shopper.Stage is Stage.Idle or Stage.Hunting)) return hunter.Message;
        if (this.Shopper.Status is { } status && this.Shopper.Stage is Stage.Crafting or Stage.Buying or Stage.Fishing)
        {
            if (status.Paused) return $"Paused. {status.PauseReason}";
            if (status.AutoGatherStatus is { Length: > 0 } gathering) return $"Gathering: {gathering}";
            if (status.CurrentItemName is { Length: > 0 } item) return $"Making {item} ({status.QueueIndex + 1} of {status.QueueCount})";
            if (status.StatusText is { Length: > 0 } text) return this.Shopper.Stage == Stage.Fishing ? $"{this.Shopper.Message}\n{text}" : text;
        }

        if (this.Shopper.Message.Length > 0) return this.Shopper.Message;
        return this.Config.Entries.Count == 0 ? "Zzz... search for something to craft and pop it in the kart." : "Press Go shopping when your list is ready.";
    }

    private void SettingsPopup()
    {
        using var popup = ImRaii.Popup("settings");
        if (!popup.Success) return;
        ImGui.SetNextItemWidth(190 * Scale);
        using (var combo = ImRaii.Combo("Colours", this.Theme.Label))
        {
            if (combo.Success)
                foreach (var name in Enum.GetValues<ThemeName>())
                    if (ImGui.Selectable(Theme.Of(name).Label, name == this.Config.Theme)) this.Change(() => this.Config.Theme = name);
        }

        ImGui.Text("Shop kitty");
        var size = 40 * Scale;
        for (var i = 0; i < Kitties.Length; i++)
        {
            if (i % 7 != 0) ImGui.SameLine();
            var at = ImGui.GetCursorScreenPos();
            if (ImGui.Button($"##kitty{i}", new Vector2(size))) this.Change(() => this.Config.Kitty = Kitties[i]);
            CatPainter.Head(ImGui.GetWindowDrawList(), at + new Vector2(size / 2), size * 0.78f, Kitties[i], Mood.Awake, ImGui.GetTime(), i);
        }

        ImGui.Separator();
        this.Toggle("Use HQ ingredients", "Asks GatherBuddy Reborn to craft with high-quality ingredients.", this.Config.UseHqIngredients, v => this.Config.UseHqIngredients = v);
        this.Toggle("Catch fish", "Sends GatherBuddy Reborn fishing, with AutoHook on the rod. Turn it off to catch the fish yourself.", this.Config.CatchFish, v => this.Config.CatchFish = v);
        this.Toggle("Repair gear while crafting", "Repairs when gear drops below 50%.", this.Config.Repair, v => this.Config.Repair = v);
        this.Toggle("Extract materia while crafting", "Extracts materia from gear that's fully spiritbonded.", this.Config.ExtractMateria, v => this.Config.ExtractMateria = v);
    }

    private void Toggle(string label, string hint, bool value, Action<bool> set)
    {
        if (ImGui.Checkbox(label, ref value)) this.Change(() => set(value));
        Hint(hint);
    }

    private void Change(System.Action change)
    {
        change();
        this.Config.Save();
        this.Shopper.ReplanSoon();
    }

    // ---- adding things -----------------------------------------------------------------------------

    private void SearchBox()
    {
        using var disabled = ImRaii.Disabled(this.Shopper.Stage != Stage.Idle);
        ImGui.SetNextItemWidth(90 * Scale);
        if (ImGui.InputInt("##quantity", ref this.quantity)) this.quantity = Math.Clamp(this.quantity, 1, CartEntry.Most);
        Hint("How many to make");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##search", "Search for something to craft...", ref this.search, 80);
        if (this.search != this.searched)
        {
            this.searched = this.search;
            this.results = this.search.Trim().Length < 2 ? [] : this.plugin.Recipes.Search(this.search, MostResults);
        }

        if (this.results.Count == 0)
        {
            if (this.search.Trim().Length >= 2) ImGui.TextDisabled("No recipe by that name.");
            return;
        }

        var row = ImGui.GetFrameHeightWithSpacing();
        using var list = ImRaii.Child("results", new Vector2(0, Math.Min(this.results.Count, 6) * row), true);
        if (!list.Success) return;
        Craftable? added = null;
        foreach (var item in this.results)
        {
            using var id = ImRaii.PushId((int)item.ItemId);
            Icon(item.Icon);
            ImGui.AlignTextToFramePadding();
            ImGui.Text(item.Name);
            foreach (var recipe in item.Recipes.OrderBy(r => r.JobId))
            {
                ImGui.SameLine();
                if (ImGui.Button($"+ {recipe.Job}"))
                {
                    Cart.Add(this.Config.Entries, recipe.RecipeId, item.ItemId, this.quantity);
                    added = item;
                }
            }
        }

        if (added == null) return;
        this.Change(() => { });
        (this.search, this.searched, this.results, this.quantity) = ("", "", [], 1);
    }

    // ---- the list ----------------------------------------------------------------------------------

    private void List()
    {
        var entries = this.Config.Entries;
        if (entries.Count == 0) return;
        this.Heading("The list", entries.Count(e => !e.Done));
        CartEntry? remove = null;
        using (ImRaii.Disabled(this.Shopper.Stage != Stage.Idle))
        {
            foreach (var entry in entries)
            {
                using var id = ImRaii.PushId((int)entry.RecipeId);
                if (this.plugin.Recipes.Of(entry.RecipeId) is not { } item) continue;
                if (ImGui.Button("x")) remove = entry;
                Hint("Take it out of the kart");
                ImGui.SameLine();
                var wanted = entry.Quantity;
                ImGui.SetNextItemWidth(90 * Scale);
                if (ImGui.InputInt("##wanted", ref wanted)) entry.Quantity = Math.Clamp(wanted, Math.Max(1, entry.Made), CartEntry.Most);
                if (ImGui.IsItemDeactivatedAfterEdit()) this.Change(() => { });
                ImGui.SameLine();
                Icon(item.Icon);
                ImGui.AlignTextToFramePadding();
                var job = item.Recipes.FirstOrDefault(r => r.RecipeId == entry.RecipeId)?.Job;
                using (ImRaii.PushColor(ImGuiCol.Text, entry.Done ? this.Theme.Soft : this.Theme.Text))
                    ImGui.Text(entry.Made > 0 && !entry.Done ? $"{item.Name} ({job}), {entry.Made} made" : $"{item.Name} ({job})");
                if (!entry.Done) continue;
                Vector2 left = ImGui.GetItemRectMin(), right = ImGui.GetItemRectMax();
                var middle = (left.Y + right.Y) / 2;
                ImGui.GetWindowDrawList().AddLine(left with { Y = middle }, right with { Y = middle }, ImGui.GetColorU32(this.Theme.Soft), 2 * Scale);
            }

            if (entries.Any(e => e.Done) && ImGui.Button("Clear finished")) this.Change(() => entries.RemoveAll(e => e.Done));
        }

        if (remove != null) this.Change(() => entries.Remove(remove));
    }

    // ---- ingredients -------------------------------------------------------------------------------

    private void Ingredients()
    {
        if (this.Config.Entries.All(e => e.Done)) return;
        this.MissingPlugins();
        if (!this.plugin.SourcesReady)
        {
            ImGui.TextDisabled("Sniffing out where everything comes from...");
            return;
        }

        if (this.Shopper.PlanError is { } error && this.plugin.GatherBuddy.Available) ImGui.TextWrapped(error);

        var shelf = this.Shopper.Shelf;
        if (this.Config.CatchFish && shelf.Any(s => s.Aisle == Aisle.FetchYourself && s.Origin.Fish != null) && this.plugin.CantFish is { } reason) ImGui.TextWrapped(reason);
        this.Section(shelf, Aisle.FetchYourself, "You'll need to fetch", this.FetchRow);
        this.Section(shelf, Aisle.Hunt, "Monsters to hunt", this.HuntRow);
        var cost = shelf.Where(s => s.Aisle == Aisle.Buy).Sum(s => (long)s.Origin.GilPrice * s.Material.Missing);
        this.Section(shelf, Aisle.Buy, $"Kitty will buy (about {cost:N0} gil)", this.PlainRow);
        this.Section(shelf, Aisle.Fish, "Kitty will catch", this.FishRow);
        this.Section(shelf, Aisle.Gather, "Kitty will gather", this.PlainRow);
        this.Section(shelf, Aisle.InBag, "Already in your bag", this.PlainRow);
    }

    private void MissingPlugins()
    {
        if (this.plugin.GatherBuddy.Mismatched) ImGui.TextWrapped("Your GatherBuddy Reborn speaks a different version than KittyKart. One of them needs an update.");
        else if (!this.plugin.GatherBuddy.Available) ImGui.TextWrapped("KittyKart needs the GatherBuddy Reborn plugin to plan, gather and craft. Install it and turn it on, then your ingredients show up here.");
        if (!this.plugin.Navigation.Available) ImGui.TextWrapped("KittyKart needs the vnavmesh plugin to travel.");
    }

    private void Section(IReadOnlyList<ShelfItem> shelf, Aisle aisle, string title, Action<ShelfItem> row)
    {
        var items = shelf.Where(s => s.Aisle == aisle).OrderBy(s => s.Material.Name).ToList();
        if (items.Count == 0) return;
        this.Heading(title, items.Count);
        foreach (var item in items)
        {
            using var id = ImRaii.PushId((int)item.Material.ItemId);
            row(item);
        }
    }

    private void PlainRow(ShelfItem item)
    {
        if (Plugin.Data.GetExcelSheet<Item>().GetRowOrDefault(item.Material.ItemId) is { } row) Icon(row.Icon);
        ImGui.AlignTextToFramePadding();
        ImGui.Text(item.Material.Name);
        ImGui.SameLine();
        ImGui.TextDisabled($"{item.Material.InBag:N0} / {item.Material.Required:N0}");
    }

    private void HuntRow(ShelfItem item)
    {
        this.PlainRow(item);
        var hunter = this.plugin.Hunter;
        var places = Hunter.Places(item.Origin);
        // Once we've set off for one of this item's spots, keep showing that one.
        var prey = hunter.Target is { } target && places.Contains(target) ? target : places[0];
        using var indent = ImRaii.PushIndent(ImGui.GetFrameHeightWithSpacing(), false);
        ImGui.TextWrapped(FormattableString.Invariant($"{prey.Monster.Name}, {prey.Spot.Zone} ({prey.Spot.MapPosition.X:0.0}, {prey.Spot.MapPosition.Y:0.0})"));
        if (this.Shopper.Stage is Stage.Idle or Stage.Hunting or Stage.WaitingForYou)
        {
            if (ImGui.Button("Go!")) hunter.Go(prey);
            Hint("Teleport, mount up and travel there. You do the fighting.");
            ImGui.SameLine();
        }

        if (ImGui.Button("Map")) Hunter.Flag(prey.Spot, open: true);
        if (places.Count > 1 && this.Shopper.Stage is Stage.Idle or Stage.Hunting or Stage.WaitingForYou)
        {
            ImGui.SameLine();
            if (ImGui.Button("Next spot")) hunter.GoToNext(item.Material.ItemId);
            Hint($"{places.Count} known spots");
        }

        if (this.Shopper.Stage == Stage.Hunting && this.Shopper.HuntingFor == item.Material.ItemId)
        {
            ImGui.SameLine();
            if (ImGui.Button("Skip")) this.Shopper.SkipHunt();
            Hint("Move on for now. You'll still need to get this one yourself.");
        }

        this.OtherWays(item, "Other ways to get it");
    }

    private void FishRow(ShelfItem item)
    {
        this.PlainRow(item);
        using var indent = ImRaii.PushIndent(ImGui.GetFrameHeightWithSpacing(), false);
        this.OtherWays(item, "Where and how");
    }

    private void FetchRow(ShelfItem item)
    {
        this.PlainRow(item);
        using var indent = ImRaii.PushIndent(ImGui.GetFrameHeightWithSpacing(), false);
        foreach (var note in Notes(item)) ImGui.TextWrapped(note);
        this.LookUp(item);
    }

    private void OtherWays(ShelfItem item, string label)
    {
        var notes = Notes(item);
        if (notes.Count == 0) return;
        using var tree = ImRaii.TreeNode(label);
        if (!tree.Success) return;
        foreach (var note in notes) ImGui.TextWrapped(note);
        this.LookUp(item);
    }

    private static List<string> Notes(ShelfItem item)
    {
        var notes = item.Origin.Notes.ToList();
        if (item.Origin.SoldForGil) notes.Insert(0, $"Sold by a vendor for {item.Origin.GilPrice:N0} gil");
        if (item.Material.Marketable) notes.Add("Sold on the market board");
        if (notes.Count == 0) notes.Add("I don't know where this comes from. Try looking it up.");
        return notes;
    }

    private void LookUp(ShelfItem item)
    {
        if (ImGui.SmallButton("Look it up online")) Util.OpenLink($"https://www.garlandtools.org/db/#item/{item.Material.ItemId}");
        Hint("Opens this item on Garland Tools in your browser.");
    }

    // ---- bottom ------------------------------------------------------------------------------------

    private void Footer()
    {
        var height = 40 * Scale;
        if (this.Shopper.Stage == Stage.Idle && !this.plugin.Hunter.Travelling)
        {
            var ready = this.plugin.SourcesReady && this.plugin.GatherBuddy.Available && this.Config.Entries.Any(e => !e.Done);
            using var disabled = ImRaii.Disabled(!ready);
            using var colour = ImRaii.PushColor(ImGuiCol.Button, this.Theme.Accent).Push(ImGuiCol.Text, this.Theme.OnAccent);
            if (ImGui.Button("Go shopping!", new Vector2(-1, height))) this.plugin.Begin();
            var paw = new Vector2(ImGui.GetItemRectMin().X + height, (ImGui.GetItemRectMin().Y + ImGui.GetItemRectMax().Y) / 2);
            CatPainter.Paw(ImGui.GetWindowDrawList(), paw, 22 * Scale, ImGui.GetColorU32(this.Theme.OnAccent));
            return;
        }

        if (ImGui.Button("Stop", new Vector2(-1, height))) this.Shopper.Stop();
    }

    // ---- bits and pieces ---------------------------------------------------------------------------

    private void Heading(string text, int count)
    {
        ImGui.Spacing();
        var at = ImGui.GetCursorScreenPos();
        var line = ImGui.GetTextLineHeight();
        CatPainter.Paw(ImGui.GetWindowDrawList(), at + new Vector2(line / 2), line, ImGui.GetColorU32(this.Theme.Accent));
        ImGui.Dummy(new Vector2(line));
        ImGui.SameLine();
        ImGui.Text($"{text} ({count})");
        ImGui.Separator();
    }

    private static void Icon(uint icon)
    {
        var size = new Vector2(ImGui.GetFrameHeight());
        if (Plugin.Textures.GetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(icon)).GetWrapOrDefault() is { } texture) ImGui.Image(texture.Handle, size);
        else ImGui.Dummy(size);
        ImGui.SameLine();
    }

    private static void Hint(string text)
    {
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(text);
    }
}
