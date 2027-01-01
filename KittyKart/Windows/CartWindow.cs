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
    private string listName = "";
    private string joinCode = "";
    private bool openSharing;
    private string search = "";
    private string searched = "";
    private List<Craftable> results = [];
    private int quantity = 1;
    private (uint Recipe, int Quantity)? typing;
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
    private SharedList? Shared => this.plugin.Shared;
    private IReadOnlyList<CartEntry> Entries => this.plugin.List.Entries;

    /// <summary>On a shared list others keep changing things anyway, so only crafting holds it still.</summary>
    private bool ListLocked => this.Shared is { } shared ? !shared.Connected || this.Shopper.Stage == Stage.Crafting : this.Shopper.Stage != Stage.Idle;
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
            var mood = this.Entries.Count == 0 ? Mood.Asleep : this.Shopper.Stage == Stage.Idle ? Mood.Awake : Mood.Happy;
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
            if (this.Shared == null)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Share or join a list")) this.openSharing = true;
            }
        }

        // Opened from here so the button and the /kittykart join command use the same popup.
        if (this.openSharing) ImGui.OpenPopup("sharing");
        this.openSharing = false;
        this.SharingPopup();
        this.SharedBar();
        if (this.plugin.SharingProblem is { } problem) ImGui.TextWrapped(problem);
    }

    // ---- sharing -----------------------------------------------------------------------------------

    public void AskToJoin(string code) => (this.joinCode, this.openSharing) = (code, this.Shared == null);

    private void SharingPopup()
    {
        using var popup = ImRaii.Popup("sharing");
        if (!popup.Success) return;
        if (this.Config.Nickname.Length == 0) this.Config.Nickname = Plugin.PlayerState.CharacterName.Split(' ')[0];
        var name = this.Config.Nickname;
        ImGui.SetNextItemWidth(190 * Scale);
        if (ImGui.InputText("Your name on the list", ref name, SharedList.LongestName)) this.Config.Nickname = name;
        if (ImGui.IsItemDeactivatedAfterEdit()) this.Config.Save();
        using (ImRaii.PushColor(ImGuiCol.Text, this.Theme.Soft))
        using (ImRaii.TextWrapPos(330 * Scale))
            ImGui.TextWrapped("Everyone with the code sees this name, and how many of the list's ingredients you have in your bags. Nothing else is shared. Anyone with the code can change the list.");
        ImGui.Separator();
        using (ImRaii.Disabled(this.plugin.StartingToShare || this.Shopper.Stage != Stage.Idle || string.IsNullOrWhiteSpace(this.Config.Nickname)))
        {
            if (ImGui.Button(this.Config.Entries.Any(e => !e.Done) ? "Share my list" : "Start a shared list"))
            {
                this.Config.Save();
                this.plugin.Share();
                ImGui.CloseCurrentPopup();
            }

            Hint("Makes a copy to share. Your own list is still here when you leave.");
            ImGui.Text("or");
            ImGui.SetNextItemWidth(130 * Scale);
            ImGui.InputTextWithHint("##code", "Code", ref this.joinCode, 16);
            ImGui.SameLine();
            if (ImGui.Button("Join") && this.plugin.Join(this.joinCode))
            {
                this.joinCode = "";
                ImGui.CloseCurrentPopup();
            }
        }

        if (this.plugin.SharingProblem is { } problem)
            using (ImRaii.TextWrapPos(330 * Scale)) ImGui.TextWrapped(problem);
    }

    private void SharedBar()
    {
        if (this.plugin.StartingToShare) ImGui.TextDisabled("Making a shared list...");
        if (this.Shared is not { } shared) return;
        ImGui.AlignTextToFramePadding();
        ImGui.Text($"Shared list {ShareServer.Pretty(shared.Code)}");
        ImGui.SameLine();
        if (ImGui.Button("Copy code")) ImGui.SetClipboardText(ShareServer.Pretty(shared.Code));
        Hint("Send this to your friends. They join with \"Share or join a list\".");
        ImGui.SameLine();
        using (ImRaii.Disabled(this.Shopper.Stage != Stage.Idle))
            if (ImGui.Button("Leave")) ImGui.OpenPopup("leave");
        using (var popup = ImRaii.Popup("leave"))
        {
            if (popup.Success)
            {
                ImGui.Text("Your things stop counting, and you go back to your own list.");
                if (shared.Copy().Any(e => !e.Done))
                {
                    if (ImGui.Button("Save what's left and leave")) this.plugin.LeaveShared(forEveryone: false, keepCopy: true);
                    Hint("Puts a copy of the unfinished things with your own lists.");
                    ImGui.SameLine();
                }

                if (ImGui.Button("Leave the list")) this.plugin.LeaveShared(forEveryone: false);
                if (shared.Me?.Owner == true)
                {
                    ImGui.SameLine();
                    if (ImGui.Button("End it for everyone")) this.plugin.LeaveShared(forEveryone: true);
                }
            }
        }

        if (!shared.Connected) ImGui.TextDisabled(shared.Loaded ? "Lost the connection. Trying again..." : "Connecting...");
        if (shared.Problem is { } trouble) ImGui.TextWrapped(trouble);
        var first = true;
        foreach (var member in shared.Members.ToList())
        {
            using var id = ImRaii.PushId(member.Id);
            var label = member.Id == shared.Me?.Id ? $"{member.Name} (you)" : member.Online ? member.Name : $"{member.Name} (away)";
            if (!first)
            {
                ImGui.SameLine();
                if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(label).X) ImGui.NewLine();
            }

            first = false;
            using (ImRaii.PushColor(ImGuiCol.Text, member.Online ? this.Theme.Text : this.Theme.Soft)) ImGui.Text(label);
            if (member.Online || !shared.Connected) continue;
            Hint("Their things still count. Right-click to take them off the list.");
            using var menu = ImRaii.ContextPopupItem("away");
            if (menu.Success && ImGui.Selectable($"Take {member.Name} off the list")) shared.Forget(member.Id);
        }
    }

    /// <summary>One ingredient on a shared list: who's getting it, and how far everybody is together.</summary>
    private void TeamRow(SharedList shared, uint itemId, int have, int required, bool canClaim)
    {
        const float barWidth = 190;
        var by = canClaim ? shared.ClaimedBy(itemId) : null;
        var mine = shared.IsMine(itemId);
        if (canClaim)
        {
            ImGui.SameLine();
            var tick = mine;
            using (ImRaii.Disabled(!shared.Connected || (by is { Online: true } && !mine)))
                if (ImGui.Checkbox("##mine", ref tick)) shared.Claim([itemId], tick);
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(by == null || mine ? "I'll get this" : by.Online ? $"{by.Name} is getting this" : $"{by.Name} said they'd get this, but they're away. Tick it to take over.");
        }

        // Bars line up on the right. When a long name is in the way, the bar goes on its own line instead of over it.
        ImGui.SameLine();
        var barStart = ImGui.GetContentRegionMax().X - (barWidth * Scale);
        if (ImGui.GetCursorPosX() > barStart) ImGui.NewLine();
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), barStart));
        var gain = shared.RecentGain(itemId, TimeSpan.FromSeconds(8));
        var text = gain == null ? $"{have:N0} / {required:N0}" : $"{have:N0} / {required:N0}   {gain.Name} +{gain.Amount:N0}";
        using (ImRaii.PushColor(ImGuiCol.PlotHistogram, gain == null ? this.Theme.Accent with { W = 0.55f } : this.Theme.Accent))
            ImGui.ProgressBar(required == 0 ? 1 : Math.Min(1, have / (float)required), new Vector2(barWidth * Scale, ImGui.GetFrameHeight()), text);
        var pointing = ImGui.IsItemHovered();
        if (by != null)
        {
            // On its own line, so everybody can see at a glance who's on what.
            using var indent = ImRaii.PushIndent(ImGui.GetFrameHeightWithSpacing(), false);
            using var colour = ImRaii.PushColor(ImGuiCol.Text, by.Online || mine ? this.Theme.Text : this.Theme.Soft);
            ImGui.TextWrapped(mine ? "You're getting this" : by.Online ? $"{by.Name} is getting this" : $"{by.Name} was getting this, but they're away");
        }

        if (!pointing) return;
        var holders = shared.Members.Where(m => m.Have.GetValueOrDefault(itemId) > 0).Select(m => $"{m.Name}: {m.Have[itemId]:N0}").ToList();
        ImGui.SetTooltip(holders.Count == 0 ? "Nobody has any yet" : string.Join("\n", holders));
    }

    private void TeamTools(SharedList shared, IReadOnlyList<ShelfItem> shelf)
    {
        using var disabled = ImRaii.Disabled(!shared.Connected || this.Shopper.Stage != Stage.Idle);
        var free = shelf.Where(s => s.Aisle != Aisle.InBag && shared.Needs.Any(n => n.ItemId == s.Material.ItemId) && shared.ClaimedBy(s.Material.ItemId) is not { Online: true }).Select(s => s.Material.ItemId).ToList();
        if (free.Count > 0 && ImGui.Button("I'll get the rest")) shared.Claim(free, true);
        if (free.Count > 0) Hint("Ticks everything nobody else is getting.");
        if (shared.Me is not { Claims.Count: > 0 } me) return;
        if (free.Count > 0) ImGui.SameLine();
        if (ImGui.Button("Untick mine")) shared.Claim(me.Claims.ToList(), false);
    }

    private void Halfway(SharedList shared)
    {
        var parts = shared.Needs.Where(n => n.Crafted).ToList();
        if (parts.Count == 0) return;
        ImGui.Spacing();
        using var tree = ImRaii.TreeNode($"Made along the way ({parts.Count(p => p.Missing > 0)})###halfway");
        if (!tree.Success) return;
        foreach (var part in parts)
        {
            using var id = ImRaii.PushId((int)part.ItemId);
            if (Plugin.Data.GetExcelSheet<Item>().GetRowOrDefault(part.ItemId) is not { } item) continue;
            Icon(item.Icon);
            ImGui.AlignTextToFramePadding();
            ImGui.Text(item.Name.ExtractText());
            this.TeamRow(shared, part.ItemId, part.Have, part.Required, canClaim: false);
        }
    }

    private string Title() => this.Shopper.Stage switch
    {
        Stage.Buying => "Shopping!",
        Stage.Hunting => "On the prowl!",
        Stage.Fishing => "Fishy fishy fishy!",
        Stage.Gathering => "Dig dig dig!",
        Stage.WaitingForYou => "Your turn, hooman!",
        Stage.Crafting => "Making biscuits!",
        _ => "What are we making?",
    };

    private string Speech()
    {
        if (this.plugin.Hunter is { Message.Length: > 0 } hunter && (hunter.Travelling || this.Shopper.Stage is Stage.Idle or Stage.Hunting or Stage.WaitingForYou)) return hunter.Message;
        if (this.Shopper.Status is { } status && this.Shopper.Stage is Stage.Crafting or Stage.Buying or Stage.Fishing or Stage.Gathering)
        {
            if (status.Paused) return $"Paused. {status.PauseReason}";
            if (status.AutoGatherStatus is { Length: > 0 } gathering) return $"Gathering: {gathering}";
            if (status.CurrentItemName is { Length: > 0 } item) return $"Making {item} ({status.QueueIndex + 1} of {status.QueueCount})";
            if (status.StatusText is { Length: > 0 } text) return this.Shopper.Stage == Stage.Fishing ? $"{this.Shopper.Message}\n{text}" : text;
        }

        if (this.Shopper.Message.Length > 0) return this.Shopper.Message;
        if (this.Shared != null && this.Entries.Count > 0) return "Tick what you'll get, and I'll fetch it. Everybody's bags count together.";
        return this.Entries.Count == 0 ? "Zzz... search for something to craft and pop it in the kart." : "Press Go shopping when your list is ready.";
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
        ImGui.TextDisabled("Repairs and materia: see GatherBuddy Reborn's Vulcan settings.");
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
        using var disabled = ImRaii.Disabled(this.ListLocked);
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
                    if (this.Shared != null) this.Shared.Add([(recipe.RecipeId, this.quantity)]);
                    else Cart.Add(this.Config.Entries, recipe.RecipeId, item.ItemId, this.quantity);
                    added = item;
                }
            }
        }

        if (added == null) return;
        this.Change(() => { });
        (this.search, this.searched, this.results, this.quantity) = ("", "", [], 1);
    }

    // ---- the list ----------------------------------------------------------------------------------

    /// <summary>Your own lists. They're always saved, so switching never loses anything.</summary>
    private void ListPicker()
    {
        var book = this.Config.Lists;
        var open = this.Config.Entries;
        using var disabled = ImRaii.Disabled(this.Shopper.Stage != Stage.Idle);
        ImGui.SetNextItemWidth(230 * Scale);
        SavedList? picked = null;
        using (var combo = ImRaii.Combo("##lists", book.Name))
        {
            if (combo.Success)
            {
                ImGui.Selectable($"{book.Name}###open", true);
                for (var i = 0; i < book.Others.Count; i++)
                {
                    var list = book.Others[i];
                    var left = list.Entries.Count(e => !e.Done);
                    if (ImGui.Selectable($"{list.Name} ({(left == 0 ? "finished" : $"{left} to make")})###list{i}")) picked = list;
                }
            }
        }

        Hint("Your lists are saved by themselves, with what's already made.");
        if (picked != null) this.Change(() => book.Open(open, picked));

        ImGui.SameLine();
        if (ImGui.Button("New")) this.AskForName("new list", "");
        ImGui.SameLine();
        if (ImGui.Button("Rename")) this.AskForName("rename list", book.Name);
        ImGui.SameLine();
        if (ImGui.Button("Delete")) ImGui.OpenPopup("delete list");

        if (this.NamePopup("new list", "Start it")) this.Change(() => book.StartNew(open, this.listName));
        if (this.NamePopup("rename list", "Rename")) this.Change(() => book.Rename(this.listName));
        using var popup = ImRaii.Popup("delete list");
        if (!popup.Success) return;
        ImGui.Text($"Delete \"{book.Name}\" for good?");
        if (!ImGui.Button("Delete it")) return;
        this.Change(() => book.DeleteOpen(open));
        ImGui.CloseCurrentPopup();
    }

    private void AskForName(string popup, string name)
    {
        this.listName = name;
        ImGui.OpenPopup(popup);
    }

    private bool NamePopup(string id, string button)
    {
        using var popup = ImRaii.Popup(id);
        if (!popup.Success) return false;
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(220 * Scale);
        var done = ImGui.InputTextWithHint("##name", "Name", ref this.listName, ListBook.LongestName, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        done |= ImGui.Button(button);
        if (done) ImGui.CloseCurrentPopup();
        return done;
    }

    private void List()
    {
        var entries = this.Entries;
        if (this.Shared == null) this.ListPicker();
        if (entries.Count == 0) return;
        this.Heading("The list", entries.Count(e => !e.Done));
        CartEntry? remove = null;
        using (ImRaii.Disabled(this.ListLocked))
        {
            foreach (var entry in entries)
            {
                using var id = ImRaii.PushId((int)entry.RecipeId);
                // Shown even when the game doesn't know it, or nobody could take it off again.
                var item = this.plugin.Recipes.Of(entry.RecipeId);
                var name = item == null ? "Unknown recipe" : $"{item.Name} ({item.Recipes.FirstOrDefault(r => r.RecipeId == entry.RecipeId)?.Job})";
                if (ImGui.Button("x")) remove = entry;
                Hint("Take it out of the kart");
                ImGui.SameLine();
                // Kept apart on a shared list, where the entries are replaced whenever a friend changes something.
                var wanted = this.typing is { } typed && typed.Recipe == entry.RecipeId ? typed.Quantity : this.Shared?.QuantityOf(entry) ?? entry.Quantity;
                ImGui.SetNextItemWidth(90 * Scale);
                if (ImGui.InputInt("##wanted", ref wanted))
                {
                    wanted = Math.Clamp(wanted, Math.Max(1, entry.Made), CartEntry.Most);
                    if (this.Shared == null) entry.Quantity = wanted;
                    else this.typing = (entry.RecipeId, wanted);
                }

                if (ImGui.IsItemDeactivatedAfterEdit()) this.Change(() => this.Shared?.SetQuantity(entry.RecipeId, wanted));
                ImGui.SameLine();
                if (item != null) Icon(item.Icon);
                ImGui.AlignTextToFramePadding();
                using (ImRaii.PushColor(ImGuiCol.Text, entry.Done ? this.Theme.Soft : this.Theme.Text))
                    ImGui.Text(entry.Made > 0 && !entry.Done ? $"{name}, {entry.Made} made" : name);
                if (!entry.Done) continue;
                Vector2 left = ImGui.GetItemRectMin(), right = ImGui.GetItemRectMax();
                var middle = (left.Y + right.Y) / 2;
                ImGui.GetWindowDrawList().AddLine(left with { Y = middle }, right with { Y = middle }, ImGui.GetColorU32(this.Theme.Soft), 2 * Scale);
            }

            if (!ImGui.IsAnyItemActive()) this.typing = null;
            if (entries.Any(e => e.Done) && ImGui.Button("Clear finished")) this.Change(() =>
            {
                if (this.Shared != null) this.Shared.ClearFinished();
                else this.Config.Entries.RemoveAll(e => e.Done);
            });
        }

        if (remove == null) return;
        this.Change(() =>
        {
            if (this.Shared != null) this.Shared.Remove(remove.RecipeId);
            else this.Config.Entries.Remove(remove);
        });
    }

    // ---- ingredients -------------------------------------------------------------------------------

    private void Ingredients()
    {
        if (this.Entries.All(e => e.Done)) return;
        this.MissingPlugins();
        if (!this.plugin.SourcesReady)
        {
            ImGui.TextDisabled("Sniffing out where everything comes from...");
            return;
        }

        if (this.Shopper.PlanError is { } error && this.plugin.GatherBuddy.Available) ImGui.TextWrapped(error);

        var shelf = this.Shopper.Shelf;
        if (this.Config.CatchFish && shelf.Any(s => s.Aisle == Aisle.FetchYourself && s.Origin.Fish != null) && this.plugin.CantFish is { } reason) ImGui.TextWrapped(reason);
        var shared = this.Shared;
        if (shared != null) this.TeamTools(shared, shelf);
        this.Section(shelf, Aisle.FetchYourself, shared == null ? "You'll need to fetch" : "To fetch by hand", this.FetchRow);
        this.Section(shelf, Aisle.Hunt, "Monsters to hunt", this.HuntRow);
        var cost = shelf.Where(s => s.Aisle == Aisle.Buy).Sum(s => (long)s.Origin.GilPrice * s.Material.Missing);
        this.Section(shelf, Aisle.Buy, $"{(shared == null ? "Kitty will buy" : "To buy")} (about {cost:N0} gil)", this.PlainRow);
        this.Section(shelf, Aisle.Fish, shared == null ? "Kitty will catch" : "To catch", this.FishRow);
        this.Section(shelf, Aisle.Gather, shared == null ? "Kitty will gather" : "To gather", this.PlainRow);
        if (shared != null) this.Halfway(shared);
        this.Section(shelf, Aisle.InBag, shared == null ? "Already in your bag" : "Collected", this.PlainRow);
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
        // Bait is only for whoever is fishing, so it isn't part of the shared count.
        if (this.Shared is { } shared && shared.Needs.Any(n => n.ItemId == item.Material.ItemId))
        {
            this.TeamRow(shared, item.Material.ItemId, item.Material.InBag, item.Material.Required, canClaim: item.Aisle != Aisle.InBag);
            return;
        }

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
        if (Plugin.IsPutAway(item.Material.ItemId)) ImGui.TextWrapped("You have this on you or in your armoury chest. Move it to your bag, so it can be used.");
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
            var ready = this.plugin.SourcesReady && !this.plugin.StartingToShare && this.plugin.GatherBuddy.Available && this.Entries.Any(e => !e.Done);
            using var disabled = ImRaii.Disabled(!ready);
            using var colour = ImRaii.PushColor(ImGuiCol.Button, this.Theme.Accent).Push(ImGuiCol.Text, this.Theme.OnAccent);
            var width = -1f;
            if (this.Shared != null)
            {
                width = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2;
                if (ImGui.Button("Craft it all!", new Vector2(width, height))) this.Shopper.CraftForEveryone();
                Hint("For whoever is crafting, once everybody has traded you the ingredients.");
                ImGui.SameLine();
            }

            if (ImGui.Button(this.Shared == null ? "Go shopping!" : "Get what I ticked!", new Vector2(width, height))) this.plugin.Begin();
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
