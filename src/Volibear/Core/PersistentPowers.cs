using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using BaseLib.Abstracts;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using Volibear.Content;

namespace Volibear.Core;

/// <summary>Native-owned lifetime. Mutable state is reset by native DeepCloneFields,
/// never shared between canonical models, deployments, owners or battles.</summary>
public abstract class PersistentPower : CustomPowerModel
{
    protected sealed class State
    {
        internal int UsedRound = -1;
        internal int UsedTurn = -1;
        internal int DeployedTurn = -1;
        internal IDisposable? Subscription;
        internal readonly HashSet<CardModel> BlockPlays = new(ReferenceEqualityComparer.Instance);
    }
    protected State Data => GetInternalData<State>();
    protected override object InitInternalData() => new State();
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    // Reuse a shipped rune until per-power artwork is wired; never request a missing vanilla asset.
    public override string CustomPackedIconPath => Presentation.VolibearIcons.ThunderForce;
    public override string CustomBigIconPath => Presentation.VolibearIcons.ThunderForceBig;
    protected bool Live => Owner.IsAlive && Owner.CombatState is not null &&
        CombatManager.Instance.IsInProgress && !CombatManager.Instance.IsOverOrEnding &&
        Owner.Powers.Contains(this);
    protected bool Own(CardModel card) => ReferenceEquals(card.Owner.Creature, Owner);
    protected bool TryFirstThisTurn()
    {
        if (!Live) return false;
        int round = CombatState.RoundNumber, turn = Owner.Player!.PlayerCombatState!.TurnNumber;
        if (Data.UsedRound == round && Data.UsedTurn == turn) return false;
        Data.UsedRound = round;
        Data.UsedTurn = turn;
        return true;
    }
    public override Task AfterRemoved(Creature oldOwner)
    {
        Data.Subscription?.Dispose();
        Data.Subscription = null;
        Data.BlockPlays.Clear();
        return Task.CompletedTask;
    }
}

/// <summary>Each deployment is a native separate power instance. Amount is its
/// configured response value, not a sum standing in for several responders.</summary>
public abstract class InstancedPersistentPower : PersistentPower
{
    public override PowerInstanceType InstanceType => PowerInstanceType.Instanced;
}

[BaseLib.Utils.Attributes.CustomID("VOLIBEAR_STORM_CONDUCTION")]
public sealed class StormConductionPower : InstancedPersistentPower, IOrdinarySegmentResponder
{
    public override string CustomPackedIconPath => "res://VolibearArt/vfx/icons/64/counter_thunder.png";
    public override string CustomBigIconPath => "res://VolibearArt/vfx/icons/256/counter_thunder.png";

    public Task AfterOrdinarySegment(PlayerChoiceContext context, CardModel source, IReadOnlyList<DamageResult> results) =>
        Live && Own(source) ? LightningCmd.DealAllEnemiesWithVisual(context, Owner, Amount, null,
            LightningVisualOrigin.Conduction) : Task.CompletedTask;
}

[BaseLib.Utils.Attributes.CustomID("VOLIBEAR_STANDING")]
public sealed class StandingPower : PersistentPower
{
    public override string CustomPackedIconPath => "res://VolibearArt/vfx/icons/64/retain_armor.png";
    public override string CustomBigIconPath => "res://VolibearArt/vfx/icons/256/retain_armor.png";
    public static async Task Deploy(PlayerChoiceContext context, Creature owner, int decay, CardModel source)
    {
        if (decay <= 0) throw new ArgumentOutOfRangeException(nameof(decay));
        if (owner.GetPower<StandingPower>() is { } existing)
        {
            int delta = Math.Min(existing.Amount, decay) - existing.Amount;
            if (delta != 0) await PowerCmd.ModifyAmount(context, existing, delta, owner, source);
        }
        else await PowerCmd.Apply<StandingPower>(context, owner, decay, owner, source);
    }
    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        Data.DeployedTurn = Owner.Player!.PlayerCombatState!.TurnNumber;
        PersistentBlockHooks.Install();
        return Task.CompletedTask;
    }
    private bool RetainsThisTurn => Live && Owner.Player is { PlayerCombatState: { } pcs } &&
        pcs.TurnNumber > Data.DeployedTurn;

    /// <summary>
    /// 留甲 is the character's own retention rule, so it prevents the native block clear itself instead
    /// of post-processing a clear that another preventer may have capped. Powers iterate before relics,
    /// so a cap-style relic (e.g. native SturdyClamp keeping at most 10) never overwrites the retained block.
    /// Native full-retention effects stay stronger and keep their own preventer.
    /// </summary>
    public override bool ShouldClearBlock(Creature creature)
    {
        if (!ReferenceEquals(creature, Owner) || !RetainsThisTurn) return true;
        return Owner.HasPower<BarricadePower>() || Owner.HasPower<BlurPower>();
    }

    public override Task AfterPreventingBlockClear(AbstractModel preventer, Creature creature)
    {
        if (ReferenceEquals(preventer, this) && ReferenceEquals(creature, Owner) && RetainsThisTurn)
            PersistentBlockHooks.SetRetained(Owner, Math.Max(0, Owner.Block - Amount));
        return Task.CompletedTask;
    }

    internal int RetainedAfterNativeClear(int nativeValue) => RetainsThisTurn
        ? Math.Max(0, Owner.Block - Amount) : nativeValue;
}

