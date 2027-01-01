using KittyKart.Core;

namespace KittyKart.Tests;

public class ShopperTests
{
    private sealed class FakeGatherBuddy : IGatherBuddy
    {
        public bool Available { get; set; } = true;
        public List<PlanMaterial> Materials = [];
        public List<RunKind> Started = [];
        public List<RunKind> Stopped = [];
        public RunReply? NextResult;
        public RunReply StartReply = new() { Ok = true, RunId = "r" };
        public bool Active = true;
        public List<RunItem> Left = [];
        public string LastRequest = "";
        public PlanReply Plan(string request) => new() { Ok = true, Materials = this.Materials };
        public RunReply Start(RunKind kind, string request) { this.Started.Add(kind); this.LastRequest = request; return this.StartReply; }
        public RunReply Result(RunKind kind, string runId) => this.NextResult ?? new RunReply { Error = "still going" };
        public string? State;
        public bool? Gathering;
        public RunStatus Status(RunKind kind) => kind == RunKind.Gathering && this.State != null
            ? GatherBuddyMessages.Read<RunStatus>($$"""{"active":false,"autoGatherEnabled":{{(this.Gathering is { } on ? on.ToString().ToLowerInvariant() : "null")}}}""")
            : new() { Ok = true, Active = this.Active, Items = this.Left, State = this.State };
        public void Stop(RunKind kind) => this.Stopped.Add(kind);
    }

    private sealed class FakeTraveller : ITraveller
    {
        public List<uint> Hunts = [];
        public void GoHunting(uint itemId) => this.Hunts.Add(itemId);
        public int Stops;
        public void Stop() => this.Stops++;
    }

    private const uint Ore = 1, Vinegar = 2, Hide = 3, Tomestone = 4, Hide2 = 5, Fish = 6, Worm = 7, Spearfish = 8;
    private static readonly Monster Beast = new(9, "Beast", [new(1, 1, "Zone", default, default, 1)]);

    private readonly FakeGatherBuddy gb = new();
    private readonly FakeTraveller feet = new();
    private readonly List<CartEntry> list = [new() { RecipeId = 100, ItemId = 50, Quantity = 2 }];
    private readonly Shopper shopper;
    private readonly Dictionary<uint, int> bag = [];
    private bool catchFish = true, useHq;
    private string? busy;
    private IShoppingList? current;
    private DateTime now = new(2026, 12, 22);

    public ShopperTests() => this.shopper = new Shopper(this.gb, this.feet, id => id switch
    {
        Vinegar or Worm => new(true, 5, [], []),
        Fish => ItemOrigin.Unknown with { Fish = new(false, false, [new(Worm, "Worm")]) },
        Spearfish => ItemOrigin.Unknown with { Fish = new(true, false, []) },
        Hide or Hide2 => new(false, 0, [Beast], []),
        _ => ItemOrigin.Unknown,
    }, id => this.bag.GetValueOrDefault(id), id => this.bag.GetValueOrDefault(id), () => this.current ?? new OwnList(this.list), () => new(this.useHq, this.catchFish), () => { }, () => this.busy);

    private static PlanMaterial Need(uint id, bool gathers = false, bool vendor = false, string source = "Other") => new() { ItemId = id, Name = $"#{id}", Required = 3, Missing = 3, VulcanGathers = gathers, VendorBuyable = vendor, Source = source };

    private void Wait(int seconds = 4)
    {
        this.now = this.now.AddSeconds(seconds);
        this.shopper.Tick(this.now, true);
    }

    [Fact]
    public void WorksThroughBuyingHuntingWaitingAndCraftingInOrder()
    {
        this.gb.Materials = [Need(Ore, gathers: true), Need(Vinegar, vendor: true), Need(Hide), Need(Tomestone)];
        this.shopper.Begin();
        Assert.Equal(Stage.Buying, this.shopper.Stage);
        this.gb.Materials[1].Missing = 0;
        this.gb.NextResult = new() { Ok = true, State = "completed" };
        this.Wait();
        Assert.Equal(Stage.Hunting, this.shopper.Stage);
        Assert.Equal([Hide], this.feet.Hunts);
        this.Wait();
        Assert.Equal(Stage.Hunting, this.shopper.Stage);
        this.gb.Materials[2].Missing = 0;
        this.Wait();
        Assert.Equal(Stage.WaitingForYou, this.shopper.Stage);
        Assert.Equal([RunKind.Vendor], this.gb.Started); // No crafting with something missing.
        this.gb.NextResult = null;
        this.gb.Materials[3].Missing = 0;
        this.Wait();
        Assert.Equal(Stage.Crafting, this.shopper.Stage);
        this.gb.NextResult = new() { Ok = true, State = "completed", Items = [new() { RecipeId = 100, GainedNq = 2 }] };
        this.Wait();
        Assert.Equal(Stage.Idle, this.shopper.Stage);
        Assert.False(this.shopper.Failed);
        Assert.True(this.list[0].Done);
        Assert.Equal([RunKind.Vendor, RunKind.Crafting], this.gb.Started);
    }

