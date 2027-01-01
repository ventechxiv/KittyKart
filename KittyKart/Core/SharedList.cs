using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KittyKart.Core;

/// <summary>What's saved about the shared list you're on.</summary>
[Serializable]
public sealed class SharedListSettings
{
    public string Code { get; set; } = "";

    /// <summary>Proves you're the same kitty after a reconnect. Never shown or logged.</summary>
    public string Key { get; set; } = "";

    /// <summary>What the running crafting run was asked to make, by recipe.</summary>
    public Dictionary<uint, int> Making { get; set; } = [];

    /// <summary>The list as last seen, in case it's gone by the next time the game starts.</summary>
    public List<CartEntry> LastSeen { get; set; } = [];

    /// <summary>Finished crafts the server hasn't confirmed yet.</summary>
    public List<FinishedCraft> Unsent { get; set; } = [];

    public static SharedListSettings New(string code) => new() { Code = code, Key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) };
}

[Serializable]
public sealed class FinishedCraft
{
    public string Id { get; set; } = "";
    public Dictionary<uint, int> Made { get; set; } = [];
}

public sealed class Member
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool Online { get; set; }
    public bool Owner { get; set; }
    public Dictionary<uint, int> Have { get; set; } = [];
    public HashSet<uint> Claims { get; set; } = [];
}

/// <summary>Somebody just collected something.</summary>
public sealed record Gain(string Name, int Amount, DateTime At);

/// <summary>
/// A list shared with friends. The server keeps the list and passes on what everybody has. Working out what's still
/// needed happens here, and comes out the same for everybody.
/// </summary>
public sealed class SharedList : IShoppingList, IDisposable
{
    public const int LongestName = 24;

    /// <summary>The server's limit on things to make.</summary>
    public const int MostEntries = 100;
    private const int MostItems = 1000;
    private static readonly TimeSpan CountEvery = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ResendEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ProblemFor = TimeSpan.FromSeconds(10);

