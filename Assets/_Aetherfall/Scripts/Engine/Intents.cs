// Requests from a player or the host. The store turns each into events; nothing else changes state.
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public abstract class Intent
    {
        public abstract string type { get; }

        public static string EntityIdOf(Intent intent)
        {
            switch (intent)
            {
                case In.SpendTalent x: return x.entity;
                case In.ResetTalents x: return x.entity;
                case In.EquipItem x: return x.entity;
                case In.UnequipItem x: return x.entity;
                case In.UseItem x: return x.entity;
                case In.LootContainer x: return x.entity;
                case In.StartParley x: return x.entity;
                case In.ParleyAction x: return x.entity;
                case In.RequestParley x: return x.entity;
                case In.RequestStunt x: return x.entity;
                case In.Move x: return x.entity;
                case In.UnlockDoor x: return x.entity;
                case In.ToggleDoor x: return x.entity;
                case In.Despawn x: return x.entity;
                case In.StartTurn x: return x.entity;
                case In.UseBasicAction x: return x.entity;
                case In.CommitPlan x: return x.entity;
                case In.Attack x: return x.entity;
                case In.StandUp x: return x.entity;
                case In.Stabilize x: return x.entity;
                case In.Heal x: return x.entity;
                case In.SpectralHelp x: return x.entity;
                case In.InteractProp x: return x.entity;
                case In.Shove x: return x.entity;
                case In.ThrowItem x: return x.entity;
                case In.UseAbility x: return x.entity;
                case In.ToggleReaction x: return x.entity;
                case In.Jump x: return x.entity;
                case In.Face x: return x.entity;
                default: return null;
            }
        }
    }

    public static class In
    {
        public sealed class SpendTalent : Intent { public override string type => "SPEND_TALENT"; public string entity, talent; }
        public sealed class ResetTalents : Intent { public override string type => "RESET_TALENTS"; public string entity; }
        public sealed class EquipItem : Intent { public override string type => "EQUIP_ITEM"; public string entity, item; }
        public sealed class UnequipItem : Intent { public override string type => "UNEQUIP_ITEM"; public string entity, slot; }
        public sealed class UseItem : Intent { public override string type => "USE_ITEM"; public string entity, item, target; }
        public sealed class LootContainer : Intent { public override string type => "LOOT_CONTAINER"; public string entity, prop; }
        public sealed class LevelUpParty : Intent { public override string type => "LEVEL_UP_PARTY"; }
        public sealed class GrantSampleLoot : Intent { public override string type => "GRANT_SAMPLE_LOOT"; }
        public sealed class StartParley : Intent { public override string type => "START_PARLEY"; public string entity, target; }
        public sealed class ParleyAction : Intent { public override string type => "PARLEY_ACTION"; public string entity, approach, item, prompt; }
        public sealed class RequestParley : Intent { public override string type => "REQUEST_PARLEY"; public string entity, prompt; }
        public sealed class RequestStunt : Intent { public override string type => "REQUEST_STUNT"; public string entity, prompt; }
        public sealed class ResolveStunt : Intent
        {
            public override string type => "RESOLVE_STUNT";
            public string focus, refuse, actor, prompt, stuntKey, target, allyId;
            public Tile? destTile;
            public string consumesPropId;
        }
        /// <summary>stride: one short piece of a longer walk (0 = its first); guards then remember their glimpses between pieces.</summary>
        public sealed class Move : Intent { public override string type => "MOVE"; public string entity; public Tile to; public int? stride; }
        /// <summary>via: how it is worked. By hand (default) the hero must stand in the doorway; 'magic' and 'ranged' reach further.</summary>
        public sealed class UnlockDoor : Intent { public override string type => "UNLOCK_DOOR"; public string entity; public int x, y; public string dir, method, via; }
        public sealed class ToggleDoor : Intent { public override string type => "TOGGLE_DOOR"; public string entity; public int x, y; public string dir, via; }
        public sealed class SetDoor : Intent { public override string type => "SET_DOOR"; public int x, y; public string dir, state; }
        public sealed class Roll : Intent { public override string type => "ROLL"; public int sides; public string tag; }
        public sealed class Spawn : Intent { public override string type => "SPAWN"; public Entity entity; }
        public sealed class Despawn : Intent { public override string type => "DESPAWN"; public string entity; }
        public sealed class StartTurn : Intent { public override string type => "START_TURN"; public string entity; }
        public sealed class EndTurn : Intent { public override string type => "END_TURN"; }
        public sealed class DamageEdge : Intent { public override string type => "DAMAGE_EDGE"; public int x, y; public string dir; public int amount; }
        public sealed class RevealEdge : Intent { public override string type => "REVEAL_EDGE"; public int x, y; public string dir; }
        public sealed class EnterTactical : Intent { public override string type => "ENTER_TACTICAL"; public List<string> surprisedIds; }
        public sealed class EndCombat : Intent { public override string type => "END_COMBAT"; public bool force; }
        public sealed class DelayTurn : Intent { public override string type => "DELAY_TURN"; }
        public sealed class UseBasicAction : Intent { public override string type => "USE_BASIC_ACTION"; public string entity, action; }
        /// <summary>mode: strict, auto_trim or commit_partial</summary>
        public sealed class CommitPlan : Intent { public override string type => "COMMIT_PLAN"; public string entity; public List<Tile> waypoints; public string mode; }
        public sealed class AdvanceWorldBeat : Intent { public override string type => "ADVANCE_WORLD_BEAT"; }
        public sealed class MakeNoise : Intent { public override string type => "MAKE_NOISE"; public Tile at; public int level; public string label; }
        public sealed class Attack : Intent { public override string type => "ATTACK"; public string entity, target; }
        public sealed class StandUp : Intent { public override string type => "STAND_UP"; public string entity; }
        public sealed class Stabilize : Intent { public override string type => "STABILIZE"; public string entity, target; }
        public sealed class Heal : Intent { public override string type => "HEAL"; public string entity, target; }
        public sealed class SpectralHelp : Intent { public override string type => "SPECTRAL_HELP"; public string entity, target; }
        /// <summary>action: flip, toggle_lever or push_prop</summary>
        public sealed class InteractProp : Intent { public override string type => "INTERACT_PROP"; public string entity, prop, action; }
        public sealed class Shove : Intent { public override string type => "SHOVE"; public string entity, target, mode; }
        public sealed class ThrowItem : Intent { public override string type => "THROW_ITEM"; public string entity, item; public Tile at; }
        public sealed class UseAbility : Intent { public override string type => "USE_ABILITY"; public string entity, ability, target; public Tile? tile; public List<string> targets; }
        public sealed class ToggleReaction : Intent { public override string type => "TOGGLE_REACTION"; public string entity, reaction; public bool armed; }
        public sealed class ShortRest : Intent { public override string type => "SHORT_REST"; }
        /// <summary>A Strength-scaled leap to a spot: see Jump.</summary>
        public sealed class Jump : Intent { public override string type => "JUMP"; public string entity; public Tile to; }
        public sealed class Face : Intent { public override string type => "FACE"; public string entity; public int facing; }
    }
}
