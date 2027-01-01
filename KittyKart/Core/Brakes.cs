using System;

namespace KittyKart.Core;

/// <summary>
/// vnavmesh can't call off a route it's still working out, and sets off as soon as it has one. So after stopping, this
/// waits for that route and stops again.
/// </summary>
public sealed class Brakes(Func<bool> findingRoute, Action stop)
{
    private bool routeLeft;

    public void Stop()
    {
        stop();
        this.routeLeft = findingRoute();
    }

    /// <summary>Call every frame. False while an old route is still on its way, because a new one can't start yet.</summary>
    public bool Clear()
    {
        if (!this.routeLeft) return true;
        if (findingRoute()) return false;
        stop();
        this.routeLeft = false;
        return true;
    }
}
