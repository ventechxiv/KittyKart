using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KittyKart.Core;

// What GatherBuddy Reborn's automation IPC sends and expects. See docs/AutomationIPC.md in its repository.

public class Reply
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
}

public sealed class PlanReply : Reply
{
    public List<PlanMaterial> Materials { get; set; } = [];
}

public sealed class PlanMaterial
{
    public uint ItemId { get; set; }
    public string Name { get; set; } = "";
    public int Required { get; set; }
    public int InBag { get; set; }
    public int Missing { get; set; }
    public string Source { get; set; } = "";
    public bool VulcanGathers { get; set; }
    public bool VendorBuyable { get; set; }
    public bool Marketable { get; set; }

    /// <summary>How many this player's own bag should end up with, when that isn't simply what's required.</summary>
    [JsonIgnore]
    public int? BagTarget { get; set; }
    [JsonIgnore]
    public int ToHold => this.BagTarget ?? this.Required;
}

/// <summary>The answer to starting a run, and the result once it ends.</summary>
public sealed class RunReply : Reply
{
    public string RunId { get; set; } = "";
    public string State { get; set; } = "";
    public string? Reason { get; set; }
    public List<RunItem> Items { get; set; } = [];
    public List<RejectedItem> Rejected { get; set; } = [];

    public bool Completed => this.State == "completed";

    /// <summary>A vendor trip that got to the end of its list, but couldn't get everything. Only the words tell that from being stopped.</summary>
    public bool SkippedSome => this.State == "stopped" && this.Reason?.Contains("' completed with ", StringComparison.Ordinal) == true;
}

public sealed class RunItem
{
    public uint RecipeId { get; set; }
    public uint ItemId { get; set; }
    public string Name { get; set; } = "";
    public int Remaining { get; set; }
    public int GainedNq { get; set; }
    public int GainedHq { get; set; }
    public bool Skipped { get; set; }
}

public sealed class RejectedItem
{
    public uint ItemId { get; set; }
    public string Reason { get; set; } = "";
}

public sealed class RunStatus : Reply
{
    public bool Active { get; set; }
    public bool Paused { get; set; }
    public string? PauseReason { get; set; }
    public int QueueIndex { get; set; }
    public int QueueCount { get; set; }
    public string? CurrentItemName { get; set; }
    public string? AutoGatherStatus { get; set; }

    /// <summary>Only in the gathering status. Null when that couldn't be read.</summary>
    public bool? AutoGatherEnabled { get; set; }

    /// <summary>What a crafting run is doing, such as <see cref="WaitingForGather"/>.</summary>
    public string? State { get; set; }
    public const string WaitingForGather = "WaitingForGather";
    public string? StatusText { get; set; }
    public List<RunItem> Items { get; set; } = [];
}

public static class GatherBuddyMessages
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Never throws: anything unreadable comes back as a reply that isn't Ok.</summary>
    public static T Read<T>(string? json) where T : Reply, new()
    {
        if (string.IsNullOrWhiteSpace(json)) return new T { Error = "GatherBuddy Reborn didn't answer." };
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options) ?? new T { Error = "GatherBuddy Reborn sent an empty answer." };
        }
        catch (JsonException)
        {
            return new T { Error = "GatherBuddy Reborn sent an answer KittyKart can't read. One of them may need an update." };
        }
    }

    /// <summary>Half-made ingredients in the bag are used, but finished items you already own are left alone.</summary>
    /// <remarks>GatherBuddy Reborn also takes repair and materia settings here, but 7.5.8.40 ignores them and uses its own.</remarks>
    public static string CraftRequest(IEnumerable<CartEntry> entries, CraftOptions options) => JsonSerializer.Serialize(new
    {
        Name = "KittyKart",
        Recipes = entries.Where(e => e.Remaining > 0).Select(e => new { e.RecipeId, Items = e.Remaining }),
        SkipIfEnough = true,
        SkipFinalIfEnough = false,
        UseAllHq = options.UseHqIngredients,
    }, Options);

    /// <summary>Vendor quantities are totals to have in the bag, not extra ones to buy.</summary>
    public static string VendorRequest(IEnumerable<PlanMaterial> materials) => JsonSerializer.Serialize(new
    {
        Name = "KittyKart",
        Items = materials.Select(m => new { m.ItemId, Quantity = m.ToHold }),
        GilOnly = true,
    }, Options);

    /// <summary>These quantities are totals to have in the bag too.</summary>
    public static string GatheringRequest(IEnumerable<PlanMaterial> materials) => JsonSerializer.Serialize(new
    {
        Name = "KittyKart",
        Items = materials.Select(m => new { m.ItemId, Quantity = m.ToHold }),
    }, Options);
}