    /// <summary>Errors after which this list can't be used any more.</summary>
    internal static readonly HashSet<string> Final = ["not_found", "closed", "full", "version", "not_member"];
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, NumberHandling = JsonNumberHandling.Strict };

    private readonly SharedListSettings settings;
    private readonly IShareLink link;
    private readonly TeamNeeds needs;
    private readonly Func<uint, RecipeInfo?> recipeOf;
    private readonly Func<uint, PlanMaterial> describe;
    private readonly Action save;
    private readonly Dictionary<int, Member> members = [];
    private readonly Dictionary<uint, Gain> gains = [];
    private readonly Dictionary<uint, (int Quantity, DateTime At)> changed = [];
    private List<CartEntry> entries = [];
    private HashSet<uint> everything = [];
    private List<Need>? worked;
    private Dictionary<uint, int>? reported;
    private Dictionary<uint, int>? held;
    private DateTime nextCount;
    private DateTime lastCount;
    private DateTime nextResend;
    private DateTime problemSince;
    private DateTime newsAfter;
    private DateTime now;
    private int me;

    /// <param name="describe">Name and whether it can be gathered or bought. The amounts get filled in here.</param>
    public SharedList(SharedListSettings settings, IShareLink link, Func<uint, RecipeInfo?> recipeOf, Func<uint, RecipeInfo?> recipeFor, Func<uint, PlanMaterial> describe, Action save)
    {
        (this.settings, this.link, this.recipeOf, this.describe, this.save) = (settings, link, recipeOf, describe, save);
        this.needs = new TeamNeeds(recipeOf, recipeFor);
    }

    public static string Hello(SharedListSettings settings, string name) => JsonSerializer.Serialize(new { t = "hello", v = 1, key = settings.Key, name }, Json);

    public string Code => this.settings.Code;
    public bool Connected { get; private set; }

    /// <summary>False until the list has arrived for the first time.</summary>
    public bool Loaded { get; private set; }

    /// <summary>Set when this list can't be used any more, and why.</summary>
    public string? Ended { get; private set; }

    /// <summary>The last thing the server wouldn't do. Goes away by itself.</summary>
    public string? Problem { get; private set; }

    /// <summary>Counts what you just made, even before the server has heard about it.</summary>
    public IReadOnlyList<CartEntry> Entries => !this.Loaded || this.settings.Unsent.Count == 0 ? this.entries : this.Copy();

    /// <summary>A copy of the list that also counts crafts the server hasn't confirmed.</summary>
    public List<CartEntry> Copy() => (this.Loaded ? this.entries : this.settings.LastSeen).Select(e => new CartEntry
    {
        RecipeId = e.RecipeId, ItemId = e.ItemId, Quantity = e.Quantity,
        Made = Math.Min(e.Quantity, e.Made + this.settings.Unsent.Sum(c => c.Made.GetValueOrDefault(e.RecipeId))),
    }).ToList();

    public IEnumerable<Member> Members => this.members.Values.OrderBy(m => m.Id);
    public Member? Me => this.members.GetValueOrDefault(this.me);

    /// <summary>Everything still needed, raw and half-made.</summary>
    public IReadOnlyList<Need> Needs => this.worked ??= this.needs.Of(this.Entries, id => (int)Math.Min(int.MaxValue, this.members.Values.Sum(m => (long)m.Have.GetValueOrDefault(id))));

    public IReadOnlyList<PlanMaterial> TeamMaterials => this.Needs.Where(n => !n.Crafted).Select(n =>
    {
        var material = this.describe(n.ItemId);
        (material.Required, material.InBag, material.Missing) = (n.Required, n.Have, n.Missing);
        material.BagTarget = (this.Me?.Have.GetValueOrDefault(n.ItemId) ?? 0) + n.Missing;
        return material;
    }).ToList();

    public bool IsMine(uint itemId) => this.Me?.Claims.Contains(itemId) == true;

    /// <summary>Who said they'd get this. When two did, the one who's online counts.</summary>
    public Member? ClaimedBy(uint itemId) => this.Members.Where(m => m.Claims.Contains(itemId)).MaxBy(m => m.Online);

    public Gain? RecentGain(uint itemId, TimeSpan within) => this.gains.TryGetValue(itemId, out var gain) && this.now - gain.At < within ? gain : null;

    // ---- changes -----------------------------------------------------------------------------------

    public void Add(IEnumerable<(uint RecipeId, int Quantity)> wanted) => this.Send(new { t = "add", entries = wanted.Select(w => new { r = w.RecipeId, q = Math.Clamp(w.Quantity, 1, CartEntry.Most) }) });
    public void SetQuantity(uint recipeId, int quantity)
    {
        quantity = Math.Clamp(quantity, 1, CartEntry.Most);
        this.changed[recipeId] = (quantity, this.now);
        this.Send(new { t = "set", r = recipeId, q = quantity });
    }

    /// <summary>
    /// How many to make, to show and count on from. For a moment that's what you just set, because answers to earlier clicks
    /// may still be on their way.
    /// </summary>
    public int QuantityOf(CartEntry entry) => this.changed.TryGetValue(entry.RecipeId, out var set) && this.now - set.At < AnswerWithin ? set.Quantity : entry.Quantity;

    public void Remove(uint recipeId) => this.Send(new { t = "drop", r = recipeId });
    public void ClearFinished() => this.Send(new { t = "clear" });
    public void Claim(IEnumerable<uint> items, bool on) => this.Send(new { t = "claim", items, on });
    /// <summary>Takes somebody who's away off the list, with everything they had.</summary>
    public void Forget(int member) => this.Send(new { t = "forget", id = member });

    public bool CountedSince(DateTime when)
    {
        if (this.lastCount >= when) return true;
        this.nextCount = default;
        return false;
    }

    /// <summary>
    /// Until the crafting ends, the others keep seeing what you had when it began. What's used up along the way is
    /// already in something for the list, and mustn't be collected all over again.
    /// </summary>
    public void CraftingStarted()
    {
        this.held = this.Me is { } self ? new(self.Have) : [];
        this.nextCount = default;
        this.settings.Making = this.Entries.Where(e => !e.Done).ToDictionary(e => e.RecipeId, e => e.Remaining);
        this.save();
    }

    private void CraftingEnded()
    {
        (this.settings.Making, this.held, this.nextCount) = ([], null, default);
    }

    public void CrossOff(IReadOnlyDictionary<uint, int> made)
    {
        this.CraftingEnded();
        if (made.Count > 0)
        {
            var craft = new FinishedCraft { Id = Guid.NewGuid().ToString("N"), Made = made.ToDictionary(m => m.Key, m => Math.Min(m.Value, CartEntry.Most)) };
            this.settings.Unsent.Add(craft);
            this.worked = null;
            this.SendCrafts();
        }

        this.save();
    }

    // ---- keeping up --------------------------------------------------------------------------------

    /// <param name="inBag">Null when the bag can't be read right now, such as at the title screen.</param>
    public void Tick(DateTime time, Func<uint, int>? inBag)
    {
        this.now = time;
        while (this.Ended == null && this.link.TryReceive(out var next)) this.Handle(next);
        if (this.Problem != null && time - this.problemSince >= ProblemFor) this.Problem = null;
        if (this.settings.Unsent.Count > 0 && time >= this.nextResend) this.SendCrafts();
        if (!this.Loaded || this.Me is not { } self || inBag == null || time < this.nextCount) return;
        (this.nextCount, this.lastCount) = (time + CountEvery, time);
        var have = this.everything.Select(id => (id, Count: Math.Max(inBag(id), this.held?.GetValueOrDefault(id) ?? 0))).Where(i => i.Count > 0).Take(MostItems).ToDictionary(i => i.id, i => i.Count);
        if (this.held != null) this.held = have;
        if (!Same(self.Have, have))
        {
            this.NoteGains(self, have);
            self.Have = have;
            this.worked = null;
        }

        if (!this.Connected || (this.reported != null && Same(this.reported, have))) return;
        this.reported = have;
        this.Send(new { t = "have", items = have });
    }

    public void Dispose() => this.link.Dispose();

    private void Handle(LinkEvent next)
    {
        if (next.Text == null)
        {
            this.Connected = false;
            this.reported = null;
            this.changed.Clear();
            foreach (var m in this.members.Values) m.Online = false;
            if (next.CloseCode == 4000) this.End("This shared list was opened somewhere else with the same settings.");
            return;
        }

        Message? message;
        try
        {
            message = JsonSerializer.Deserialize<Message>(next.Text, Json);
        }
        catch (JsonException)
        {
            return; // Something a newer server says.
        }

        switch (message?.T)
        {
            case "state":
                (this.me, this.Connected, this.Loaded, this.Problem, this.reported) = (message.You, true, true, null, null);
                this.members.Clear();
                foreach (var m in message.Members ?? []) this.members[m.Id] = m;
                this.SetEntries(message.Entries);
                // After a reload in the middle of crafting, the server still knows what we had.
                if (this.settings.Making.Count > 0 && this.Me is { } self) this.held ??= new(self.Have);
                this.SendCrafts();
                break;
            case "entries":
                this.SetEntries(message.Entries);
                break;
            case "member" when message.Member is { } member:
                if (this.members.TryGetValue(member.Id, out var before))
                {
                    // Our own bag is counted here. What comes back from the server may be older than that.
                    if (member.Id == this.me) member.Have = before.Have;
                    else this.NoteGains(before, member.Have);
                }

                this.members[member.Id] = member;
                this.worked = null;
                break;
            case "gone":
                this.members.Remove(message.Id);
                this.worked = null;
                break;
            case "ok":
                this.settings.Unsent.RemoveAll(c => c.Id == message.Op);
                this.worked = null;
                this.save();
                break;
            case "error" when Final.Contains(message.Code ?? ""):
                this.End(message.Text ?? "This shared list can't be used any more.");
                break;
            case "error":
                (this.Problem, this.problemSince) = (message.Text, this.now);
                this.changed.Clear();
                // Whatever was turned down has to be counted again.
                this.reported = null;
                break;
        }
    }

    /// <summary>Hangs up, or the link would keep coming back for as long as the crafting takes.</summary>
    private void End(string why)
    {
        (this.Ended, this.Connected) = (why, false);
        this.link.Dispose();
    }

    private void SetEntries(List<Entry>? list)
    {
        this.entries = (list ?? []).Select(e => new CartEntry { RecipeId = e.R, ItemId = this.recipeOf(e.R)?.ItemId ?? 0, Quantity = e.Q, Made = e.M }).ToList();
        this.settings.LastSeen = this.entries;
        this.save();
        var all = this.needs.Everything(this.entries);
        if (!all.IsSubsetOf(this.everything)) this.newsAfter = this.now + SettleTime;
        this.everything = all;
        this.worked = null;
        this.nextCount = default;
    }

    private void NoteGains(Member who, Dictionary<uint, int> now)
    {
        // Right after joining, or after the list changes, things people already had get counted. That isn't news.
        if (this.now < this.newsAfter) return;
        foreach (var (item, count) in now)
        {
            var more = count - who.Have.GetValueOrDefault(item);
            if (more > 0) this.gains[item] = new Gain(who.Name, more, this.now);
        }
    }

    private static bool Same(Dictionary<uint, int> a, Dictionary<uint, int> b) => a.Count == b.Count && a.All(i => b.TryGetValue(i.Key, out var n) && n == i.Value);

    /// <summary>Sent again every now and then until the server confirms them. It counts each one only once.</summary>
    private void SendCrafts()
    {
        this.nextResend = this.now + ResendEvery;
        if (!this.Connected) return; // The server only listens after it has let us in.
        foreach (var craft in this.settings.Unsent) this.link.Send(Made(craft));
    }

    internal static string Made(FinishedCraft craft) => JsonSerializer.Serialize(new { t = "made", op = craft.Id, items = craft.Made.Select(m => new { r = m.Key, n = m.Value }) }, Json);

    private void Send(object message) => this.link.Send(JsonSerializer.Serialize(message, Json));

    private sealed class Entry
    {
        public uint R { get; set; }
        public int Q { get; set; }
        public int M { get; set; }
    }

    private sealed class Message
    {
        public string T { get; set; } = "";
        public int You { get; set; }
        public int Id { get; set; }
        public string? Op { get; set; }
        public string? Code { get; set; }

        [JsonPropertyName("message")]
        public string? Text { get; set; }
        public Member? Member { get; set; }
        public List<Member>? Members { get; set; }
        public List<Entry>? Entries { get; set; }
    }
}
