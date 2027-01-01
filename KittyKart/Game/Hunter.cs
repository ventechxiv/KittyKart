using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using KittyKart.Core;
using Lumina.Excel.Sheets;

namespace KittyKart.Game;

public sealed record Prey(Monster Monster, MonsterSpot Spot);

/// <summary>Takes you to where a monster lives: teleport, mount up, then fly or ride there. It never fights.</summary>
public sealed class Hunter(Navigation navigation, Func<uint, ItemOrigin> originOf) : ITraveller
{
    private enum Step { Idle, WaitingForYou, Teleporting, WaitingForZone, LoadingMap, Mounting, Moving }

    private const uint MountRoulette = 9; // General action.
    private const float WorthMounting = 40;
    private const float CloseEnough = 5;
    private const int MostTries = 3;

    private readonly Dictionary<uint, (float X, float Z)> aetherytes = FindAetherytes();
    private readonly Brakes brakes = new(() => navigation.FindingRoute, navigation.Stop);
    private Step step;
    private DateTime nextTick;
    private DateTime stepSince;
    private DateTime idleSince;
    private bool askedToMount;
    private bool closingIn;
    private int tries;
    private Vector3 destination;

    public Prey? Target { get; private set; }
    public string Message { get; private set; } = "";
    public bool Travelling => this.step != Step.Idle;

    /// <summary>Every place to hunt for an item: this zone first, then ones you can teleport to, then the busiest.</summary>
    public static List<Prey> Places(ItemOrigin origin)
    {
        var here = Plugin.ClientState.TerritoryType;
        var reachable = Plugin.Aetherytes.Select(a => a.TerritoryId).ToHashSet();
        return origin.Monsters.SelectMany(m => m.Spots.Select(s => new Prey(m, s)))
            .OrderByDescending(p => p.Spot.Territory == here).ThenByDescending(p => reachable.Contains(p.Spot.Territory)).ThenByDescending(p => p.Spot.Sightings).ToList();
    }

    public void GoHunting(uint itemId)
    {
        if (Places(originOf(itemId)).FirstOrDefault() is { } prey) this.Go(prey);
    }

    /// <summary>Moves on to the next known spot, going round in a circle.</summary>
    public void GoToNext(uint itemId)
    {
        // A fixed order, because the usual one changes with the zone you're in.
        var all = originOf(itemId).Monsters.SelectMany(m => m.Spots.Select(s => new Prey(m, s))).OrderBy(p => p.Spot.Territory).ThenByDescending(p => p.Spot.Sightings).ToList();
        if (all.Count > 0) this.Go(all[(all.FindIndex(p => p == this.Target) + 1) % all.Count]);
    }

    public void Go(Prey prey)
    {
        this.Stop();
        this.Target = prey;
        this.tries = 0;
        this.closingIn = false;
        Flag(prey.Spot);
        if (!navigation.Available)
        {
            this.Message = $"{prey.Monster.Name} is flagged on your map. Install vnavmesh and I can take you there.";
            return;
        }

        if (BusyWith() is { } busy)
        {
            this.Enter(Step.WaitingForYou, WaitMessage(prey, busy));
            return;
        }

        this.SetOut(prey);
    }

    private static string WaitMessage(Prey prey, string busy) => $"Next up: {prey.Monster.Name}! It's flagged on your map. I can't travel while you're {busy}, so we'll go right after.";

    private void SetOut(Prey prey)
    {
        if (Plugin.ClientState.TerritoryType == prey.Spot.Territory) this.Enter(Step.LoadingMap, "Checking the map...");
        else this.Teleport(prey);
    }

    public void Stop()
    {
        if (this.step is Step.Moving) this.brakes.Stop();
        this.Enter(Step.Idle, "");
    }

    /// <summary>Opens the map with a flag on the spot.</summary>
    public static unsafe void Flag(MonsterSpot spot, bool open = false)
    {
        var map = AgentMap.Instance();
        if (map == null) return;
        map->FlagMarkerCount = 0;
        map->SetFlagMapMarker(spot.Territory, spot.Map, new Vector3(spot.WorldPosition.X, 0, spot.WorldPosition.Y));
        if (open) map->OpenMap(spot.Map, spot.Territory);
    }

