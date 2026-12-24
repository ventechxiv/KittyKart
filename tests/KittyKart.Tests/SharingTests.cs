using KittyKart.Core;

namespace KittyKart.Tests;

public class SharingTests
{
    // A sword needs 2 ingots and 1 hide. An ingot needs 3 ore. A ring needs 1 ingot. Nails come in threes and need 2 ore.
    private const uint SwordRecipe = 100, IngotRecipe = 101, RingRecipe = 102, NailRecipe = 103;
    private const uint Sword = 10, Ingot = 11, Ring = 12, Nail = 13, Ore = 1, Hide = 2;
    private static readonly RecipeInfo[] Recipes =
    [
        new(SwordRecipe, Sword, 1, [new(Ingot, 2), new(Hide, 1)]), new(IngotRecipe, Ingot, 1, [new(Ore, 3)]),
        new(RingRecipe, Ring, 1, [new(Ingot, 1)]), new(NailRecipe, Nail, 3, [new(Ore, 2)]),
    ];

    private static RecipeInfo? ByRecipe(uint id) => Array.Find(Recipes, r => r.RecipeId == id);
    private static RecipeInfo? ByItem(uint id) => Array.Find(Recipes, r => r.ItemId == id);
    private static CartEntry Make(uint recipe, int quantity) => new() { RecipeId = recipe, Quantity = quantity };

    private static Dictionary<uint, (int Required, int Missing)> Needs(CartEntry[] entries, Dictionary<uint, int>? stock = null) =>
        new TeamNeeds(ByRecipe, ByItem).Of(entries, id => stock?.GetValueOrDefault(id) ?? 0).ToDictionary(n => n.ItemId, n => (n.Required, n.Missing));

    [Fact]
    public void AddsUpSharedIngredientsAndUsesHalfMadeOnes()
    {
        var needs = Needs([Make(SwordRecipe, 2), Make(RingRecipe, 1)]);
        Assert.Equal((5, 5), needs[Ingot]);
        Assert.Equal((15, 15), needs[Ore]);
        needs = Needs([Make(SwordRecipe, 2), Make(RingRecipe, 1)], new() { [Ingot] = 4, [Ore] = 1, [Hide] = 9 });
        Assert.Equal((5, 1), needs[Ingot]);
        Assert.Equal((3, 2), needs[Ore]);
        Assert.Equal((2, 0), needs[Hide]);
        Assert.Equal((4, 4), Needs([Make(NailRecipe, 4)])[Ore]); // Two batches of three.
    }

    [Fact]
    public void SurvivesRecipesThatGoInCircles()
    {
        RecipeInfo a = new(1, 1, 1, [new(2, 1)]), b = new(2, 2, 1, [new(1, 1)]);
        RecipeInfo? Find(uint id) => id == 1 ? a : id == 2 ? b : null;
        Assert.NotEmpty(new TeamNeeds(Find, Find).Of([Make(1, 1)], _ => 0));
    }

    private sealed class FakeLink : IShareLink
    {
        public readonly Queue<LinkEvent> Inbox = [];
        public readonly List<string> Sent = [];
        public bool TryReceive(out LinkEvent next) => this.Inbox.TryDequeue(out next!);
        public void Send(string text) => this.Sent.Add(text);
        public void Dispose() { }
    }

    private readonly FakeLink link = new();
    private readonly SharedListSettings settings = SharedListSettings.New("ABCD2345");
    private DateTime now = new(2026, 12, 22);

    private SharedList Open() => new(this.settings, this.link, ByRecipe, ByItem, id => new PlanMaterial { ItemId = id, Name = $"#{id}", VulcanGathers = id == Ore }, () => { });

    private void Tick(SharedList list, Dictionary<uint, int>? bag = null)
    {
        this.now = this.now.AddSeconds(4);
        list.Tick(this.now, id => bag?.GetValueOrDefault(id) ?? 0);
    }

    private const string State = """{"t":"state","you":1,"entries":[{"r":100,"q":2,"m":0}],"members":[{"id":1,"name":"Miso","online":true,"owner":true,"have":{},"claims":[1]},{"id":2,"name":"Tofu","online":true,"owner":false,"have":{"1":5},"claims":[2]}]}""";

