using System;
using System.Threading;

namespace Volibear.Core;

/// <summary>
/// Owns the player-visible readiness boundary for Volibear's native patch plan.
/// Individual modules still install through their existing entry points. This state is
/// only committed after every required module has completed, so optional integrations
/// cannot be called from card effects while startup is incomplete.
/// </summary>
public static class PatchPlan
{
    private static int _state;

    /// <summary>True after all required production modules have committed for this process.</summary>
    public static bool Ready => Volatile.Read(ref _state) == 1;

    /// <summary>Resets the plan before a new initializer attempt.</summary>
    internal static void Begin() => Volatile.Write(ref _state, 0);

    /// <summary>Commits the plan after required modules and diagnostics are installed.</summary>
    internal static void Commit()
    {
        if (Ready) throw new InvalidOperationException("Volibear patch plan is already committed.");
        Volatile.Write(ref _state, 1);
    }

    /// <summary>Leaves the plan unavailable after a required initialization failure.</summary>
    internal static void Fail() => Volatile.Write(ref _state, -1);
}