[BaseLib.Utils.Attributes.CustomID("VOLIBEAR_BATTLE_SCARS")]
public sealed class BattleScarsPower : InstancedPersistentPower, IEngageResponder
{
    public override string CustomPackedIconPath => Presentation.VolibearIcons.BattleScars;
    public override string CustomBigIconPath => Presentation.VolibearIcons.BattleScarsBig;

    public async Task AfterEngageCompleted(EngageCmd.Completion completion)
    {
        if (!ReferenceEquals(completion.Receiver, Owner) || !TryFirstThisTurn()) return;
        await PowerCmd.Apply<StrengthPower>(completion.Choices, Owner, Amount, Owner, null);
        await StormChargePower.Gain(completion.Choices, Owner, 1);
    }
}

[BaseLib.Utils.Attributes.CustomID("VOLIBEAR_LINGERING_STORM")]
public sealed class LingeringStormPower : InstancedPersistentPower, IEngageResponder
{
    public override string CustomPackedIconPath => "res://VolibearArt/vfx/icons/64/replay.png";
    public override string CustomBigIconPath => "res://VolibearArt/vfx/icons/256/replay.png";

    public async Task AfterEngageCompleted(EngageCmd.Completion completion)
    {
        if (!Live || !ReferenceEquals(completion.Receiver, Owner)) return;
        await CardPileCmd.Draw(completion.Choices, 1m, Owner.Player!);
        await DomainPower.Open(completion.Choices, Owner, 1);
    }
}

[BaseLib.Utils.Attributes.CustomID("VOLIBEAR_THUNDER_AFTERSHOCK")]
public sealed class ThunderAftershockPower : InstancedPersistentPower
{
    private const int BatchesPerEnergy = 4;

    public override string CustomPackedIconPath => "res://VolibearArt/vfx/icons/64/energy.png";
    public override string CustomBigIconPath => "res://VolibearArt/vfx/icons/256/energy.png";
    public override async Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        Data.Subscription = LightningBatches.Subscribe(Owner, AfterBatch);
        if (LightningBatches.GetTurnCount(Owner) >= BatchesPerEnergy && Live)
            await PlayerCmd.GainEnergy(1m, Owner.Player!);
    }
    private Task AfterBatch(PlayerChoiceContext context, LightningBatch receipt) =>
        Live && ReferenceEquals(receipt.Owner, Owner) && receipt.CountThisTurn > 0 && receipt.CountThisTurn % BatchesPerEnergy == 0
            ? PlayerCmd.GainEnergy(1m, Owner.Player!) : Task.CompletedTask;
}

[BaseLib.Utils.Attributes.CustomID("VOLIBEAR_PREY_STILL_STANDS")]
public sealed class PreyStillStandsPower : InstancedPersistentPower
{
    public override string CustomPackedIconPath => "res://VolibearArt/vfx/icons/64/bite_mark.png";
    public override string CustomBigIconPath => "res://VolibearArt/vfx/icons/256/bite_mark.png";

    public override async Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (!Live || !Own(play.Card) || !play.IsLastInSeries) return;
        var snapshot = AttackHistory.Snapshot(play);
        // s2.ts queries the LIVE count at finished, not the count captured at play start:
        // a nested actual play may advance this target beyond two before the outer finishes.
        if (!snapshot.IsSingleTargetAttack || play.Target is null ||
            AttackHistory.TargetAttackCount(play.Card.Owner, play.Target) != 2 || !TryFirstThisTurn()) return;
        await CardResolutionHooks.DrawObserved(context, Amount, Owner.Player!, card =>
        {
            if (card.Type == CardType.Attack) NextPlayDiscount.Grant(card);
            return Task.CompletedTask;
        });
    }
}

[BaseLib.Utils.Attributes.CustomID("VOLIBEAR_GROWING_FURY")]
public sealed class GrowingFuryPower : InstancedPersistentPower
{
    public override string CustomPackedIconPath => "res://VolibearArt/vfx/icons/64/enhance.png";
    public override string CustomBigIconPath => "res://VolibearArt/vfx/icons/256/enhance.png";