    [Fact]
    public void CountsEverybodysBagsAndShowsWhoJustGotSomething()
    {
        using var list = this.Open();
        this.link.Inbox.Enqueue(new(State));
        this.Tick(list, new() { [Ore] = 1, [99] = 7 });
        Assert.Equal("""{"t":"have","items":{"1":1}}""", this.link.Sent.Single()); // Only what the list needs.
        var ore = list.TeamMaterials.Single(m => m.ItemId == Ore);
        Assert.Equal((12, 6, 6, 7), (ore.Required, ore.InBag, ore.Missing, ore.ToHold));
        Assert.Null(list.RecentGain(Ore, TimeSpan.FromSeconds(8)));
        for (var i = 0; i < 3; i++) this.Tick(list, new() { [Ore] = 1 });
        Assert.Single(this.link.Sent); // Nothing changed, so nothing is sent.
        this.link.Inbox.Enqueue(new("""{"t":"member","member":{"id":2,"name":"Tofu","online":true,"have":{"1":9},"claims":[2]}}"""));
        this.Tick(list, new() { [Ore] = 1 });
        Assert.Equal(("Tofu", 4), (list.RecentGain(Ore, TimeSpan.FromSeconds(8))!.Name, list.RecentGain(Ore, TimeSpan.FromSeconds(8))!.Amount));
        Assert.Equal(2, list.TeamMaterials.Single(m => m.ItemId == Ore).Missing);
        Assert.True(list.IsMine(Ore));
        Assert.Equal("Tofu", list.ClaimedBy(Hide)!.Name);
    }

    [Fact]
    public void AnUnreadableBagNeverLooksEmpty()
    {
        using var list = this.Open();
        this.link.Inbox.Enqueue(new(State));
        this.now = this.now.AddSeconds(4);
        list.Tick(this.now, null);
        Assert.Empty(this.link.Sent);
    }

    [Fact]
    public void FinishedCraftsAreSentAgainUntilTheServerHasThem()
    {
        var list = this.Open();
        this.link.Inbox.Enqueue(new(State));
        this.Tick(list);
        list.CraftingStarted();
        this.link.Sent.Clear();
        list.CrossOff(new() { State = "completed", Items = [new() { RecipeId = SwordRecipe, GainedHq = 1 }] });
        Assert.Contains("\"r\":100,\"n\":2", this.link.Sent.Single());
        var id = this.settings.Unsent.Single().Id;
        this.link.Sent.Clear();
        list = this.Open(); // Reloaded before the answer came.
        this.link.Inbox.Enqueue(new(State));
        this.Tick(list);
        Assert.Contains(this.link.Sent, s => s.Contains(id));
        this.link.Inbox.Enqueue(new($$"""{"t":"ok","op":"{{id}}"}"""));
        this.Tick(list);
        Assert.Empty(this.settings.Unsent);
    }

    [Theory]
    [InlineData("oops")]
    [InlineData("null")]
    [InlineData("""{"t":"later","x":1}""")]
    [InlineData("""{"t":"entries"}""")]
    [InlineData("""{"t":"member"}""")]
    public void OddMessagesDoNoHarm(string text)
    {
        using var list = this.Open();
        this.link.Inbox.Enqueue(new(State));
        this.link.Inbox.Enqueue(new(text));
        this.Tick(list);
        Assert.Null(list.Ended);
        Assert.Equal(2, list.Members.Count());
    }

    [Fact]
    public void CodesAreForgiving()
    {
        Assert.Equal("ABCD2345", ShareServer.CleanCode(" abcd-2345 "));
        Assert.Null(ShareServer.CleanCode("ABCD-234"));
        Assert.Null(ShareServer.CleanCode("ABCD-1111"));
        Assert.Equal("wss://x.test/v1/lists/ABCD2345/ws", ShareServer.Socket("https://x.test", "ABCD2345").ToString());
        Assert.Equal("ws://127.0.0.1:8788/v1/lists/ABCD2345/ws", ShareServer.Socket("http://127.0.0.1:8788", "ABCD2345").ToString());
    }
}