    [Fact]
    public void ItemsTheVendorCannotSellAreNotBoughtForever()
    {
        this.gb.Materials = [Need(Vinegar, vendor: true)];
        this.gb.NextResult = new() { Ok = true, State = "completed" };
        this.shopper.Begin();
        this.Wait();
        Assert.Equal(Stage.WaitingForYou, this.shopper.Stage);
        Assert.Single(this.gb.Started);
    }

    [Fact]
    public void ARejectedShoppingTripBecomesYourJob()
    {
        this.gb.Materials = [Need(Vinegar, vendor: true)];
        this.gb.StartReply = new() { Error = "none", Rejected = [new() { ItemId = Vinegar }] };
        this.shopper.Begin();
        Assert.Equal(Stage.WaitingForYou, this.shopper.Stage);
    }

    [Fact]
    public void AFailedShoppingTripStopsInsteadOfRetrying()
    {
        this.gb.Materials = [Need(Vinegar, vendor: true)];
        this.shopper.Begin();
        this.gb.NextResult = new() { Ok = true, State = "stopped", Reason = "Not enough gil." };
        this.Wait();
        Assert.Equal((Stage.Idle, true), (this.shopper.Stage, this.shopper.Failed));
        Assert.Contains("Not enough gil.", this.shopper.Message);
    }

    [Fact]
    public void OneThingTheVendorTripSkippedDoesNotHoldUpTheRest()
    {
        this.gb.Materials = [Need(Vinegar, vendor: true), Need(Ore, vendor: true)];
        this.shopper.Begin();
        this.gb.Materials[1].Missing = 0;
        this.gb.NextResult = new() { Ok = true, State = "stopped", Reason = "Vendor list '[IPC] KittyKart' completed with 1 skipped entry." };
        this.Wait();
        Assert.Equal((Stage.WaitingForYou, false), (this.shopper.Stage, this.shopper.Failed));
        Assert.Equal(Aisle.FetchYourself, this.shopper.Shelf.Single(s => s.Material.ItemId == Vinegar).Aisle);
        Assert.Single(this.gb.Started);
    }

    [Fact]
    public void SkippingAHuntMovesOnButStillNeedsTheItem()
    {
        this.gb.Materials = [Need(Hide), Need(Hide2)];
        this.shopper.Begin();
        this.shopper.SkipHunt();
        Assert.Equal([Hide, Hide2], this.feet.Hunts);
        this.shopper.SkipHunt();
        Assert.Equal(Stage.WaitingForYou, this.shopper.Stage);
        Assert.Empty(this.gb.Started);
    }

    [Fact]
    public void StoppingWhileCraftingStillCrossesOffWhatWasMade()
    {
        this.gb.Materials = [Need(Ore, gathers: true)];
        this.shopper.Begin();
        this.shopper.Stop();
        Assert.Equal([RunKind.Crafting], this.gb.Stopped);
        this.gb.NextResult = new() { Ok = true, State = "stopped", Items = [new() { RecipeId = 100, GainedHq = 1 }] };
        this.Wait();
        Assert.Equal(Stage.Idle, this.shopper.Stage);
        Assert.Equal(1, this.list[0].Remaining);
    }

    [Fact]
    public void GivesUpWhenARunDisappears()
    {
        this.gb.Materials = [Need(Ore, gathers: true)];
        this.shopper.Begin();
        this.Wait(60);
        Assert.Equal(Stage.Crafting, this.shopper.Stage);
        this.gb.Active = false;
        this.Wait();
        Assert.Equal(Stage.Crafting, this.shopper.Stage);
        this.Wait(16);
        Assert.Equal((Stage.Idle, true), (this.shopper.Stage, this.shopper.Failed));
    }

