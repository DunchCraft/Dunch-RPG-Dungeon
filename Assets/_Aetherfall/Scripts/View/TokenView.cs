// One creature on the board: its animated model, a flat faction ring with a facing notch, and a rim light for when it is
// about to be hit, helped or talked to. It moves only when the board tells it to.
using System;
using System.Collections.Generic;
using Aetherfall.Engine;
using UnityEngine;
using UnityEngine.Rendering;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.View
{
    public sealed class TokenView
    {
        public const float WalkSpeed = 3.4f, RunSpeed = 5.2f, SneakSpeed = 2.2f;

        public readonly string Id;
        public readonly Transform Root;
        public Glow Glow { get; private set; }
        public string Faction { get; private set; }
        public bool Hidden { get; private set; }
        public bool Dead { get; private set; }
        public bool Down { get; private set; }
        public bool Shade { get; private set; }
        public bool Disguised { get; private set; }
        public LightSpec Light;
        public bool LightOff;
        public bool Selected, Active;
        /// <summary>The engine position this token was last told to be at or walk to.</summary>
        public Tile Home { get; private set; }

        readonly PrefabCatalog catalog;
        readonly TabletopMaterials materials;
        readonly string kind, asset, archetype;
        Gear gear;
        GameObject body;
        Animator animator;
        readonly HashSet<string> parameters = new HashSet<string>();
        readonly Shapes ring = new Shapes(), select = new Shapes();
        readonly GameObject ringObject, selectObject;

        readonly Queue<Vector3> path = new Queue<Vector3>();
        float speed, gait, linger;
        Action arrive;
        bool visible = true;

        public bool Moving => path.Count > 0;
        public Vector3 Position => Root.position;
        public float Yaw => Root.eulerAngles.y;
        public Tile LivePosition => Coords.Position(Root.position);
        public double LiveHeading => Coords.Heading(Root.eulerAngles.y);
        public bool Visible => visible;
        public string ModelId { get; private set; }

        public TokenView(Transform parent, PrefabCatalog catalog, TabletopMaterials materials, Entity e)
        {
            this.catalog = catalog; this.materials = materials;
            Id = e.id; kind = e.kind; asset = e.asset; archetype = e.archetype;
            gear = e.gear?.Copy();
            Faction = e.faction; Hidden = e.hidden; Disguised = e.disguised; Light = e.light; LightOff = e.lightOff;
            Home = e.pos;
            Root = new GameObject("Token " + e.id).transform;
            Root.SetParent(parent, false);
            Root.SetPositionAndRotation(Coords.World(e.pos), Quaternion.Euler(0, Coords.Yaw(Entities.Heading(e)), 0));
            if (e.scale != null) Root.localScale = Vector3.one * (float)e.scale.Value;
            ringObject = ring.Show("Ring", Root, materials.Overlay);
            selectObject = select.Show("Selection", Root, materials.Overlay, 1);
            select.Ring(new Vector3(0, 0.04f, 0), 0.84f, 0.92f, Coords.Hex(0xf5d284, 0.95f));
            select.Apply();
            selectObject.SetActive(false);
            BuildBody();
            PaintRing();
            if (e.dead) Die(true);
            else if (e.conditions != null && e.conditions.Exists(c => c.id == "shade")) BecomeShade();
            else if (e.conditions != null && e.conditions.Exists(c => c.id == "downed")) SetDown(true);
        }

        /// <summary>The prefab for a creature: its archetype's own model when one was built, else the miniature its sprite names.</summary>
        public static string ModelFor(PrefabCatalog catalog, string kind, string asset, string archetype, bool disguised)
        {
            if (disguised) return "chest_wood";
            if (kind == "summon" && catalog.TryGet("spiritual_weapon", out _)) return "spiritual_weapon";
            if (archetype != null && catalog.TryGet(archetype, out _)) return archetype;
            if (asset == null) return null;
            if (asset.StartsWith("pc_") || asset.StartsWith("en_") || asset.StartsWith("npc_")) return "chr_" + asset;
            if (asset == "ooze") return "cistern_ooze";
            if (asset == "blade_swarm") return "poltergeist_blade_swarm";
            if (asset == "wisp_lantern") return "gloom_wisp_lantern";
            return asset;
        }

        void BuildBody()
        {
            if (body != null) Kill.Object(body);
            animator = null; parameters.Clear();
            ModelId = ModelFor(catalog, kind, asset, archetype, Disguised);
            if (ModelId == null || !catalog.TryGet(ModelId, out var entry))
            {
                Debug.LogWarning($"Token {Id}: no prefab for '{ModelId ?? asset}'");
                body = new GameObject("missing");
                body.transform.SetParent(Root, false);
            }
            else
            {
                body = UnityEngine.Object.Instantiate(entry.prefab, Root);
                body.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                animator = body.GetComponentInChildren<Animator>();
                if (animator != null)
                {
                    animator.applyRootMotion = false;
                    if (animator.runtimeAnimatorController != null) foreach (var p in animator.parameters) parameters.Add(p.name);
                }
            }
            Arm();
            Glow = new Glow(body, materials.Rim);
        }

        void Arm()
        {
            var rig = body.GetComponentInChildren<SocketRig>();
            if (rig == null || gear == null) return;
            Hang(rig, SocketRig.Right, Hand.Right, gear.right);
            Hang(rig, SocketRig.Left, Hand.Left, gear.left);
        }

        void Hang(SocketRig rig, string socket, Hand hand, string item)
        {
            if (rig.Find(socket) == null) return;
            if (item == null || !catalog.TryGet(item, out var entry)) { rig.Attach(socket, null, Quaternion.identity); return; }
            var go = UnityEngine.Object.Instantiate(entry.prefab);
            go.name = item;
            rig.Attach(socket, go, catalog.Grip(hand, entry.grip));
        }

        public void SetGear(Gear value)
        {
            gear = value?.Copy() ?? new Gear();
            Arm();
            Glow.Reset();
        }

        int RingColour()
        {
            if (Shade) return 0x6fe8ff;
            if (Hidden) return 0x7a5cc8;
            if (kind == "summon") return 0xffd46a;
            if (Disguised) return 0xd8c27a;
            if (kind == "npc" && Faction == "neutral") return 0x52cf8c;
            return Faction == "party" ? 0x4f95ff : Faction == "hostile" ? 0xe0452c : 0xd8c27a;
        }

        void PaintRing()
        {
            ring.Clear();
            var c = Coords.Hex(RingColour(), 0.85f);
            var y = new Vector3(0, 0.035f, 0);
            ring.Ring(y, 0.66f, 0.8f, c);
            ring.Triangle(y + new Vector3(0, 0, 1.07f), y + new Vector3(0.12f, 0, 0.86f), y + new Vector3(-0.12f, 0, 0.86f), c);
            ring.Apply();
            ringObject.SetActive(!Dead && !Disguised);
        }

        void Flag(int id, string name, bool on) { if (parameters.Contains(name)) animator.SetBool(id, on); }
        void Fire(string trigger) { if (parameters.Contains(trigger)) animator.SetTrigger(trigger); }

        public void SetCombat(bool on) => Flag(AnimParams.CombatId, AnimParams.Combat, on && (asset != "pc_wizard" && asset != "pc_cleric"));

        public void SetHidden(bool hidden)
        {
            Hidden = hidden;
            Flag(AnimParams.SneakId, AnimParams.Sneak, hidden);
            PaintRing();
        }

        public void SetFaction(string faction) { Faction = faction; PaintRing(); }

        public void Reveal()
        {
            if (!Disguised) return;
            Disguised = false;
            BuildBody();
            PaintRing();
        }

        /// <summary>Walk a list of engine positions.</summary>
        public void Walk(IReadOnlyList<Tile> tiles, double facing, bool run, float speedScale = 1, float seconds = 0, Action onArrive = null)
        {
            path.Clear();
            var length = 0f;
            var at = Root.position;
            foreach (var t in tiles)
            {
                var p = Coords.World(t);
                length += Vector3.Distance(at, p);
                at = p;
                path.Enqueue(p);
            }
            if (tiles.Count > 0) Home = tiles[tiles.Count - 1];
            speed = seconds > 0 ? Mathf.Max(0.5f, length / seconds) : (Hidden ? SneakSpeed : run ? RunSpeed : WalkSpeed) * speedScale;
            gait = run && !Hidden ? 2 : 1;
            linger = 0;
            var finalYaw = Coords.Yaw(facing);
            arrive = () => { Root.rotation = Quaternion.Euler(0, finalYaw, 0); onArrive?.Invoke(); };
            if (path.Count == 0) Finish();
        }

        void Finish()
        {
            var a = arrive;
            arrive = null;
            a?.Invoke();
        }

        /// <summary>Stand somewhere at once: a fresh board, or a replay.</summary>
        public void Place(Tile pos, double facing)
        {
            path.Clear(); arrive = null; linger = 0;
            Home = pos;
            Root.SetPositionAndRotation(Coords.World(pos), Quaternion.Euler(0, Coords.Yaw(facing), 0));
            if (animator != null && parameters.Contains(AnimParams.Speed)) animator.SetFloat(AnimParams.SpeedId, 0);
        }

        public void Face(double facing) { if (!Moving) Root.rotation = Quaternion.Euler(0, Coords.Yaw(facing), 0); }

        public void Look(Vector3 target)
        {
            var d = target - Root.position; d.y = 0;
            if (d.sqrMagnitude > 0.01f) Root.rotation = Quaternion.LookRotation(d);
        }

        /// <summary>trigger: one of the animator triggers; heroes swing, shoot or cast, creatures have one attack.</summary>
        public void Attack(Vector3 target, string trigger)
        {
            Look(target);
            Fire(parameters.Contains(trigger) ? trigger : AnimParams.Attack);
        }

        public void Hit() => Fire(AnimParams.Hit);

        public void SetDown(bool down)
        {
            Down = down;
            Flag(AnimParams.DownedId, AnimParams.Downed, down);
        }

        public void Die(bool instant = false)
        {
            Dead = true;
            Flag(AnimParams.DeadId, AnimParams.Dead, true);
            ringObject.SetActive(false);
            if (instant && animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null) { animator.Play("Death", 0, 1); animator.Update(0); }
        }

        /// <summary>A Shade: a spectral rim, no shadow, a cyan ring.</summary>
        public void BecomeShade()
        {
            Shade = true;
            SetDown(false);
            foreach (var r in body.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off;
            Glow.Rest(Tone.Ally, 0.9f);
            PaintRing();
        }

        public void SetVisible(bool value)
        {
            if (visible == value) return;
            visible = value;
            // renderers only: a hidden guard keeps walking his rounds and keeps his animation state
            foreach (var r in Root.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = !value;
        }

        public void Tick(float dt, float time)
        {
            Glow.Tick(time);
            selectObject.SetActive(Selected && !Dead);
            var pulse = Active ? 1 + 0.07f * Mathf.Sin(time * 6) : 1;
            ringObject.transform.localScale = new Vector3(pulse, 1, pulse);

            var moving = path.Count > 0;
            var travel = speed * dt;
            while (path.Count > 0 && travel > 0)
            {
                var next = path.Peek();
                var to = next - Root.position;
                var dist = to.magnitude;
                if (dist > 1e-4f) Root.rotation = Quaternion.LookRotation(new Vector3(to.x, 0, to.z));
                if (dist <= travel)
                {
                    Root.position = next;
                    travel -= dist;
                    path.Dequeue();
                    // the legs keep going for a moment, so a next stride follows without a stop
                    if (path.Count == 0) { linger = 0.12f; Finish(); }
                }
                else { Root.position += to / dist * travel; travel = 0; }
            }
            if (!moving && linger > 0) linger -= dt;
            if (animator != null && parameters.Contains(AnimParams.Speed)) animator.SetFloat(AnimParams.SpeedId, path.Count > 0 || linger > 0 ? gait : 0);
        }

        public void Dispose()
        {
            Kill.Object(Root.gameObject);
            ring.Dispose(); select.Dispose();
        }
    }
}
