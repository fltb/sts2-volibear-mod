using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using Volibear.Core;

namespace Volibear.Interop;

/// <summary>
/// Small, side-effect-free integration surface for mods that want their own content
/// to observe Volibear's Domain. The V1 contract intentionally covers only live
/// queries. It does not replace native summon, death, or combat-end state machines.
/// </summary>
public static class V1
{
    /// <summary>
    /// Returns true when this live player has an active personal Domain. The query
    /// requires the Volibear patch plan to be committed and never mutates combat.
    /// </summary>
    public static bool HasPersonalDomain(Creature player) =>
        PatchPlan.Ready && player is { IsPlayer: true, IsAlive: true } &&
        player.CombatState is { } combat &&
        combat.ContainsCreature(player) &&
        DomainPower.IsActive(player);

    /// <summary>
    /// Returns true when a live enemy's ordinary beneficial summon should be
    /// suppressed by any active player Domain in the current combat. Call this at
    /// the final creation boundary while retaining the native move and cleanup.
    /// </summary>
    public static bool ShouldSuppressEnemySummon(Creature summoner) =>
        PatchPlan.Ready && summoner is { IsEnemy: true, IsPlayer: false, IsAlive: true } &&
        DomainEnemyEffects.ActiveFor(summoner);
}
