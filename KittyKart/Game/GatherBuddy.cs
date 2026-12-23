using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using KittyKart.Core;

namespace KittyKart.Game;

/// <summary>Talks to GatherBuddy Reborn, which does all the buying, gathering and crafting.</summary>
public sealed class GatherBuddy(IDalamudPluginInterface pi, IPluginLog log) : IGatherBuddy
{
    private const string Prefix = "GatherBuddyReborn.";
    private const int KnownVersion = 1;

    private readonly ICallGateSubscriber<int> version = pi.GetIpcSubscriber<int>(Prefix + "Automation.ApiVersion");
    private readonly ICallGateSubscriber<string, string> plan = pi.GetIpcSubscriber<string, string>(Prefix + "Vulcan.GetPlan");
    private readonly ICallGateSubscriber<string, string> startCrafting = pi.GetIpcSubscriber<string, string>(Prefix + "Vulcan.StartList");
    private readonly ICallGateSubscriber<string, string> startVendor = pi.GetIpcSubscriber<string, string>(Prefix + "Vendor.StartList");
    private readonly ICallGateSubscriber<string, string> startGathering = pi.GetIpcSubscriber<string, string>(Prefix + "AutoGather.StartList");
    private readonly ICallGateSubscriber<string, string> craftingResult = pi.GetIpcSubscriber<string, string>(Prefix + "Vulcan.GetResult");
    private readonly ICallGateSubscriber<string, string> vendorResult = pi.GetIpcSubscriber<string, string>(Prefix + "Vendor.GetResult");
    private readonly ICallGateSubscriber<string, string> gatheringResult = pi.GetIpcSubscriber<string, string>(Prefix + "AutoGather.GetResult");
    private readonly ICallGateSubscriber<string> craftingStatus = pi.GetIpcSubscriber<string>(Prefix + "Vulcan.GetStatus");
    private readonly ICallGateSubscriber<string> vendorStatus = pi.GetIpcSubscriber<string>(Prefix + "Vendor.GetRunStatus");
    private readonly ICallGateSubscriber<string> gatheringStatus = pi.GetIpcSubscriber<string>(Prefix + "AutoGather.GetRunStatus");
    private readonly ICallGateSubscriber<bool> stopCrafting = pi.GetIpcSubscriber<bool>(Prefix + "Vulcan.Stop");
    private readonly ICallGateSubscriber<bool> stopVendor = pi.GetIpcSubscriber<bool>(Prefix + "Vendor.Stop");
    private readonly ICallGateSubscriber<bool> stopGathering = pi.GetIpcSubscriber<bool>(Prefix + "AutoGather.Stop");
    private readonly ICallGateSubscriber<uint, bool> canGather = pi.GetIpcSubscriber<uint, bool>(Prefix + "AutoGather.CanGather");
    private readonly ICallGateSubscriber<string, string?> setting = pi.GetIpcSubscriber<string, string?>(Prefix + "Config.Get");

    public bool Available => this.version.HasFunction && this.Try(this.version.InvokeFunc) == KnownVersion;

    /// <summary>Running, but with an IPC this version of KittyKart doesn't know.</summary>
    public bool Mismatched => this.version.HasFunction && !this.Available;

    public PlanReply Plan(string request) => GatherBuddyMessages.Read<PlanReply>(this.Try(() => this.plan.InvokeFunc(request)));

    public RunReply Start(RunKind kind, string request)
    {
        log.Information($"Starting {kind}: {request}");
        var json = this.Try(() => Pick(kind, this.startVendor, this.startGathering, this.startCrafting).InvokeFunc(request));
        log.Information($"{kind} answered: {json}");
        return GatherBuddyMessages.Read<RunReply>(json);
    }

    public RunReply Result(RunKind kind, string runId) => GatherBuddyMessages.Read<RunReply>(this.Try(() => Pick(kind, this.vendorResult, this.gatheringResult, this.craftingResult).InvokeFunc(runId)));

    public RunStatus Status(RunKind kind) => GatherBuddyMessages.Read<RunStatus>(this.Try(Pick(kind, this.vendorStatus, this.gatheringStatus, this.craftingStatus).InvokeFunc));

    public void Stop(RunKind kind) => this.Try(Pick(kind, this.stopVendor, this.stopGathering, this.stopCrafting).InvokeFunc);

    /// <summary>Reads one of GatherBuddy Reborn's settings. Null when it doesn't have it.</summary>
    public string? Setting(string path) => this.setting.HasFunction ? this.Try(() => this.setting.InvokeFunc(path)) : null;

    public bool CanGather(uint itemId) => this.canGather.HasFunction && this.Try(() => this.canGather.InvokeFunc(itemId));

    private static T Pick<T>(RunKind kind, T vendor, T gathering, T crafting) => kind switch { RunKind.Vendor => vendor, RunKind.Gathering => gathering, _ => crafting };

    private T? Try<T>(Func<T> call)
    {
        try
        {
            return call();
        }
        catch (Exception e)
        {
            log.Warning(e, "GatherBuddy Reborn call failed");
            return default;
        }
    }
}
