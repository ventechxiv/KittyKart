using System;
using System.Collections.Generic;
using System.Linq;

namespace KittyKart.Core;

public enum RunKind { Vendor, Gathering, Crafting }

public interface IGatherBuddy
{
    bool Available { get; }
    PlanReply Plan(string request);
    RunReply Start(RunKind kind, string request);

    /// <summary>Not Ok until the run has ended.</summary>
    RunReply Result(RunKind kind, string runId);

    RunStatus Status(RunKind kind);
    void Stop(RunKind kind);
}

public interface ITraveller
{
    /// <summary>Heads for the monsters that drop this item.</summary>
    void GoHunting(uint itemId);

    void Stop();
}

public enum Stage { Idle, Buying, Hunting, WaitingForYou, Crafting, Fishing, Gathering }

public sealed record ShelfItem(PlanMaterial Material, ItemOrigin Origin, Aisle Aisle, bool Mine = true);

/// <summary>
/// On a shared list it only gets what this player said they'd get, and crafting is a separate button.
/// Otherwise it works through the list: buy, hunt, fish, wait for whatever only the player can get, then gather and craft.
/// Crafting never starts while something is missing, because GatherBuddy Reborn would skip those recipes.
/// </summary>
/// <param name="busy">What the player is in the middle of, such as "in a duty", or null.</param>
/// <param name="onPlayer">Also counts what's worn or in the armoury chest. Null when it can't be read right now.</param>
public sealed class Shopper(IGatherBuddy gatherBuddy, ITraveller traveller, Func<uint, ItemOrigin> originOf, Func<uint, int> inBag, Func<uint, int?> onPlayer, Func<IShoppingList> current, Func<CraftOptions> options, Action save, Func<string?>? busy = null)
{
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PlanEvery = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan LostAfter = TimeSpan.FromSeconds(15);

    private const int CastsPerFish = 4;
    private const int FewestBait = 20;
    private const int MostBait = 999;
    private static readonly TimeSpan LastCast = TimeSpan.FromMinutes(1);

    private readonly HashSet<uint> cantFetch = [];
    private readonly HashSet<uint> skippedHunts = [];

    /// <summary>What the running trip should get, and how many should end up in the bag.</summary>
    private Dictionary<uint, int> sentFor = [];
    private string runId = "";
    private DateTime nextPoll;
    private DateTime nextPlan;
    private DateTime? quietSince;
    private DateTime? baitGoneSince;
    private DateTime? tripEnded;
    private bool movingOn;
    private DateTime? refusedSince;

    public Stage Stage { get; private set; }
    public string Message { get; private set; } = "";
    public bool Failed { get; private set; }
    public IReadOnlyList<ShelfItem> Shelf { get; private set; } = [];
    public string? PlanError { get; private set; }
    public RunStatus? Status { get; private set; }

    /// <summary>The ingredient being hunted right now.</summary>
    public uint HuntingFor { get; private set; }

    /// <summary>The crafting run to pick up again if the plugin reloads in the middle of one.</summary>
    public string CraftingRunId => this.Stage == Stage.Crafting ? this.runId : "";

    /// <summary>What that run should make.</summary>
    public CraftNotes CraftingNotes { get; private set; } = new();