    [Fact]
    public void WhatWasMadeBeforeARunDisappearedIsCrossedOff()
    {
        this.gb.Materials = [Need(Ore, gathers: true)];
        this.shopper.Begin();
        this.bag[50] = 1;
        this.Wait();
        this.gb.Active = false;
        this.bag[50] = 9; // Not from crafting.
        this.Wait();
        this.Wait(16);
        Assert.Equal((Stage.Idle, true), (this.shopper.Stage, this.shopper.Failed));
        Assert.Equal(1, this.list[0].Made);
    }

    [Fact]
    public void NothingStartsInTheMiddleOfADutyOrAFight()
    {
        this.gb.Materials = [Need(Tomestone)];
        this.shopper.Begin();
        this.busy = "in a duty";
        this.gb.Materials[0].Missing = 0;
        this.Wait();
        Assert.Equal(Stage.WaitingForYou, this.shopper.Stage);
        Assert.Contains("in a duty", this.shopper.Message);
        Assert.Empty(this.gb.Started);
        this.busy = null;
        this.Wait();
        Assert.Equal(Stage.Crafting, this.shopper.Stage);
    }

    [Theory]
    [InlineData(true, Stage.Crafting)]
    [InlineData(null, Stage.Crafting)]
    [InlineData(false, Stage.Idle)]
    public void GivesUpWhenGatherBuddyWontGather(bool? gathering, Stage expected)
    {
        this.gb.Materials = [Need(Ore, gathers: true)];
        (this.gb.State, this.gb.Gathering) = ("WaitingForGather", gathering);
        this.shopper.Begin();
        this.Wait();
        this.Wait(10);
        Assert.Equal(Stage.Crafting, this.shopper.Stage);
        this.Wait(10);
        Assert.Equal(expected, this.shopper.Stage);
        Assert.Equal(expected == Stage.Idle ? [RunKind.Crafting] : [], this.gb.Stopped);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MentionsTheHqSettingWhenItMayBeTheReason(bool on)
    {
        this.useHq = on;
        this.gb.Materials = [Need(Ore, gathers: true)];
        this.shopper.CraftForEveryone();
        Assert.Equal((Stage.Idle, true), (this.shopper.Stage, this.shopper.Failed));
        Assert.Equal(on, this.shopper.Message.Contains("Use HQ ingredients"));
    }

    [Fact]
    public void BuysBaitThenFishesThenCrafts()
    {
        this.gb.Materials = [Need(Fish, gathers: true, source: "Fish")];
        this.shopper.Begin();
        Assert.Equal(Stage.Buying, this.shopper.Stage);
        Assert.Contains("\"itemId\":7,\"quantity\":20", this.gb.LastRequest);
        this.bag[Worm] = 20;
        this.gb.NextResult = new() { Ok = true, State = "completed" };
        this.Wait();
        Assert.Equal(Stage.Fishing, this.shopper.Stage);
        Assert.Contains("\"itemId\":6,\"quantity\":3", this.gb.LastRequest);
        this.gb.Materials[0].Missing = 0;
        this.Wait();
        Assert.Equal(Stage.Crafting, this.shopper.Stage);
        Assert.Equal([RunKind.Vendor, RunKind.Gathering, RunKind.Crafting], this.gb.Started);
    }

    [Fact]
    public void TheVersatileLureReplacesBait()
    {
        this.bag[FishInfo.VersatileLure] = 1;
        this.gb.Materials = [Need(Fish, gathers: true, source: "Fish")];
        this.shopper.Begin();
        Assert.Equal(Stage.Fishing, this.shopper.Stage);
    }

    [Fact]
    public void BaitNobodySellsBecomesYourJobAndFishingFollowsOnceYouHaveIt()
    {
        this.gb.Materials = [Need(Fish, gathers: true, source: "Fish")];
        this.gb.StartReply = new() { Error = "none", Rejected = [new() { ItemId = Worm }] };
        this.shopper.Begin();
        Assert.Equal(Stage.WaitingForYou, this.shopper.Stage);
        this.gb.StartReply = new() { Ok = true, RunId = "r" };
        this.bag[Worm] = 1;
        this.Wait();
        Assert.Equal(Stage.Fishing, this.shopper.Stage);
    }

    [Fact]
    public void StopsFishingAMinuteAfterTheBaitRunsOut()
    {
        this.bag[Worm] = 20;
        this.gb.Materials = [Need(Fish, gathers: true, source: "Fish")];
        this.gb.Left = [new() { ItemId = Fish, Remaining = 1 }];
        this.shopper.Begin();
        this.Wait(600);
        this.bag[Worm] = 0;
        this.Wait();
        this.Wait(30);
        Assert.Equal(Stage.Fishing, this.shopper.Stage);
        this.Wait(40);
        Assert.Equal((Stage.Idle, true), (this.shopper.Stage, this.shopper.Failed));
        Assert.Equal([RunKind.Gathering], this.gb.Stopped);
    }

    [Fact]
    public void StopsFishingWhenOneOfTwoBaitsRunsOut()
    {
        this.bag[Worm] = 20;
        this.gb.Materials = [Need(Fish, gathers: true, source: "Fish"), Need(Spearfish, gathers: true, source: "Fish")];
        this.gb.Left = [new() { ItemId = Fish, Remaining = 1 }, new() { ItemId = Spearfish, Remaining = 3 }];
        this.shopper.Begin();
        this.Wait();
        this.bag[Worm] = 0;
        this.Wait();
        this.Wait(70);
        Assert.Equal((Stage.Idle, true), (this.shopper.Stage, this.shopper.Failed));
    }

    [Fact]
    public void AFailedFishingTripStopsInsteadOfRetrying()
    {
        this.bag[Worm] = 20;
        this.gb.Materials = [Need(Fish, gathers: true, source: "Fish")];
        this.shopper.Begin();
        this.gb.NextResult = new() { Ok = true, State = "stopped" };
        this.Wait();
        Assert.Equal((Stage.Idle, true), (this.shopper.Stage, this.shopper.Failed));
        Assert.Single(this.gb.Started);
    }

    [Fact]
    public void FishAreLeftToYouWhenFishingIsOff()
    {
        this.catchFish = false;
        this.gb.Materials = [Need(Fish, gathers: true, source: "Fish")];
        this.shopper.Begin();
        Assert.Equal(Stage.WaitingForYou, this.shopper.Stage);
    }

    [Fact]
    public void GoesForBaitOnceFishingIsTurnedOnWhileWaiting()
    {
        this.catchFish = false;
        this.gb.Materials = [Need(Fish, gathers: true, source: "Fish")];
        this.shopper.Begin();
        this.catchFish = true;
        this.Wait();
        Assert.Equal(Stage.Buying, this.shopper.Stage);
    }

    [Fact]
    public void GoesForBaitWhenAFishIsAddedWhileWaiting()
    {
        this.gb.Materials = [Need(Tomestone)];
        this.shopper.Begin();
        this.gb.Materials = [Need(Tomestone), Need(Fish, gathers: true, source: "Fish")];
        this.Wait();
        Assert.Equal(Stage.WaitingForYou, this.shopper.Stage);
        this.gb.Materials[0].Missing = 0;
        this.Wait();
        Assert.Equal(Stage.Buying, this.shopper.Stage);
    }

    [Fact]
    public void WithoutGatherBuddyNothingStarts()
    {
        this.gb.Available = false;
        this.shopper.Begin();
        Assert.Equal((Stage.Idle, true), (this.shopper.Stage, this.shopper.Failed));
    }

    private sealed class Team : IShoppingList
    {
        public IReadOnlyList<CartEntry> Entries { get; } = [new() { RecipeId = 100, Quantity = 1 }];
        public List<PlanMaterial> Materials = [];
        public HashSet<uint> Mine = [];
        public IReadOnlyDictionary<uint, int>? CrossedOff;
        public IReadOnlyList<PlanMaterial> TeamMaterials => this.Materials;
        public bool IsMine(uint itemId) => this.Mine.Contains(itemId);
        public bool Counted = true;
        public bool CountedSince(DateTime when) => this.Counted;
        public void CraftingStarted() { }
        public void CrossOff(IReadOnlyDictionary<uint, int> made) => this.CrossedOff = made;
    }

    [Fact]
    public void NothingIsHuntedBeforeTheBagIsCountedAgain()
    {
        Shopper kitty = new(this.gb, this.feet, _ => new(true, 5, [Beast], []), _ => 0, _ => 0, () => this.current!, () => new(false), () => { });
        var hide = Need(Hide, vendor: true);
        var team = new Team { Materials = [hide], Mine = [Hide], Counted = false };
        this.current = team;
        void Wait() => kitty.Tick(this.now = this.now.AddSeconds(4), true);
        kitty.Begin();
        this.gb.NextResult = new() { Ok = true, State = "completed" };
        Wait();
        Assert.Equal(Stage.Buying, kitty.Stage);
        (hide.Missing, team.Counted) = (0, true);
        Wait();
        Assert.Equal(Stage.Idle, kitty.Stage);
        Assert.Empty(this.feet.Hunts);
    }

    [Fact]
    public void OnASharedListItOnlyFetchesWhatYouTickedAndNeverCraftsByItself()
    {
        var ore = Need(Ore, gathers: true);
        ore.BagTarget = 11; // Others have some, and this player holds 8 already.
        var team = new Team { Materials = [ore, Need(Vinegar, vendor: true), Need(Hide), Need(Tomestone)] };
        this.current = team;
        this.shopper.Begin();
        Assert.Equal((Stage.Idle, "Tick the things you'll get first."), (this.shopper.Stage, this.shopper.Message));
        team.Mine = [Ore];
        this.shopper.Begin();
        Assert.Equal(Stage.Gathering, this.shopper.Stage);
        Assert.Contains("\"itemId\":1,\"quantity\":11}]", this.gb.LastRequest);
        ore.Missing = 0;
        this.gb.NextResult = new() { Ok = true, State = "completed" };
        this.Wait();
        Assert.Equal((Stage.Idle, false), (this.shopper.Stage, this.shopper.Failed));
        Assert.Equal([RunKind.Gathering], this.gb.Started);
        Assert.Empty(this.feet.Hunts);
    }

    [Fact]
    public void CraftingForEveryoneNeedsItAllInYourOwnBag()
    {
        var team = new Team();
        this.current = team;
        this.gb.Materials = [Need(Ore, gathers: true)];
        this.shopper.CraftForEveryone();
        Assert.Equal((Stage.Idle, true), (this.shopper.Stage, this.shopper.Failed));
        Assert.Contains("3 #1", this.shopper.Message);
        this.gb.Materials[0].Missing = 0;
        this.shopper.CraftForEveryone();
        Assert.Equal(Stage.Crafting, this.shopper.Stage);
        this.gb.NextResult = new() { Ok = true, State = "completed" };
        this.Wait();
        Assert.NotNull(team.CrossedOff);
    }

    [Fact]
    public void ThingsAFriendAddsDuringATripAreBoughtToo()
    {
        Shopper kitty = new(this.gb, this.feet, _ => new(true, 5, [Beast], []), _ => 0, _ => 0, () => this.current!, () => new(false), () => { });
        var hide = Need(Hide, vendor: true);
        this.current = new Team { Materials = [hide], Mine = [Hide] };
        void Wait() => kitty.Tick(this.now = this.now.AddSeconds(4), true);
        kitty.Begin();
        this.gb.NextResult = new() { Ok = true, State = "completed" };
        (hide.Required, hide.InBag, hide.Missing, hide.BagTarget) = (8, 3, 5, 8); // Got all 3, but now 8 are needed.
        Wait();
        Assert.Equal(Stage.Buying, kitty.Stage);
        Assert.Empty(this.feet.Hunts);
        Assert.Contains("\"quantity\":8", this.gb.LastRequest);
        Wait(); // This time nothing came back, so the shops don't have it.
        Assert.Equal(Stage.Hunting, kitty.Stage);
        Assert.Equal(2, this.gb.Started.Count);
    }

    [Fact]
    public void WaitingForSomebodyElsesBaitNeverStartsCrafting()
    {
        var team = new Team { Materials = [Need(Fish, gathers: true, source: "Fish"), Need(Worm, vendor: true)], Mine = [Fish] };
        this.current = team;
        this.shopper.Begin();
        Assert.Equal(Stage.WaitingForYou, this.shopper.Stage);
        this.Wait();
        Assert.Equal(Stage.WaitingForYou, this.shopper.Stage);
        Assert.Empty(this.gb.Started);
        this.bag[Worm] = 1;
        this.Wait();
        Assert.Equal(Stage.Fishing, this.shopper.Stage);
    }

    [Fact]
    public void LosingGatherBuddyOnAHuntStopsTheTravelling()
    {
        this.gb.Materials = [Need(Hide)];
        this.shopper.Begin();
        var before = this.feet.Stops;
        this.gb.Available = false;
        this.Wait();
        Assert.Equal((Stage.Idle, true), (this.shopper.Stage, this.shopper.Failed));
        Assert.Equal(before + 1, this.feet.Stops);
    }

    [Fact]
    public void ASharedListKeepsUpDuringATrip()
    {
        var ore = Need(Ore, gathers: true);
        this.current = new Team { Materials = [ore], Mine = [Ore] };
        this.shopper.Begin();
        this.Wait();
        ore.Missing = 0; // A friend got the rest.
        this.Wait();
        Assert.Equal(Stage.Gathering, this.shopper.Stage);
        Assert.Equal(Aisle.InBag, this.shopper.Shelf.Single().Aisle);
    }
}