    public override async Task BeforeCardPlayed(CardPlay play)
    {
        if (!Live || !Own(play.Card) || !play.IsFirstInSeries ||
            AttackHistory.Snapshot(play).CardType != CardType.Attack ||
            AttackHistory.CurrentAttackOrdinal(play) != 2 || !TryFirstThisTurn()) return;
        var context = CardResolutionHooks.CurrentChoices(play.Card);
        await PowerCmd.Apply<StrengthPower>(context, Owner, Amount, Owner, null);
        await StormChargePower.Gain(context, Owner, Amount);
    }
}

[BaseLib.Utils.Attributes.CustomID("VOLIBEAR_WELCOME_THUNDER")]
public sealed class WelcomeThunderPower : InstancedPersistentPower, IEngageResponder
{
    public override string CustomPackedIconPath => "res://VolibearArt/vfx/icons/64/cost_reduce.png";
    public override string CustomBigIconPath => "res://VolibearArt/vfx/icons/256/cost_reduce.png";

    public static Task Prepare(PlayerChoiceContext context, Creature owner, int amount, CardModel? source) =>
        NextAttackDiscount.Grant(context, owner, amount);
    public Task AfterEngageCompleted(EngageCmd.Completion completion) =>
        ReferenceEquals(completion.Receiver, Owner) && TryFirstThisTurn()
            ? Prepare(completion.Choices, Owner, Amount, null) : Task.CompletedTask;
}

[BaseLib.Utils.Attributes.CustomID("VOLIBEAR_THUNDER_ARMOR")]
public sealed class ThunderArmorPower : InstancedPersistentPower
{
    public override string CustomPackedIconPath => "res://VolibearArt/vfx/icons/64/thunder_armor.png";
    public override string CustomBigIconPath => "res://VolibearArt/vfx/icons/256/thunder_armor.png";
    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        Data.Subscription = LightningBatches.Subscribe(Owner, AfterBatch);
        return Task.CompletedTask;
    }
    private async Task AfterBatch(PlayerChoiceContext context, LightningBatch receipt)
    {
        if (!Live || !ReferenceEquals(receipt.Owner, Owner)) return;
        var before = Owner.Block;
        var granted = await CreatureCmd.GainBlock(Owner, Amount, ValueProp.Move, null);
        var added = Math.Min(granted, Owner.Block - before);
        if (added > 0)
            GameplayPresentationReceipts.Publish("thunder_armor_block_committed", Owner, this, amount: added);
    }
}

[BaseLib.Utils.Attributes.CustomID("VOLIBEAR_IMMOVABLE_BODY")]
public sealed class ImmovableBodyPower : PersistentPower
{
    public override string CustomPackedIconPath => "res://VolibearArt/vfx/icons/64/iron_armor.png";
    public override string CustomBigIconPath => "res://VolibearArt/vfx/icons/256/iron_armor.png";
    public static async Task Deploy(PlayerChoiceContext context, Creature owner, CardModel source)
    {
        // Frozen flag policy reapplication remains level one, not an accumulating counter.
        if (owner.GetPower<ImmovableBodyPower>() is { } existing)
            await PowerCmd.ModifyAmount(context, existing, 1 - existing.Amount, owner, source);
        else await PowerCmd.Apply<ImmovableBodyPower>(context, owner, 1, owner, source);
    }
    public override PowerStackType StackType => PowerStackType.Single;
    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        PersistentBlockHooks.Install();
        return Task.CompletedTask;
    }
}

[BaseLib.Utils.Attributes.CustomID("VOLIBEAR_BATTLE_BODY")]
public sealed class BattleBodyPower : PersistentPower
{
    public override string CustomPackedIconPath => Presentation.VolibearIcons.BattleBody;
    public override string CustomBigIconPath => Presentation.VolibearIcons.BattleBodyBig;

    public override Task AfterBlockGained(Creature creature, decimal amount, ValueProp props, CardModel? cardSource)
    {
        if (Live && ReferenceEquals(creature, Owner) && amount > 0 && cardSource is not null &&
            Own(cardSource) && cardSource.Type == CardType.Skill)
            Data.BlockPlays.Add(cardSource);
        return Task.CompletedTask;
    }
    public override async Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (!Live || !Own(play.Card) || !play.IsLastInSeries) return;
        bool blocked = Data.BlockPlays.Remove(play.Card);
        if (play.Card.Type == CardType.Attack)
            await PowerCmd.Apply<StrengthPower>(context, Owner, Amount, Owner, null);
        else if (play.Card.Type == CardType.Skill && blocked)
            await PowerCmd.Apply<DexterityPower>(context, Owner, Amount, Owner, null);
    }
}

[BaseLib.Utils.Attributes.CustomID("VOLIBEAR_THUNDER_POOL")]
public sealed class ThunderPoolPower : InstancedPersistentPower, IEngageResponder
{
    public override string CustomPackedIconPath => Presentation.VolibearIcons.ThunderPool;
    public override string CustomBigIconPath => Presentation.VolibearIcons.ThunderPoolBig;