    /// <summary>On a shared list, for whoever ended up with all the ingredients.</summary>
    public void CraftForEveryone()
    {
        if (this.Stage != Stage.Idle || current().Entries.All(e => e.Done)) return;
        traveller.Stop();
        var plan = gatherBuddy.Plan(GatherBuddyMessages.CraftRequest(current().Entries, options()));
        var missing = plan.Materials.Where(m => m.Missing > 0).ToList();
        if (!plan.Ok) this.Finish(plan.Error ?? "GatherBuddy Reborn couldn't plan this list.", failed: true);
        else if (missing.Count > 0) this.Finish($"You don't have everything on you yet. Still missing: {string.Join(", ", missing.Take(6).Select(m => $"{m.Missing:N0} {m.Name}"))}{(missing.Count > 6 ? $" and {missing.Count - 6} more" : "")}.{(options().UseHqIngredients ? " With \"Use HQ ingredients\" on, half-made things only count if they're high quality. You can turn that off in the settings." : "")}", failed: true);
        else this.StartCrafting();
    }

    public void Begin()
    {
        if (this.Stage != Stage.Idle) return;
        this.cantFetch.Clear();
        this.skippedHunts.Clear();
        traveller.Stop(); // Never steer at the same time as GatherBuddy Reborn.
        this.NextStep();
    }

    public void PickUpCrafting(string id, CraftNotes notes)
    {
        if (id.Length == 0 || this.Stage != Stage.Idle) return;
        (this.runId, this.CraftingNotes) = (id, notes);
        this.Enter(Stage.Crafting, "Checking on the crafting...");
    }

    public void SkipHunt()
    {
        if (this.Stage != Stage.Hunting) return;
        this.skippedHunts.Add(this.HuntingFor);
        this.MoveOn();
    }

    /// <summary>
    /// The last thing may turn up in the middle of a duty or a fight. GatherBuddy Reborn doesn't wait for that to end, and
    /// would keep trying to change jobs.
    /// </summary>
    private void MoveOn()
    {
        traveller.Stop();
        this.movingOn = true;
        if (busy?.Invoke() is { } why) this.Message = $"I'll carry on once you're no longer {why}.";
        else this.NextStep();
    }

    /// <summary>Always stops our own travelling too, even when it was started by hand.</summary>
    public void Stop()
    {
        traveller.Stop();
        switch (this.Stage)
        {
            case Stage.Idle: return;
            case Stage.Crafting:
                // Stay put until the result arrives, so whatever was finished still gets crossed off.
                gatherBuddy.Stop(RunKind.Crafting);
                this.Message = "Stopping...";
                return;
            case Stage.Buying:
                gatherBuddy.Stop(RunKind.Vendor);
                break;
            case Stage.Fishing or Stage.Gathering:
                gatherBuddy.Stop(RunKind.Gathering);
                break;
        }

        this.Finish("Okay, stopped.");
    }

    public void ReplanSoon() => this.nextPlan = default;

    /// <param name="wantPlan">True while somebody is looking at the list.</param>
    public void Tick(DateTime now, bool wantPlan)
    {
        if (now < this.nextPoll) return;
        this.nextPoll = now + PollEvery;

        if (this.Stage is Stage.Buying or Stage.Fishing or Stage.Gathering or Stage.Crafting)
        {
            this.CheckRun(now);
            // On a shared list, friends keep collecting in the meantime. Your own list would look odd halfway through crafting.
            if (!wantPlan || now < this.nextPlan || current().TeamMaterials == null || this.Stage is not (Stage.Buying or Stage.Fishing or Stage.Gathering or Stage.Crafting)) return;
            this.nextPlan = now + PlanEvery;
            this.Replan();
            return;
        }

        if ((!wantPlan && this.Stage == Stage.Idle) || now < this.nextPlan) return;
        this.nextPlan = now + PlanEvery;
        if (!this.Replan())
        {
            if (this.Stage == Stage.Idle) return;
            traveller.Stop();
            this.Finish(this.PlanError ?? "Lost touch with GatherBuddy Reborn.", failed: true);
            return;
        }

        var stillWaiting = this.Stage switch
        {
            Stage.Hunting => this.Shelf.Any(s => s.Mine && s.Material.ItemId == this.HuntingFor && s.Aisle == Aisle.Hunt),
            Stage.WaitingForYou => this.Shelf.Any(this.NeedsYou),
            _ => true,
        };
        if (!stillWaiting || this.movingOn) this.MoveOn();
    }

    private bool Replan()
    {
        if (current().Entries.All(e => e.Done))
        {
            this.Shelf = [];
            this.PlanError = null;
            return true;
        }

        if (current().TeamMaterials is { } team)
        {
            // Everybody can follow along, even without GatherBuddy Reborn.
            this.PlanError = null;
            this.Stock(team);
            return true;
        }

        if (!gatherBuddy.Available)
        {
            this.Shelf = [];
            this.PlanError = "GatherBuddy Reborn isn't running.";
            return false;
        }

        var plan = gatherBuddy.Plan(GatherBuddyMessages.CraftRequest(current().Entries, options()));
        this.PlanError = plan.Ok ? null : plan.Error ?? "GatherBuddy Reborn couldn't plan this list.";
        if (!plan.Ok) return false;
        this.Stock(plan.Materials);
        return true;
    }

    private void Stock(IEnumerable<PlanMaterial> materials)
    {
        var catchFish = options().CatchFish;
        var shelf = materials.Select(m => this.Sort(m, catchFish)).ToList();
        foreach (var bait in this.BaitFor(shelf).Where(b => shelf.All(s => s.Material.ItemId != b.ItemId)).ToList()) shelf.Add(this.Sort(bait, false) with { Mine = true });
        this.Shelf = shelf;
    }

    private ShelfItem Sort(PlanMaterial material, bool catchFish)
    {
        var origin = originOf(material.ItemId);
        return new ShelfItem(material, origin, Cart.AisleOf(material, origin, this.cantFetch, catchFish), current().IsMine(material.ItemId));
    }

    /// <summary>The bait today's fish need. GatherBuddy Reborn just stands there without it.</summary>
    private IEnumerable<PlanMaterial> BaitFor(IEnumerable<ShelfItem> shelf)
    {
        if (inBag(FishInfo.VersatileLure) > 0) return [];
        return shelf.Where(s => s.Mine && s.Aisle == Aisle.Fish).SelectMany(s => s.Origin.Fish!.Baits.Select(b => (Bait: b, s.Material.Missing))).GroupBy(b => b.Bait).Select(b =>
        {
            var have = inBag(b.Key.ItemId);
            var buyable = originOf(b.Key.ItemId).SoldForGil && !this.cantFetch.Contains(b.Key.ItemId);
            // Bait that can't simply be bought may be scarce, so any amount will do.
            var enough = buyable ? (int)Math.Clamp(b.Sum(f => (long)f.Missing) * CastsPerFish, FewestBait, MostBait) : 1;
            return new PlanMaterial { ItemId = b.Key.ItemId, Name = $"{b.Key.Name} (bait)", Required = enough, InBag = have, Missing = Math.Max(0, enough - have), VendorBuyable = buyable };
        });
    }

    private bool HasBait(FishInfo fish) => fish.Baits.Count == 0 || inBag(FishInfo.VersatileLure) > 0 || fish.Baits.All(b => inBag(b.ItemId) > 0);

    /// <summary>Fish without bait wait too, unless the kitty can buy it. The bait may be something a friend said they'd get.</summary>
    private bool NeedsYou(ShelfItem item) => item.Mine && (item.Aisle is Aisle.Hunt or Aisle.FetchYourself
        || (item.Aisle == Aisle.Fish && !this.HasBait(item.Origin.Fish!) && !item.Origin.Fish!.Baits.All(b => inBag(b.ItemId) > 0 || this.WillBuy(b.ItemId))));

    private bool WillBuy(uint itemId) => this.Shelf.Any(s => s.Mine && s.Aisle == Aisle.Buy && s.Material.ItemId == itemId);

    private void NextStep()
    {
        if (!this.Replan())
        {
            this.Finish(this.PlanError!, failed: true);
            return;
        }

        if (current().Entries.All(e => e.Done))
        {
            this.Finish("Nothing left to make!");
            return;
        }

        var together = current().TeamMaterials != null;
        if (together && !gatherBuddy.Available)
        {
            this.Finish("GatherBuddy Reborn isn't running.", failed: true);
            return;
        }

        if (together && !this.Shelf.Any(s => s.Mine && s.Aisle != Aisle.InBag))
        {
            this.Finish(this.Shelf.All(s => s.Aisle == Aisle.InBag)
                ? "We have everything! Trade it all to whoever is crafting."
                : this.Shelf.Any(s => s.Mine) ? "I got everything you ticked!" : "Tick the things you'll get first.");
            return;
        }

        var toBuy = this.Shelf.Where(s => s.Mine && s.Aisle == Aisle.Buy).Select(s => s.Material).ToList();
        if (toBuy.Count > 0)
        {
            var reply = gatherBuddy.Start(RunKind.Vendor, GatherBuddyMessages.VendorRequest(toBuy));
            this.cantFetch.UnionWith(reply.Rejected.Select(r => r.ItemId));
            if (reply.Ok)
            {
                this.runId = reply.RunId;
                this.SetOut(toBuy);
                this.Enter(Stage.Buying, "Off to the shops!");
            }
            else if (toBuy.All(m => this.cantFetch.Contains(m.ItemId)))
            {
                this.NextStep(); // None of it can be bought, so it needs fetching another way.
            }
            else
            {
                this.Finish(reply.Error ?? "The shopping trip didn't start.", failed: true);
            }

            return;
        }

        if (this.Shelf.FirstOrDefault(s => s.Mine && s.Aisle == Aisle.Hunt && !this.skippedHunts.Contains(s.Material.ItemId)) is { } prey)
        {
            this.HuntingFor = prey.Material.ItemId;
            this.Enter(Stage.Hunting, $"Hunting for {prey.Material.Name}. You do the fighting!");
            traveller.GoHunting(this.HuntingFor);
            return;
        }

        var fish = this.Shelf.Where(s => s.Mine && s.Aisle == Aisle.Fish && this.HasBait(s.Origin.Fish!)).ToList();
        if (fish.Count > 0)
        {
            var reply = gatherBuddy.Start(RunKind.Gathering, GatherBuddyMessages.GatheringRequest(fish.Select(f => f.Material)));
            this.cantFetch.UnionWith(reply.Rejected.Select(r => r.ItemId));
            if (reply.Ok)
            {
                this.runId = reply.RunId;
                this.SetOut(fish.Select(f => f.Material));
                this.Enter(Stage.Fishing, fish.Any(f => f.Origin.Fish!.Timed) ? "Gone fishing! Some of these only bite at certain times, so this can take a while." : "Gone fishing!");
            }
            else if (fish.All(f => this.cantFetch.Contains(f.Material.ItemId)))
            {
                this.NextStep();
            }
            else
            {
                this.Finish(reply.Error ?? "The fishing trip didn't start.", failed: true);
            }

            return;
        }

        var toGather = this.Shelf.Where(s => s.Mine && s.Aisle == Aisle.Gather).Select(s => s.Material).ToList();
        if (together && toGather.Count > 0)
        {
            var reply = gatherBuddy.Start(RunKind.Gathering, GatherBuddyMessages.GatheringRequest(toGather));
            this.cantFetch.UnionWith(reply.Rejected.Select(r => r.ItemId));
            if (reply.Ok)
            {
                this.runId = reply.RunId;
                this.SetOut(toGather);
                this.Enter(Stage.Gathering, "Out gathering!");
            }
            else if (toGather.All(m => this.cantFetch.Contains(m.ItemId)))
            {
                this.NextStep();
            }
            else
            {
                this.Finish(reply.Error ?? "The gathering trip didn't start.", failed: true);
            }

            return;
        }

        var yours = this.Shelf.Count(this.NeedsYou);
        if (yours > 0)
        {
            this.Enter(Stage.WaitingForYou, $"Waiting for you to fetch {yours} ingredient{(yours == 1 ? "" : "s")}. I'll carry on once they're in your bag.");
            return;
        }

        this.StartCrafting();
    }

    private void SetOut(IEnumerable<PlanMaterial> materials) => this.sentFor = materials.ToDictionary(m => m.ItemId, m => m.ToHold);

    private void StartCrafting()
    {
        var wanted = current().Entries.Where(e => !e.Done).ToList();
        var notes = new CraftNotes { Asked = wanted.ToDictionary(e => e.RecipeId, e => e.Remaining), Makes = wanted.ToDictionary(e => e.RecipeId, e => e.ItemId) };
        foreach (var item in wanted.Select(e => e.ItemId).Distinct())
            if (onPlayer(item) is { } count) notes.Has[item] = count;
        var crafting = gatherBuddy.Start(RunKind.Crafting, GatherBuddyMessages.CraftRequest(current().Entries, options()));
        if (!crafting.Ok)
        {
            this.Finish(crafting.Error ?? "Crafting didn't start.", failed: true);
            return;
        }

        (this.runId, this.CraftingNotes) = (crafting.RunId, notes);
        current().CraftingStarted();
        this.Enter(Stage.Crafting, current().TeamMaterials != null ? "Crafting for everyone!" : "Gathering and crafting...");
    }

    private void CheckRun(DateTime now)
    {
        var kind = this.Stage switch { Stage.Buying => RunKind.Vendor, Stage.Fishing or Stage.Gathering => RunKind.Gathering, _ => RunKind.Crafting };
        var result = gatherBuddy.Result(kind, this.runId);
        if (!result.Ok) this.Status = gatherBuddy.Status(kind);
        // Only while it's really going. After a crash, whatever else ended up in the bag wasn't crafted.
        if (kind == RunKind.Crafting && (result.Ok || this.Status!.Active) && this.CraftingNotes.Count(onPlayer)) save();
        if (!result.Ok)
        {
            if (this.Stage == Stage.Fishing && this.OutOfBait(now, this.Status!))
            {
                gatherBuddy.Stop(kind);
                this.Finish("I ran out of bait! Press Go shopping to stock up and carry on.", failed: true);
                return;
            }

            if (kind == RunKind.Crafting && this.WontGather(now, this.Status!))
            {
                gatherBuddy.Stop(kind);
                current().CrossOff(CraftTally.Of(result, this.CraftingNotes).Made);
                this.Finish("GatherBuddy Reborn wouldn't start gathering. Check your chat or its window for the reason. Your gathering gear may not be good enough for something on the list.", failed: true);
                return;
            }

            if (this.Status!.Active) this.quietSince = null;
            else if (now - (this.quietSince ??= now) > LostAfter)
            {
                if (kind == RunKind.Crafting) current().CrossOff(CraftTally.Of(result, this.CraftingNotes).Made);
                this.Finish(kind == RunKind.Crafting
                    ? "Lost track of GatherBuddy Reborn. What I saw getting made is crossed off, but check your bag before starting again."
                    : "Lost track of GatherBuddy Reborn. Check your bag before starting again.", failed: true);
            }

            return;
        }

        if (kind != RunKind.Crafting)
        {
            // What a vendor trip skipped is still missing below, so it's handed to the player and the rest goes on.
            if (!result.Completed && !(kind == RunKind.Vendor && result.SkippedSome))
            {
                this.Finish((kind == RunKind.Vendor
                    ? $"The shopping trip stopped early. {result.Reason}"
                    : $"The {(this.Stage == Stage.Fishing ? "fishing" : "gathering")} trip stopped early. Check your chat for a message from GatherBuddy Reborn. {result.Reason}").Trim(), failed: true);
                return;
            }

            // With an old count, things that were just bought look missing, and the kitty would go and hunt them.
            if (!current().CountedSince(this.tripEnded ??= now)) return;

            // Anything still missing after a finished trip must not be tried again and again, unless friends need more by now.
            var aisle = this.Stage switch { Stage.Buying => Aisle.Buy, Stage.Fishing => Aisle.Fish, _ => Aisle.Gather };
            this.Replan();
            this.cantFetch.UnionWith(this.Shelf.Where(s => s.Aisle == aisle && this.sentFor.TryGetValue(s.Material.ItemId, out var wanted) && s.Material.ToHold <= wanted
                && (aisle != Aisle.Fish || this.HasBait(s.Origin.Fish!))).Select(s => s.Material.ItemId));
            this.NextStep();
            return;
        }

        var tally = CraftTally.Of(result, this.CraftingNotes);
        current().CrossOff(tally.Made);
        if (result.Completed && tally.Short.Count == 0) this.Finish("All done! Everything on the list is made.");
        else if (result.Completed) this.Finish($"I couldn't make all of it. Not finished: {string.Join(", ", tally.Short)}. Check your chat for a message from GatherBuddy Reborn.", failed: true);
        else this.Finish("Crafting stopped. Whatever got made is crossed off.");
    }

    /// <summary>When it refuses, such as for low perception, it says so in chat and then waits for the gathering forever.</summary>
    private bool WontGather(DateTime now, RunStatus status)
    {
        if (status is { Active: true, Paused: false, State: RunStatus.WaitingForGather } && gatherBuddy.Status(RunKind.Gathering).AutoGatherEnabled == false) this.refusedSince ??= now;
        else this.refusedSince = null;
        return now - this.refusedSince > LostAfter;
    }

    /// <summary>
    /// One kind running out is enough, because GatherBuddy Reborn stays with that fish and never gets to the others.
    /// Waits a while after the last piece is used, because that cast may still land the fish.
    /// </summary>
    private bool OutOfBait(DateTime now, RunStatus status)
    {
        var stillWanted = status.Items.Where(i => i.Remaining > 0).Select(i => originOf(i.ItemId).Fish).OfType<FishInfo>().ToList();
        if (stillWanted.All(this.HasBait)) this.baitGoneSince = null;
        else this.baitGoneSince ??= now;
        return now - this.baitGoneSince > LastCast;
    }

    private void Enter(Stage stage, string message)
    {
        (this.Stage, this.Message, this.Failed, this.Status, this.quietSince, this.baitGoneSince, this.tripEnded, this.movingOn, this.refusedSince) = (stage, message, false, null, null, null, null, false, null);
        save();
    }

    private void Finish(string message, bool failed = false)
    {
        this.Enter(Stage.Idle, message);
        this.Failed = failed;
        this.ReplanSoon();
    }
}
