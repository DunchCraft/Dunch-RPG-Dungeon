// What actually happened. Events are the only thing clients apply. `rng` carries the PRNG state after the event
// when the host consumed randomness, so replays reproduce it exactly.
using System.Collections.Generic;

namespace Aetherfall.Engine
{
    public abstract class EngineEvent
    {
        public int seq;
        public RngState rng;
        public abstract string type { get; }
        /// <summary>A shallow copy, so sealing an event with its sequence number never touches the original.</summary>
        public EngineEvent Sealed(int sequence)
        {
            var e = (EngineEvent)MemberwiseClone();
            e.seq = sequence;
            return e;
        }
    }

    public sealed class SurfaceChange { public string key; public Surface surface; }
    public sealed class CloudChange { public string key; public int turns; }

    public static class Ev
    {
        public sealed class NpcChallenged : EngineEvent { public override string type => "NPC_CHALLENGED"; public string entity, hero; }
        public sealed class ParleyStarted : EngineEvent { public override string type => "PARLEY_STARTED"; public ParleyState parley; }
        public sealed class ParleyUpdated : EngineEvent { public override string type => "PARLEY_UPDATED"; public ParleyState parley; public string actor, approach, prompt; }
        public sealed class ParleyEnded : EngineEvent { public override string type => "PARLEY_ENDED"; public string npcId, outcome, actor, secret; }
        public sealed class FactionChanged : EngineEvent { public override string type => "FACTION_CHANGED"; public string entity, faction, calmedBy; }
        public sealed class InventoryChanged : EngineEvent { public override string type => "INVENTORY_CHANGED"; public string item; public int count; }
        public sealed class StuntResolved : EngineEvent
        {
            public override string type => "STUNT_RESOLVED";
            public bool success;
            public string searched, reason, tier, cost, resolution;
            public string focus, refuse, actor, prompt, stuntKey, target, allyId;
            public Tile? destTile;
            public string consumesPropId;
        }
        public sealed class TalentsChanged : EngineEvent { public override string type => "TALENTS_CHANGED"; public string entity; public List<string> talents; }
        public sealed class EquipmentChanged : EngineEvent { public override string type => "EQUIPMENT_CHANGED"; public string entity; public SMap<string> equipped; public SMap<int> stash; public Gear gear; public int maxHpDelta; }
        public sealed class PartyLeveled : EngineEvent { public override string type => "PARTY_LEVELED"; public int level; }
        public sealed class StashChanged : EngineEvent { public override string type => "STASH_CHANGED"; public SMap<int> stash; public string note, lootedProp; }
        public sealed class Moved : EngineEvent { public override string type => "MOVED"; public string entity; public List<Tile> path; public double cost; public string stoppedEarly; }
        public sealed class MoveRejected : EngineEvent { public override string type => "MOVE_REJECTED"; public string entity, reason; }
        public sealed class Door : EngineEvent { public override string type => "DOOR"; public bool picked; public int x, y; public string dir, state; }
        public sealed class EdgeBroken : EngineEvent { public override string type => "EDGE_BROKEN"; public int x, y; public string dir; }
        public sealed class EdgeRevealed : EngineEvent { public override string type => "EDGE_REVEALED"; public int x, y; public string dir; }
        public sealed class Rolled : EngineEvent { public override string type => "ROLLED"; public int sides, value; public string tag; }
        public sealed class Spawned : EngineEvent { public override string type => "SPAWNED"; public Entity entity; }
        public sealed class Despawned : EngineEvent { public override string type => "DESPAWNED"; public string entity; }
        public sealed class TurnStarted : EngineEvent { public override string type => "TURN_STARTED"; public string entity; public double move; public bool skipped; }
        public sealed class TurnEnded : EngineEvent { public override string type => "TURN_ENDED"; public string entity; }
        public sealed class Rejected : EngineEvent { public override string type => "REJECTED"; public string intent, reason; }
        public sealed class CheckRolled : EngineEvent { public override string type => "CHECK_ROLLED"; public CheckResult check; }
        public sealed class ModeChanged : EngineEvent { public override string type => "MODE_CHANGED"; public string mode; }
        public sealed class InitiativeRolled : EngineEvent { public override string type => "INITIATIVE_ROLLED"; public List<InitEntry> order; public List<string> surprised; }
        public sealed class RoundStarted : EngineEvent { public override string type => "ROUND_STARTED"; public int round; }
        public sealed class InitiativeDelayed : EngineEvent { public override string type => "INITIATIVE_DELAYED"; public string entity; public List<InitEntry> order; }
        public sealed class BasicAction : EngineEvent { public override string type => "BASIC_ACTION"; public string entity, action; public double extraMove; public bool viaBonus; }
        public sealed class HiddenChanged : EngineEvent { public override string type => "HIDDEN_CHANGED"; public string entity; public bool hidden; public int? stealth; }
        public sealed class AwarenessChanged : EngineEvent { public override string type => "AWARENESS_CHANGED"; public string entity, awareness; public Tile? investigateTile; public string cause; }
        public sealed class Noise : EngineEvent { public override string type => "NOISE"; public Tile at; public int level; public string label; public List<string> heardBy; }
        public sealed class SearchRolled : EngineEvent { public override string type => "SEARCH_ROLLED"; public string by, trap, edge; }
        public sealed class TrapRevealed : EngineEvent { public override string type => "TRAP_REVEALED"; public string trap, by; }
        public sealed class TrapTriggered : EngineEvent { public override string type => "TRAP_TRIGGERED"; public string trap, entity; }
        public sealed class OpportunityAttack : EngineEvent { public override string type => "OPPORTUNITY_ATTACK"; public string attacker, target; public bool hit; public int damage; }
        public sealed class Damaged : EngineEvent { public override string type => "DAMAGED"; public string entity; public int amount; public string source, damageType; public int temp; public bool crit; public string note; }
        public sealed class ConditionAdded : EngineEvent { public override string type => "CONDITION_ADDED"; public string entity, condition; public int? turnsLeft; public string sourceId; }
        public sealed class PatrolAdvanced : EngineEvent { public override string type => "PATROL_ADVANCED"; public string entity; public int index; }
        public sealed class SearchTick : EngineEvent { public override string type => "SEARCH_TICK"; public string entity; public int beats; }
        public sealed class Glimpsed : EngineEvent { public override string type => "GLIMPSED"; public string entity; public SMap<double> by; }
        public sealed class LightToggled : EngineEvent { public override string type => "LIGHT_TOGGLED"; public string entity; public bool on; }
        public sealed class ResourceSpent : EngineEvent { public override string type => "RESOURCE_SPENT"; public string entity, kind; public double amount; }
        public sealed class Attacked : EngineEvent { public override string type => "ATTACKED"; public string attacker, target; public bool hit, crit, ranged; }
        public sealed class Healed : EngineEvent { public override string type => "HEALED"; public string entity; public int amount; public string source; }
        public sealed class ConditionRemoved : EngineEvent { public override string type => "CONDITION_REMOVED"; public string entity, condition; }
        public sealed class ConditionTick : EngineEvent { public override string type => "CONDITION_TICK"; public string entity; }
        public sealed class Downed : EngineEvent { public override string type => "DOWNED"; public string entity; }
        public sealed class DeathSave : EngineEvent { public override string type => "DEATH_SAVE"; public string entity; public int pass, fail; }
        public sealed class BecameShade : EngineEvent { public override string type => "BECAME_SHADE"; public string entity; }
        public sealed class Died : EngineEvent { public override string type => "DIED"; public string entity, cause; }
        public sealed class SurfaceChanged : EngineEvent { public override string type => "SURFACE_CHANGED"; public List<SurfaceChange> changes = new List<SurfaceChange>(); public List<CloudChange> clouds; public string cause; }
        public sealed class SurfacesTicked : EngineEvent { public override string type => "SURFACES_TICKED"; }
        public sealed class PropState : EngineEvent { public override string type => "PROP_STATE"; public string prop, state; public List<string> tags; public Tile? pos; public bool? blocks; public int? facing; }
        public sealed class TrapDisarmed : EngineEvent { public override string type => "TRAP_DISARMED"; public string trap, by; }
        public sealed class Shoved : EngineEvent { public override string type => "SHOVED"; public string entity, target; public Tile to; }
        public sealed class ItemUsed : EngineEvent { public override string type => "ITEM_USED"; public string entity, item; public Tile at; }
        public sealed class AbilityUsed : EngineEvent { public override string type => "ABILITY_USED"; public string entity, ability, target; public Tile? tile; public List<string> targets; }
        public sealed class PoolSet : EngineEvent { public override string type => "POOL_SET"; public string entity, pool; public int cur; }
        public sealed class ReactionArmed : EngineEvent { public override string type => "REACTION_ARMED"; public string entity, reaction; public bool armed; }
        public sealed class ReactionUsed : EngineEvent { public override string type => "REACTION_USED"; public string entity, reaction, trigger, target; }
        public sealed class Faced : EngineEvent { public override string type => "FACED"; public string entity; public double facing; }
        public sealed class Rested : EngineEvent { public override string type => "RESTED"; public string kind; public List<string> hdSpent; }
        public sealed class TurnFlag : EngineEvent { public override string type => "TURN_FLAG"; public string entity, flag; }
        public sealed class CooldownSet : EngineEvent { public override string type => "COOLDOWN_SET"; public string entity, ability; public int turns; }
        public sealed class CooldownsTicked : EngineEvent { public override string type => "COOLDOWNS_TICKED"; public string entity; }
        public sealed class TraumaSet : EngineEvent { public override string type => "TRAUMA_SET"; public string entity; public int trauma; }
        public sealed class Jumped : EngineEvent { public override string type => "JUMPED"; public string entity; public Tile to; }
        public sealed class Teleported : EngineEvent { public override string type => "TELEPORTED"; public string entity; public Tile to; public string ability; }
        public sealed class TempHp : EngineEvent { public override string type => "TEMP_HP"; public string entity; public int amount; public string source; }
        public sealed class StrikesLeft : EngineEvent { public override string type => "STRIKES_LEFT"; public string entity; public int left; }
        public sealed class Concentration : EngineEvent { public override string type => "CONCENTRATION"; public string entity, ability, cause; }
        public sealed class SpellCountered : EngineEvent { public override string type => "SPELL_COUNTERED"; public string caster, by, ability; }
        public sealed class Revealed : EngineEvent { public override string type => "REVEALED"; public string entity, by, name; }
        public sealed class SummonTick : EngineEvent { public override string type => "SUMMON_TICK"; public string entity; }
    }
}
