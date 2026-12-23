using System;
using System.Linq;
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

    private const string Command = "/kittykart";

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

    /// <summary>False for the first few seconds, while the item sources load in the background.</summary>
    public bool SourcesReady => this.lookup.IsCompleted;

    public Plugin()
    {
        this.Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        this.lookup = Task.Run(() => new ItemLookup(Data.Excel));
        this.lookup.ContinueWith(t => Log.Error(t.Exception, "Couldn't load the item sources"), TaskContinuationOptions.OnlyOnFaulted);
        this.Recipes = new RecipeBook();
        this.GatherBuddy = new GatherBuddy(PluginInterface, Log);
        this.Navigation = new Navigation(PluginInterface, Log);
        this.Hunter = new Hunter(this.Navigation, this.OriginOf);
        this.Shopper = new Shopper(this.GatherBuddy, this.Hunter, this.OriginOf, InBag, this.Config.Entries,
            () => new CraftOptions(this.Config.UseHqIngredients, this.Config.Repair, this.Config.ExtractMateria, this.Config.CatchFish && this.CantFish == null), this.SaveProgress);
        this.Shopper.PickUpCrafting(this.Config.CraftingRun);

        this.cart = new CartWindow(this);
        this.windows.AddWindow(this.cart);
        this.whatsNew = new WhatsNewWindow(this.Config);
        this.windows.AddWindow(this.whatsNew);
        this.whatsNew.ShowIfUpdated(typeof(Plugin).Assembly.GetName().Version ?? new Version(0, 1));

        Commands.AddHandler(Command, new CommandInfo(this.OnCommand) { HelpMessage = "Open KittyKart. Add: go (start shopping), stop, changelog." });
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
        PluginInterface.UiBuilder.Draw -= this.windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= this.cart.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= this.cart.Toggle;
        this.windows.RemoveAllWindows();
        Commands.RemoveHandler(Command);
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
        // Without the sources every drop would look like something the player has to fetch.
        if (this.SourcesReady && ClientState.IsLoggedIn) this.Shopper.Tick(now, this.cart.IsOpen);
    }

    private void OnCommand(string command, string arguments)
    {
        switch (arguments.Trim().ToLowerInvariant())
        {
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