    public void Tick(DateTime now)
    {
        if (!this.brakes.Clear()) return;
        if (this.step == Step.Idle || now < this.nextTick || this.Target is not { } prey) return;
        this.nextTick = now.AddSeconds(0.25);
        var inStep = now - this.stepSince;
        if (Plugin.Condition[ConditionFlag.Unconscious])
        {
            this.Fail("Ouch! I stopped because you were knocked out.");
            return;
        }

        var loading = Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51] || Plugin.Objects.LocalPlayer == null;
        var arrived = Plugin.ClientState.TerritoryType == prey.Spot.Territory;
        if (this.step is not (Step.WaitingForYou or Step.Teleporting or Step.WaitingForZone) && (!arrived || loading))
        {
            this.Fail("I stopped because you left the zone.");
            return;
        }

        switch (this.step)
        {
            case Step.WaitingForYou:
                // A short calm moment, because fights and shop windows often end with a flicker.
                if (BusyWith() is { } busy) this.Enter(Step.WaitingForYou, WaitMessage(prey, busy));
                else if (inStep > TimeSpan.FromSeconds(1)) this.SetOut(prey);
                break;
            case Step.Teleporting or Step.WaitingForZone when arrived && !loading:
                this.Enter(Step.LoadingMap, "Checking the map...");
                break;
            case Step.Teleporting when inStep > TimeSpan.FromSeconds(30) && !loading:
                this.Fail("The teleport didn't go through. Press Go to try again.");
                break;
            case Step.LoadingMap:
                this.LoadMap(prey, inStep);
                break;
            case Step.Mounting:
                this.Mount(inStep);
                break;
            case Step.Moving:
                this.Move(prey, now, inStep);
                break;
        }
    }

    private unsafe void Teleport(Prey prey)
    {
        var target = prey.Spot.WorldPosition;
        var nearest = Plugin.Aetherytes.Where(a => a.TerritoryId == prey.Spot.Territory && a.AetheryteData.ValueNullable?.IsAetheryte == true)
            .MinBy(a => this.aetherytes.TryGetValue(a.AetheryteId, out var at) ? Vector2.Distance(new Vector2(at.X, at.Z), target) : float.MaxValue);
        if (nearest == null)
        {
            this.Enter(Step.WaitingForZone, $"You have no aetheryte in {prey.Spot.Zone}. Head there and I'll guide you the rest of the way.");
            return;
        }

        if (Telepo.Instance()->Teleport(nearest.AetheryteId, nearest.SubIndex)) this.Enter(Step.Teleporting, $"Teleporting to {prey.Spot.Zone}...");
        else this.Fail("Couldn't teleport right now. Press Go to try again.");
    }

    private void LoadMap(Prey prey, TimeSpan inStep)
    {
        if (inStep < TimeSpan.FromSeconds(1)) return; // vnavmesh needs a moment to notice a new zone.
        if (!navigation.Ready)
        {
            var progress = navigation.BuildProgress;
            this.Message = progress is > 0 and < 1 ? $"Learning the way around {prey.Spot.Zone}... {progress:P0}" : $"Learning the way around {prey.Spot.Zone}...";
            if (inStep > TimeSpan.FromMinutes(15)) this.Fail("vnavmesh couldn't load this zone.");
            return;
        }

        if (navigation.Ground(prey.Spot.WorldPosition) is not { } ground)
        {
            this.Fail($"I can't find solid ground there. {prey.Monster.Name} is flagged on your map.");
            return;
        }

        this.destination = ground;
        this.StartMounting(prey);
    }

    private void StartMounting(Prey prey)
    {
        this.askedToMount = false;
        this.Enter(Step.Mounting, $"Off to find {prey.Monster.Name}!");
    }

    private unsafe void Mount(TimeSpan inStep)
    {
        if (Plugin.Condition[ConditionFlag.Mounted])
        {
            // Give the game a moment to decide whether this mount can take off.
            if (inStep > TimeSpan.FromSeconds(0.5)) this.SetOff(Control.CanFly);
            return;
        }

        var player = Plugin.Objects.LocalPlayer!;
        var canMount = Plugin.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(Plugin.ClientState.TerritoryType)?.Mount == true
            && !Plugin.Condition[ConditionFlag.InCombat] && Vector3.Distance(player.Position, this.destination) > WorthMounting;
        if (!canMount || inStep > TimeSpan.FromSeconds(8))
        {
            this.SetOff(false);
            return;
        }

        var actions = ActionManager.Instance();
        if (!this.askedToMount && actions->GetActionStatus(ActionType.GeneralAction, MountRoulette) == 0)
            this.askedToMount = actions->UseAction(ActionType.GeneralAction, MountRoulette);
    }

    private void SetOff(bool fly)
    {
        this.idleSince = default;
        this.Enter(Step.Moving, this.Message);
        if (!navigation.MoveCloseTo(this.destination, fly, CloseEnough)) this.Fail("vnavmesh is busy with something else. Press Go to try again.");
    }

    private void Move(Prey prey, DateTime now, TimeSpan inStep)
    {
        var me = Plugin.Objects.LocalPlayer!.Position;
        var quarry = Closest(prey.Monster.NameId, me);

        // The lists only know roughly where monsters live, so head for a real one as soon as we see it.
        if (quarry != null && !this.closingIn && Flat(quarry.Position, this.destination) < 80)
        {
            this.closingIn = true;
            if (Vector3.Distance(quarry.Position, this.destination) > CloseEnough)
            {
                this.brakes.Stop();
                this.destination = quarry.Position;
                this.StartMounting(prey);
                return;
            }
        }

        if (navigation.Moving)
        {
            this.idleSince = default;
            return;
        }

        if (inStep < TimeSpan.FromSeconds(1)) return;
        if (this.idleSince == default) this.idleSince = now;
        if (now - this.idleSince < TimeSpan.FromSeconds(1)) return;
        if (Vector3.Distance(me, this.destination) < 15)
        {
            this.Enter(Step.Idle, quarry != null
                ? $"Here we are! Go get that {prey.Monster.Name}."
                : $"This is the place, but I don't see any {prey.Monster.Name}. Wait for one, or try the next spot.");
        }
        else if (++this.tries >= MostTries)
        {
            this.Fail($"I got stuck on the way. {prey.Monster.Name} is flagged on your map.");
        }
        else
        {
            this.StartMounting(prey);
        }
    }

    private static IGameObject? Closest(uint nameId, Vector3 to) => Plugin.Objects.OfType<IBattleNpc>()
        .Where(n => n.NameId == nameId && n is { IsDead: false, IsTargetable: true }).MinBy(n => Vector3.Distance(n.Position, to));

    private static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));

    /// <summary>What the player is in the middle of, to go after "you're", or null.</summary>
    public static string? BusyWith()
    {
        var c = Plugin.Condition;
        if (Plugin.Objects.LocalPlayer == null || c[ConditionFlag.BetweenAreas]) return "loading";
        if (c[ConditionFlag.InCombat]) return "fighting";
        if (c[ConditionFlag.BoundByDuty]) return "in a duty";
        if (c[ConditionFlag.Crafting] || c[ConditionFlag.PreparingToCraft]) return "crafting";
        if (c[ConditionFlag.Gathering]) return "gathering";
        if (c[ConditionFlag.OccupiedInQuestEvent] || c[ConditionFlag.OccupiedInEvent] || c[ConditionFlag.OccupiedSummoningBell] || c[ConditionFlag.Occupied]) return "busy";
        return null;
    }

    private void Enter(Step next, string message) => (this.step, this.Message, this.stepSince) = (next, message, DateTime.UtcNow);

    private void Fail(string message)
    {
        this.Stop();
        this.Message = message;
    }

    /// <summary>Aetheryte positions are only stored as icons on the zone map.</summary>
    private static Dictionary<uint, (float X, float Z)> FindAetherytes()
    {
        const byte aetheryteIcon = 3;
        var found = new Dictionary<uint, (float, float)>();
        var markers = Plugin.Data.GetSubrowExcelSheet<MapMarker>();
        foreach (var aetheryte in Plugin.Data.GetExcelSheet<Aetheryte>().Where(a => a.IsAetheryte))
        {
            if (aetheryte.Territory.ValueNullable?.Map.ValueNullable is not { } map || markers.GetRowOrDefault(map.MapMarkerRange) is not { } icons) continue;
            foreach (var icon in icons.Where(i => i.DataType == aetheryteIcon && i.DataKey.RowId == aetheryte.RowId))
                found[aetheryte.RowId] = (((icon.X - 1024f) / (map.SizeFactor / 100f)) - map.OffsetX, ((icon.Y - 1024f) / (map.SizeFactor / 100f)) - map.OffsetY);
        }

        return found;
    }
}
