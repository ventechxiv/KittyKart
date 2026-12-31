using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using KittyKart.Core;
using KittyKart.Data;
using KittyKart.Game;
using KittyKart.Windows;

namespace KittyKart;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IDataManager Data { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IObjectTable Objects { get; private set; } = null!;
    [PluginService] internal static IAetheryteList Aetherytes { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ITextureProvider Textures { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private const uint SeafoodCategory = 47;
    private const string Command = "/kittykart";
    private const string Shortcut = "/kk";

    private readonly bool hasShortcut;
    private readonly OwnList ownList;
    private readonly CancellationTokenSource closing = new();
    private readonly Dictionary<uint, PlanMaterial> described = [];
    private readonly List<Farewell> farewells = [];
    private readonly WindowSystem windows = new("KittyKart");
    private readonly CartWindow cart;
    private readonly WhatsNewWindow whatsNew;
    private readonly Task<ItemLookup> lookup;

    public Configuration Config { get; }
    public GatherBuddy GatherBuddy { get; }
    public Navigation Navigation { get; }
    public Hunter Hunter { get; }
    public Shopper Shopper { get; }
    public RecipeBook Recipes { get; }

    /// <summary>The list shared with friends, or null when you're on your own list.</summary>
    public SharedList? Shared { get; private set; }

    /// <summary>What went wrong with sharing, to show until the next try.</summary>
    public string? SharingProblem { get; private set; }

    /// <summary>True while a new shared list is being made.</summary>
    public bool StartingToShare { get; private set; }

    public IShoppingList List => (IShoppingList?)this.Shared ?? this.ownList;

    /// <summary>False for the first few seconds, while the item sources load in the background.</summary>
    public bool SourcesReady => this.lookup.IsCompleted;

    public Plugin()
    {
        this.Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        this.ownList = new OwnList(this.Config.Entries);
        this.lookup = Task.Run(() => new ItemLookup(Data.Excel));
        this.lookup.ContinueWith(t => Log.Error(t.Exception, "Couldn't load the item sources"), TaskContinuationOptions.OnlyOnFaulted);
        this.Recipes = new RecipeBook();
        this.GatherBuddy = new GatherBuddy(PluginInterface, Log);
        this.Navigation = new Navigation(PluginInterface, Log);
        this.Hunter = new Hunter(this.Navigation, this.OriginOf);
        this.Shopper = new Shopper(this.GatherBuddy, this.Hunter, this.OriginOf, InBag, () => this.List,
            () => new CraftOptions(this.Config.UseHqIngredients, this.Config.Repair, this.Config.ExtractMateria, this.Config.CatchFish && this.CantFish == null), this.SaveProgress);
        if (this.Config.Shared != null)
        {
            if (this.Config.CraftingRun.Length == 0) this.Config.Shared.Making = []; // Nothing is being crafted any more.
            this.OpenShared(this.Config.Shared);
        }

        foreach (var goodbye in this.Config.Goodbyes) this.SayGoodbye(goodbye);
        this.Shopper.PickUpCrafting(this.Config.CraftingRun);

        this.cart = new CartWindow(this);
        this.windows.AddWindow(this.cart);
        this.whatsNew = new WhatsNewWindow(this.Config);
        this.windows.AddWindow(this.whatsNew);
        this.whatsNew.ShowIfUpdated(typeof(Plugin).Assembly.GetName().Version ?? new Version(0, 1));

        Commands.AddHandler(Command, new CommandInfo(this.OnCommand) { HelpMessage = "Open KittyKart. Add: go (start shopping), stop, join <code>, changelog." });
        this.hasShortcut = Commands.AddHandler(Shortcut, new CommandInfo(this.OnCommand) { HelpMessage = $"Same as {Command}." });
        if (!this.hasShortcut) Log.Warning($"Another plugin already uses {Shortcut}, so only {Command} works.");
        PluginInterface.UiBuilder.Draw += this.windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += this.cart.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += this.cart.Toggle;
        Framework.Update += this.OnUpdate;
    }

    public void Dispose()
    {
        // A crafting run carries on in GatherBuddy Reborn and is picked up again on the next load.
        Framework.Update -= this.OnUpdate;
        this.Hunter.Stop();
        this.Shared?.Dispose();
        foreach (var farewell in this.farewells) farewell.Dispose();
        this.closing.Cancel();
        PluginInterface.UiBuilder.Draw -= this.windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= this.cart.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= this.cart.Toggle;
        this.windows.RemoveAllWindows();
        Commands.RemoveHandler(Command);
        if (this.hasShortcut) Commands.RemoveHandler(Shortcut); // Never remove another plugin's command.
    }

    public ItemOrigin OriginOf(uint itemId) => this.lookup.IsCompletedSuccessfully ? this.lookup.Result.Find(itemId) : ItemOrigin.Unknown;

    /// <summary>What the player has to do before the kitty can fish, or null when it's ready.</summary>
    public string? CantFish
    {
        get
        {
            if (!PluginInterface.InstalledPlugins.Any(p => p is { InternalName: "AutoHook", IsLoaded: true })) return "To let the kitty fish, install the AutoHook plugin and turn it on.";
            // The player's own choice to make, so never switch this on for them.
            return this.GatherBuddy.Setting("autogather.FishDataCollection") == "false"
                ? "To let the kitty fish, turn on \"Opt in to fishing data collection\" in GatherBuddy Reborn's settings. It won't fish without it. It uploads details of each fish you catch to its makers, and says nothing personal is included."
                : null;
        }
    }

    private static unsafe int InBag(uint itemId)
    {
        var bags = InventoryManager.Instance();
        return bags == null ? 0 : bags->GetInventoryItemCount(itemId) + bags->GetInventoryItemCount(itemId, isHq: true);
    }

    // ---- sharing -----------------------------------------------------------------------------------

    /// <summary>Makes a new shared list out of your own. Your own list stays as it is.</summary>
    public void Share()
    {
        if (this.StartingToShare || this.Shared != null || this.Shopper.Stage != Stage.Idle) return;
        if (this.Config.Entries.Count(e => !e.Done) is > SharedList.MostEntries and var count)
        {
            this.SharingProblem = $"A shared list holds up to {SharedList.MostEntries} things, and yours has {count}. Move some to another list first.";
            return;
        }

        (this.StartingToShare, this.SharingProblem) = (true, null);
        _ = Start();

        async Task Start()
        {
            string? code = null;
            var problem = "I couldn't reach the sharing server. Try again in a bit.";
            try
            {
                code = await ShareServer.CreateAsync(ShareServer.Address, this.closing.Token).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                if (this.closing.IsCancellationRequested) return;
                if (e is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests }) problem = "That's a lot of new shared lists! Wait a minute, then try again.";
                Log.Warning(e, "Couldn't make a shared list");
            }

            await Framework.RunOnFrameworkThread(() =>
            {
                this.StartingToShare = false;
                if (code == null)
                {
                    this.SharingProblem = problem;
                    return;
                }

                this.toShare = this.Config.Entries.Where(e => !e.Done).Select(e => (e.RecipeId, e.Remaining)).ToList();
                if (!this.Join(code)) this.toShare = null;
            }).ConfigureAwait(false);
        }
    }

    public bool Join(string typed)
    {
        if (this.Shared != null || this.Shopper.Stage != Stage.Idle) return false;
        if (ShareServer.CleanCode(typed) is not { } code)
        {
            this.SharingProblem = "That doesn't look like a code. It has 8 letters and numbers, like ABCD-2345.";
            return false;
        }

        this.SharingProblem = null;
        this.Config.Shared = SharedListSettings.New(code);
        this.Config.Save();
        this.OpenShared(this.Config.Shared);
        return true;
    }

    /// <param name="forEveryone">Ends the list instead of only leaving it.</param>
    public void LeaveShared(bool forEveryone, bool keepCopy = false)
    {
        if (this.Shared == null || this.Shopper.Stage != Stage.Idle) return;
        if (keepCopy) this.KeepShared();
        var goodbye = new Goodbye { List = this.Config.Shared!, End = forEveryone };
        this.Config.Goodbyes.Add(goodbye);
        this.CloseShared(null);
        this.SayGoodbye(goodbye);
    }

    private void SayGoodbye(Goodbye goodbye) => this.farewells.Add(new Farewell(goodbye,
        new ShareLink(ShareServer.Socket(ShareServer.Address, goodbye.List.Code), SharedList.Hello(goodbye.List, this.Config.Nickname), staysAway: true)));

    private void KeepUpWithGoodbyes()
    {
        foreach (var farewell in this.farewells) farewell.Tick();
        foreach (var done in this.farewells.Where(f => f.Done).ToList())
        {
            done.Dispose();
            this.farewells.Remove(done);
            this.Config.Goodbyes.Remove(done.Goodbye);
            this.Config.Save();
        }
    }

    /// <summary>Saves what's left of the shared list with your own lists.</summary>
    public bool KeepShared() => this.Shared is { } shared && this.Config.Lists.KeepCopy($"Shared {ShareServer.Pretty(shared.Code)}", shared.Entries);

    private List<(uint RecipeId, int Quantity)>? toShare;

    private void OpenShared(SharedListSettings settings)
    {
        var link = new ShareLink(ShareServer.Socket(ShareServer.Address, settings.Code), SharedList.Hello(settings, this.Config.Nickname));
        this.Shared = new SharedList(settings, link, this.Recipes.Info, this.Recipes.For, this.Describe, this.Config.Save);
        this.Shopper.ReplanSoon();
    }

    private void CloseShared(string? problem)
    {
        this.Shared?.Dispose();
        (this.Shared, this.Config.Shared, this.SharingProblem, this.toShare) = (null, null, problem, null);
        this.Config.Save();
        this.Shopper.ReplanSoon();
    }

    private void KeepUpWithShared(DateTime now)
    {
        if (this.Shared is not { } shared) return;
        shared.Tick(now, BagReadable() ? InBag : null);
        if (shared.Loaded && this.toShare is { } entries)
        {
            if (entries.Count > 0) shared.Add(entries);
            this.toShare = null;
        }

        if (shared.Ended is not { } why) return;
        // Crafting may finish what it started.
        if (this.Shopper.Stage != Stage.Crafting) this.Shopper.Stop();
        if (this.Shopper.Stage != Stage.Idle) return;
        // Nobody chose to lose this list, so keep what's left of it.
        this.CloseShared(this.KeepShared() ? $"{why} I saved what's left of it with your lists." : why);
    }

    private PlanMaterial Describe(uint itemId)
    {
        if (!this.described.TryGetValue(itemId, out var known))
        {
            var item = Data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(itemId);
            var origin = this.OriginOf(itemId);
            known = new PlanMaterial
            {
                ItemId = itemId,
                Name = item?.Name.ExtractText() ?? $"Item {itemId}",
                Marketable = item?.ItemSearchCategory.RowId > 0,
                VendorBuyable = origin.SoldForGil,
                Source = item?.ItemUICategory.RowId == SeafoodCategory ? "Fish" : "",
                VulcanGathers = this.GatherBuddy.CanGather(itemId),
            };
            // Ask again later if something wasn't ready yet.
            if (this.SourcesReady && this.GatherBuddy.Available) this.described[itemId] = known;
        }

        return new PlanMaterial { ItemId = itemId, Name = known.Name, Marketable = known.Marketable, VendorBuyable = known.VendorBuyable, Source = known.Source, VulcanGathers = known.VulcanGathers };
    }

    /// <summary>Between zones and at the title screen the bags look empty, which would tell everybody you lost everything.</summary>
    private static unsafe bool BagReadable()
    {
        if (!ClientState.IsLoggedIn || !PlayerState.IsLoaded || Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]) return false;
        var bags = InventoryManager.Instance();
        if (bags == null) return false;
        var first = bags->GetInventoryContainer(InventoryType.Inventory1);
        var crystals = bags->GetInventoryContainer(InventoryType.Crystals);
        return first != null && first->IsLoaded && crystals != null && crystals->IsLoaded;
    }

    public void Begin()
    {
        if (this.SourcesReady) this.Shopper.Begin();
    }

    private void SaveProgress()
    {
        this.Config.CraftingRun = this.Shopper.CraftingRunId;
        this.Config.Save();
    }

    private void OnUpdate(IFramework framework)
    {
        var now = DateTime.UtcNow;
        this.Hunter.Tick(now);
        this.KeepUpWithShared(now);
        this.KeepUpWithGoodbyes();
        // Without the sources every drop would look like something the player has to fetch.
        if (this.SourcesReady && ClientState.IsLoggedIn) this.Shopper.Tick(now, this.cart.IsOpen);
    }

    private void OnCommand(string command, string arguments)
    {
        var words = arguments.Trim().Split(' ', 2);
        switch (words[0].ToLowerInvariant())
        {
            case "join":
                this.cart.IsOpen = true;
                this.cart.AskToJoin(words.Length > 1 ? words[1] : "");
                break;
            case "go":
                this.cart.IsOpen = true;
                this.Begin();
                break;
            case "stop":
                this.Shopper.Stop();
                break;
            case "changelog":
                this.whatsNew.ShowAll();
                break;
            default:
                this.cart.Toggle();
                break;
        }
    }
}