    public Task AfterEngageCompleted(EngageCmd.Completion completion) =>
        ReferenceEquals(completion.Receiver, Owner) && TryFirstThisTurn()
            ? LightningCmd.DealAllEnemiesWithVisual(completion.Choices, Owner, Amount, null,
                LightningVisualOrigin.Pool) : Task.CompletedTask;
    public override Task BeforeSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants) =>
        Live && side == CombatSide.Player && participants.Contains(Owner)
            ? LightningCmd.DealAllEnemiesWithVisual(context, Owner, Amount, null,
                LightningVisualOrigin.Pool) : Task.CompletedTask;
}

/// <summary>Only changes the two native block assignments. Native absorption,
/// damage/death hooks, ShouldClearBlock and other sources' retention remain intact.</summary>
internal static class PersistentBlockHooks
{
    private static bool _installed;
    private static readonly MethodInfo Setter = AccessTools.PropertySetter(typeof(Creature), nameof(Creature.Block))
        ?? throw new MissingMethodException("Creature.Block setter");
    private static readonly Action<Creature, int> SetBlock =
        (Action<Creature, int>)Setter.CreateDelegate(typeof(Action<Creature, int>));

    internal static void SetRetained(Creature creature, int value) => SetBlock(creature, value);

    internal static void Install()
    {
        if (_installed) return;
        var harmony = new Harmony("Volibear.PersistentBlock");
        try
        {
            var clear = AccessTools.Method(typeof(Creature), "ClearBlock", Type.EmptyTypes)
                ?? throw new MissingMethodException("Creature.ClearBlock()");
            var machine = clear.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType
                ?? throw new MissingMemberException("ClearBlock async state machine");
            var moveNext = AccessTools.Method(machine, "MoveNext")
                ?? throw new MissingMethodException("ClearBlock.MoveNext");
            NativeTranspiler.Patch(harmony, moveNext, transpiler: new HarmonyMethod(typeof(PersistentBlockHooks), nameof(ClearAssignment)));
            // 0.114 added an optional dryRun to the block write primitive; the setter this
            // adapter replaces stays inside the native !dryRun branch, so trial damage is
            // never observed as a real block change.
            var damage = AccessTools.Method(typeof(Creature), nameof(Creature.DamageBlockInternal),
                    [typeof(decimal), typeof(ValueProp), typeof(bool)])
                ?? AccessTools.Method(typeof(Creature), nameof(Creature.DamageBlockInternal), [typeof(decimal), typeof(ValueProp)])
                ?? throw new MissingMethodException("Creature.DamageBlockInternal(decimal,ValueProp[,bool])");
            NativeTranspiler.Patch(harmony, damage, transpiler: new HarmonyMethod(typeof(PersistentBlockHooks), nameof(DamageAssignment)));
            _installed = true;
        }
        catch
        {
            harmony.UnpatchAll(harmony.Id);
            throw;
        }
    }

    private static IEnumerable<CodeInstruction> ClearAssignment(IEnumerable<CodeInstruction> instructions)
    {
        int matched = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(Setter))
            {
                matched++;
                var replacement = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PersistentBlockHooks), nameof(SetClearedBlock)));
                replacement.labels.AddRange(instruction.labels);
                replacement.blocks.AddRange(instruction.blocks);
                yield return replacement;
            }
            else yield return instruction;
        }
        if (matched != 1) throw new InvalidOperationException($"Expected one native ClearBlock setter; found {matched}");
    }

    private static IEnumerable<CodeInstruction> DamageAssignment(IEnumerable<CodeInstruction> instructions)
    {
        int matched = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(Setter))
            {
                matched++;
                var load = new CodeInstruction(OpCodes.Ldarg_2);
                load.labels.AddRange(instruction.labels);
                load.blocks.AddRange(instruction.blocks);
                yield return load;
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PersistentBlockHooks), nameof(SetDamagedBlock)));
            }
            else yield return instruction;
        }
        if (matched != 1) throw new InvalidOperationException($"Expected one native DamageBlockInternal setter; found {matched}");
    }

    private static void SetClearedBlock(Creature creature, int nativeValue) =>
        SetBlock(creature, creature.GetPower<StandingPower>()?.RetainedAfterNativeClear(nativeValue) ?? nativeValue);

    private static void SetDamagedBlock(Creature creature, int nativeValue, ValueProp props)
    {
        // Preserve the native calculated/returned absorption; suppress only consumption
        // for attacks, not arbitrary unpowered damage or explicit LoseBlock commands.
        if (props.HasFlag(ValueProp.Move) && creature.HasPower<ImmovableBodyPower>()) return;
        SetBlock(creature, nativeValue);
    }
}