/// <summary>Several players at once against the real server. Start it with "npm run dev" in relay, then set KITTYKART_RELAY.</summary>
public class SharingServerTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("KITTYKART_RELAY");

    private sealed class Player : IDisposable
    {
        private readonly SharedListSettings settings;
        private readonly string name;
        private DateTime now = DateTime.UtcNow;
        public readonly Dictionary<uint, int> Bag = [];
        public SharedList List;

        public Player(string code, string name)
        {
            (this.settings, this.name) = (SharedListSettings.New(code), name);
            this.List = this.Connect();
        }

        private SharedList Connect() => new(this.settings, new ShareLink(ShareServer.Socket(Server!, this.settings.Code), SharedList.Hello(this.settings, this.name)),
            id => id == 100 ? new(100, 10, 1, [new(1, 5), new(2, 1)]) : null, _ => null, id => new PlanMaterial { ItemId = id }, () => { });

        public void Tick() => this.List.Tick(this.now = this.now.AddSeconds(1), id => this.Bag.GetValueOrDefault(id));
        public void Reload() { this.List.Dispose(); this.List = this.Connect(); }
        public int Missing(uint item) => this.List.TeamMaterials.SingleOrDefault(m => m.ItemId == item)?.Missing ?? -1;
        public void Dispose() => this.List.Dispose();
    }

    private static async Task Until(Player[] players, Func<bool> done, string what)
    {
        for (var i = 0; i < 150; i++)
        {
            foreach (var p in players) p.Tick();
            if (done()) return;
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Fail($"Timed out: {what}");
    }

    [Fact]
    public async Task EightPlayersCollectTogether()
    {
        Assert.SkipWhen(Server == null, "KITTYKART_RELAY isn't set");
        var code = await ShareServer.CreateAsync(Server!, TestContext.Current.CancellationToken);
        var players = Enumerable.Range(1, 8).Select(i => new Player(code, $"Kitty {i}")).ToArray();
        var first = players[0];
        await Until(players, () => players.All(p => p.List.Loaded && p.List.Members.Count(m => m.Online) == 8), "everybody joins");
        players[3].List.Add([(100, 8)]);
        await Until(players, () => players.All(p => p.Missing(1) == 40), "everybody sees the list");

        foreach (var p in players) p.List.Claim([1], true);
        await Until(players, () => players.All(p => p.List.Members.Count(m => m.Claims.Contains(1)) == 1), "one kitty gets the item");
        Assert.Single(players.Select(p => p.List.ClaimedBy(1)!.Name).Distinct()); // Everybody sees the same name on it.
        Assert.Single(players, p => p.List.IsMine(1));

        foreach (var p in players) p.Bag[1] = 4;
        await Until(players, () => players.All(p => p.Missing(1) == 8), "everybody's items count");
        players[5].Bag[1] = 12;
        await Until(players, () => players.All(p => p.Missing(1) == 0), "the last ones arrive");

        // Somebody drops out: what they had still counts. Then they come back as themselves.
        players[5].List.Dispose();
        var others = players.Where(p => p != players[5]).ToArray();
        await Until(others, () => others.All(p => p.List.Members.Count(m => m.Online) == 7), "one goes away");
        Assert.Equal(0, first.Missing(1));
        players[5].Reload();
        await Until(players, () => players.All(p => p.List.Members.Count(m => m.Online) == 8), "and comes back");

        first.List.CraftingStarted();
        first.List.CrossOff(new() { State = "completed", Items = [new() { RecipeId = 100 }] });
        await Until(players, () => players.All(p => p.List.Entries.Single().Done), "crossed off for everybody");

        players[7].List.Leave();
        await Until(others[..^1], () => others[..^1].All(p => p.List.Members.Count() == 7), "one leaves");
        players.Single(p => p.List.Me?.Owner == true).List.End();
        await Until(players[..7], () => players[..7].All(p => p.List.Ended != null), "the owner ends it");
        foreach (var p in players) p.Dispose();

        using var late = new Player(code, "Late");
        await Until([late], () => late.List.Ended != null, "an ended list is gone");
    }
}
