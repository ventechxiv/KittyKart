using System;
using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using KittyKart.Core;

namespace KittyKart.Game;

/// <summary>Talks to vnavmesh, which walks and flies the character around.</summary>
public sealed class Navigation(IDalamudPluginInterface pi, IPluginLog log)
{
    private readonly ICallGateSubscriber<bool> isReady = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
    private readonly ICallGateSubscriber<float> buildProgress = pi.GetIpcSubscriber<float>("vnavmesh.Nav.BuildProgress");
    private readonly ICallGateSubscriber<Vector3, bool, float, Vector3?> pointOnFloor = pi.GetIpcSubscriber<Vector3, bool, float, Vector3?>("vnavmesh.Query.Mesh.PointOnFloor");
    private readonly ICallGateSubscriber<Vector3, bool, float, bool> moveCloseTo = pi.GetIpcSubscriber<Vector3, bool, float, bool>("vnavmesh.SimpleMove.PathfindAndMoveCloseTo");
    private readonly ICallGateSubscriber<bool> pathfinding = pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
    private readonly ICallGateSubscriber<bool> running = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
    private readonly ICallGateSubscriber<object> stop = pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop");

    public bool Available => this.isReady.HasFunction;

    /// <summary>False while the zone's map is still loading, which can take minutes the first time.</summary>
    public bool Ready => this.Try(this.isReady.InvokeFunc);

    public float BuildProgress => this.Try(this.buildProgress.InvokeFunc);

    public bool FindingRoute => this.Try(this.pathfinding.InvokeFunc);

    public bool Moving => this.FindingRoute || this.Try(this.running.InvokeFunc);

    /// <summary>The ground at this spot, searching down from the sky.</summary>
    public Vector3? Ground(Vector2 at)
    {
        foreach (var reach in stackalloc float[] { 5, 20, 40 })
            if (this.Try(() => this.pointOnFloor.InvokeFunc(new Vector3(at.X, 1024, at.Y), false, reach)) is { } floor)
                return floor;
        return null;
    }

    public bool MoveCloseTo(Vector3 to, bool fly, float range) => this.Try(() => this.moveCloseTo.InvokeFunc(to, fly, range));

    /// <summary>Only stops what's moving already. <see cref="Brakes"/> does the rest.</summary>
    public void Stop() => this.Try(() => { if (this.stop.HasAction) this.stop.InvokeAction(); return true; });

    private T? Try<T>(Func<T> call)
    {
        try
        {
            return call();
        }
        catch (Exception e)
        {
            log.Warning(e, "vnavmesh call failed");
            return default;
        }
    }
}
