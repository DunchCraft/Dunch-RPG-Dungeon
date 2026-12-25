// The playable board: it owns the rules store, feeds every event through the EventDirector and plays the resulting
// commands on the room, the tokens and the effects, one after another. Nothing here changes the game except by sending
// intents, and nothing on screen changes except by a command.
using System;
using System.Collections.Generic;
using System.Linq;
using Aetherfall.Data;
using Aetherfall.Engine;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Tile = Aetherfall.Engine.Tile;

namespace Aetherfall.View
{
    [NoAutoStaticsCleanup]     // its statics are read-only tables
    public sealed partial class TabletopBoard : MonoBehaviour
    {
        public const float BeatSeconds = 1.35f, AiDelay = 0.45f;
        const int AiStepLimit = 6;

        static readonly HashSet<string> Settle = new HashSet<string> { "mode", "attack", "ability", "oa", "died", "shoved", "initiative", "interrupt" };

        public TabletopAssets Assets { get; private set; }
        public Store Store { get; private set; }
        public EventDirector Director { get; private set; }
        public EngineState State => Store.state;
        public RoomView Room { get; private set; }
        public RoomLightingController Lighting { get; private set; }
        public FogOfWarVolume Fog { get; private set; }
        public TacticalCameraRig Rig { get; private set; }
        public TabletopOverlays Overlays { get; private set; }
        public SoundscapeController Sound { get; private set; }
        public StrideController Strides { get; private set; }
        public DiceView Dice { get; private set; }
        public TabletopMaterials Materials { get; private set; }

        public string Selected { get; private set; }
        public string Title { get; private set; }
        public string Theme { get; private set; }
        /// <summary>A banner across the screen for a moment: initiative, a challenge, a hero going down.</summary>
        public string Banner { get; private set; }
        public string Flash { get; private set; }
        public bool AiEnabled = true;
        /// <summary>Guards walk their rounds on their own once the party has done something.</summary>
        public bool WorldRuns = true;
        public bool ShowCones = true;
        /// <summary>Off: nothing advances until Advance is called, so tests can step time themselves.</summary>
        public bool AutoTick = true;
        public int WorldBeats { get; private set; }
        /// <summary>Set while this board sits at a shared table.</summary>
        public ITableSeat Seat { get; set; }

        /// <summary>A new board is on the table.</summary>
        public event Action Loaded;
        /// <summary>Events that have just been decided, here or elsewhere, in order.</summary>
        public event Action<IReadOnlyList<EngineEvent>> Fed;
        /// <summary>Post-processing: bloom, grading and the rest.</summary>
        public bool Effects { get => volume != null && volume.enabled; set { if (volume != null) volume.enabled = value; if (sky != null) sky.Effects = value; } }
        OutdoorSky sky;

        readonly SortedDictionary<string, TokenView> tokens = new SortedDictionary<string, TokenView>(StringComparer.Ordinal);
        readonly Queue<BoardCmd> queue = new Queue<BoardCmd>();
        readonly HashSet<string> ambient = new HashSet<string>(StringComparer.Ordinal);
        readonly List<string> ambientDone = new List<string>();
        readonly List<RoomLightingController.Torch> torchScratch = new List<RoomLightingController.Torch>();
        readonly Dictionary<string, float> stride = new Dictionary<string, float>();
        readonly Dictionary<string, (Vector3 at, float yaw, SightFan fan)> fans = new Dictionary<string, (Vector3, float, SightFan)>();
        Transform world;
        float hold, clock, beat, aiWait, bannerLeft, flashLeft, coneWait;
        Func<bool> until;
        SightCtx sight;
        bool awake, cutDirty, conesDirty = true, lastShowCones = true;
        string lastConeHover;
        int lastConeWatchers = -1;
        Vector3 lastConeFocus;
        float cutYaw;
        int aiSteps;
        /// <summary>whose turn aiSteps is counting, as round:creature</summary>
        string aiTurn;
        Light moon;
        Volume volume;

        public bool Busy => queue.Count > 0 || hold > 0 || until != null;
        /// <summary>Nothing playing, nobody walking to a click.</summary>
        public bool Idle => !Busy && !Strides.Walking && ambient.Count == 0 && tokens.Values.All(t => !t.Moving);
        public IReadOnlyDictionary<string, TokenView> Tokens => tokens;
        public TokenView Token(string id) => id != null && tokens.TryGetValue(id, out var t) ? t : null;
        public float Clock => clock;

        public static TabletopBoard Create(TabletopAssets assets, Transform parent = null)
        {
            var go = new GameObject("Tabletop");
            if (parent != null) go.transform.SetParent(parent, false);
            var board = go.AddComponent<TabletopBoard>();
            board.Build(assets);
            return board;
        }

        void Build(TabletopAssets assets)
        {
            Assets = assets;
            Materials = new TabletopMaterials(assets);
            var camera = new GameObject("Tabletop camera") { tag = "MainCamera" };
            camera.transform.SetParent(transform, false);
            var cam = camera.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.012f, 0.012f, 0.018f);
            cam.allowHDR = true; cam.allowMSAA = true;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            camera.AddComponent<AudioListener>();
            Rig = camera.AddComponent<TacticalCameraRig>();
            Lighting = new GameObject("Room lighting").AddComponent<RoomLightingController>();
            Lighting.transform.SetParent(transform, false);
            Fog = new GameObject("Fog of war").AddComponent<FogOfWarVolume>();
            Fog.transform.SetParent(transform, false);
            Sound = new GameObject("Soundscape").AddComponent<SoundscapeController>();
            Sound.transform.SetParent(transform, false);
            Sound.Setup(assets.audio);
            Mood();
        }

        /// <summary>A dim room: cool moonlight, warm ground bounce, something for metal to reflect.</summary>
        void Mood()
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.43f, 0.45f, 0.56f);
            RenderSettings.ambientEquatorColor = new Color(0.33f, 0.31f, 0.33f);
            RenderSettings.ambientGroundColor = new Color(0.19f, 0.15f, 0.13f);
            if (Assets.reflection != null)
            {
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = Assets.reflection;
                RenderSettings.reflectionIntensity = 0.8f;
            }
            moon = new GameObject("Moonlight").AddComponent<Light>();
            moon.transform.SetParent(transform, false);
            moon.type = LightType.Directional; moon.color = Coords.Hex(0x8ea6ff); moon.intensity = 0.8f; moon.shadows = LightShadows.Soft;
            moon.transform.rotation = Quaternion.Euler(58, 38, 0);
            RenderSettings.sun = moon;
            sky = new OutdoorSky(transform);
            if (Assets.post == null) return;
            volume = new GameObject("Post FX").AddComponent<Volume>();
            volume.transform.SetParent(transform, false);
            volume.isGlobal = true; volume.sharedProfile = Assets.post;
        }

        // ---------------------------------------------------------------- loading

        public void Load(EngineState initial, RoomDressing dressing, string title, Rect? focus = null, bool keepView = false)
        {
            var view = keepView && Room != null ? (Rig.Target, Rig.Yaw, Rig.Zoom, Selected) : default;
            Unload();
            Title = title; Theme = dressing.theme ?? "dungeon";
            Store = new Store(initial);
            Director = new EventDirector(initial);
            var s = Store.state;
            world = new GameObject("Board").transform;
            world.SetParent(transform, false);
            Room = new RoomView(world, Assets.catalog, Materials, s.grid, s.entities.Values.Where(e => e.kind == "prop"), dressing);
            Fog.Setup(s.grid, Room.HasTerrain ? (Func<double, double, float>)Room.GroundBoard : null);
            sky.Set(Theme, moon);
            // past the last trees of an outdoor board is more forest shade, not the void a dungeon floats in
            Rig.Camera.backgroundColor = !dressing.Outdoors ? new Color(0.012f, 0.012f, 0.018f) : Theme == "village" ? new Color(0.22f, 0.19f, 0.09f) : new Color(0.13f, 0.23f, 0.09f);
            Lighting.Setup(s, LightsFor(s), Assets.catalog, !dressing.Outdoors ? (float?)null : Theme == "village" ? 0.95f : 1f);
            Overlays = new GameObject("Overlays").AddComponent<TabletopOverlays>();
            Overlays.transform.SetParent(world, false);
            Overlays.Setup(Materials);
            Overlays.SetGround(Room.HasTerrain ? (Func<float, float, float>)Room.GroundWorld : null);
            Rig.GroundAt = Room.HasTerrain ? (Func<float, float, float>)Room.GroundWorld : null;
            Rig.RaycastFloor = Room.HasTerrain ? (TacticalCameraRig.Raycaster)Room.RaycastGround : null;
            Dice = new DiceView(world, Assets.catalog, Assets.d20);
            foreach (var e in s.entities.Values) if (e.kind != "prop") AddToken(e);
            UpdateOpaqueCopyRequirement();
            Strides = new StrideController(() => Store.state, () => Busy, i => Send(i, false), Say)
            {
                Remote = () => Seat != null,
                MayDrive = id => Seat == null || Seat.CanDrive(id),
                // a guest's strides are longer, so the walk does not stutter on the round trip
                Length = () => Seat != null && !Seat.IsHost ? StrideController.Stride * 2 : StrideController.Stride,
            };
            Strides.Ended += OnWalkEnded;

            float w = s.grid.w, h = s.grid.h;
            var box = focus ?? new Rect(0, 0, w, h);
            Rig.Bounds = Rect.MinMaxRect(0, -h * Coords.Tile, w * Coords.Tile, 0);
            Rig.Span = focus != null ? Mathf.Max(box.width, box.height) * Coords.Tile * 1.08f : Mathf.Max(14, Mathf.Max(w, h) * Coords.Tile * 0.95f);
            Rig.Zoom = focus == null && w < 8 ? 1.08f : TacticalCameraRig.ZoomHome;
            Rig.Yaw = Mathf.PI / 4;
            Rig.Look(Coords.Corner(box.center.x, box.center.y));
            cutDirty = true;

            var party = s.entities.Values.Where(e => e.faction == "party" && e.kind == "pc").Select(e => e.id).ToList();
            Select(s.turn.active != null && party.Contains(s.turn.active) ? s.turn.active : party.FirstOrDefault());
            SetCombat(s.mode == "tactical");
            RefreshVision(true);
            if (view.Selected != null)
            {
                Rig.Yaw = view.Yaw; Rig.Zoom = view.Zoom;
                Rig.Look(view.Target);
                Select(view.Selected);
            }
            RefreshOverlays();
            Loaded?.Invoke();
        }

        Vector3 WorldAt(Tile p, float lift = 0) => Room != null ? Room.WorldAt(p, lift) : Coords.World(p, lift);

        /// <summary>The dressing's lamps, plus one for any light-giving prop the dressing left dark.</summary>
        List<RoomLight> LightsFor(EngineState s)
        {
            var lights = new List<RoomLight>(Room.Lights);
            foreach (var e in s.entities.Values)
            {
                if (e.kind != "prop" || e.light == null || e.lightOff || string.IsNullOrEmpty(e.asset) || e.state == "broken") continue;
                var at = WorldAt(e.pos, 1.8f);
                if (lights.Any(l => Vector2.Distance(new Vector2(l.at.x, l.at.z), new Vector2(at.x, at.z)) < 2.4f)) continue;
                var c = e.pos.Cell;
                lights.Add(new RoomLight { at = at, color = Coords.Hex(0xff9a48), intensity = 22, range = (float)e.light.dim * Coords.Tile, flicker = 0.18f, flame = true, cellX = (int)c.x, cellY = (int)c.y });
            }
            return lights;
        }

        void UpdateOpaqueCopyRequirement()
        {
            if (Rig?.Camera == null) return;
            bool hasOoze = false;
            foreach (var t in tokens.Values)
                if (!t.Dead && t.ModelId == "cistern_ooze") { hasOoze = true; break; }
            Rig.Camera.GetUniversalAdditionalCameraData().requiresColorOption = hasOoze ? CameraOverrideOption.UsePipelineSettings : CameraOverrideOption.Off;
        }

        void Unload()
        {
            queue.Clear(); ambient.Clear(); fans.Clear(); stride.Clear();
            until = null; hold = 0; beat = 0; awake = false; aiSteps = 0; aiTurn = null; recast.Clear(); WorldBeats = 0; visionDirty = false;
            conesDirty = true; lastConeHover = null; lastConeWatchers = -1; interactivePropsSeq = -1; interactivePropIds.Clear();
            ClearPointer();
            foreach (var t in tokens.Values) t.Dispose();
            tokens.Clear();
            Room?.Dispose();
            if (Rig != null) { Rig.GroundAt = null; Rig.RaycastFloor = null; }
            if (world != null) { world.gameObject.SetActive(false); Kill.Object(world.gameObject); }
            Room = null; world = null; Selected = null; Banner = null; Flash = null;
        }

        void OnDestroy()
        {
            Unload();
            sky?.Dispose();
            Materials?.Dispose();
        }

        TokenView AddToken(Entity e)
        {
            var t = new TokenView(world, Assets.catalog, Materials, e, Room != null ? (Func<Tile, float>)Room.GroundTile : null);
            tokens[e.id] = t;
            t.SetCombat(Director.Mirror.mode == "tactical");
            if (e.hidden) t.SetHidden(true);
            return t;
        }

        // ---------------------------------------------------------------- intents and events

        /// <summary>A player's order. It replaces any walk under way and wakes the world.</summary>
        public List<EngineEvent> Dispatch(Intent intent)
        {
            // exploring counts no turns, so only guard against one cast landing twice from a double click
            var cast = State.mode == "free_roam" && intent is In.UseAbility u ? u.entity + ":" + u.ability : null;
            if (cast != null && recast.TryGetValue(cast, out var ready) && Time.unscaledTime < ready) { Say("Still casting"); return new List<EngineEvent>(); }
            Strides.Override(intent);
            var events = Send(intent, true);
            if (cast != null && (Seat != null || events.Any(e => e is Ev.AbilityUsed))) recast[cast] = Time.unscaledTime + RecastSeconds;
            return events;
        }

        const float RecastSeconds = 1.5f;
        readonly SortedDictionary<string, float> recast = new SortedDictionary<string, float>(StringComparer.Ordinal);

        List<EngineEvent> Send(Intent intent, bool player)
        {
            if (player) awake = true;
            if (Seat != null)
            {
                var refusal = Seat.Refusal(intent);
                if (refusal != null) Say(char.ToUpperInvariant(refusal[0]) + refusal.Substring(1));
                else Seat.Submit(intent);
                return new List<EngineEvent>();
            }
            var events = Store.Dispatch(intent);
            Feed(events);
            if (!(intent is In.AdvanceWorldBeat)) { sight = null; }
            return events;
        }

        /// <summary>Events the host has decided: the board's own store takes them in and plays them.</summary>
        public void Receive(IReadOnlyList<EngineEvent> events)
        {
            Store.Ingest(events);
            Feed(events);
            sight = null;
            if (events.Any(e => e is Ev.Moved || e is Ev.Jumped)) awake = true;
            Strides.Answered(events);
        }

        /// <summary>Play events that were decided elsewhere: the replay path and the network's.</summary>
        public void Feed(IEnumerable<EngineEvent> events)
        {
            var played = events as IReadOnlyList<EngineEvent> ?? events.ToList();
            foreach (var ev in played)
                foreach (var cmd in Director.Push(ev))
                    queue.Enqueue(cmd);
            if (played.Count > 0) Fed?.Invoke(played);
        }

        public void WalkTo(Tile to)
        {
            if (Selected == null) return;
            awake = true;
            Strides.WalkTo(Selected, to);
            ClearPointer();
            RefreshOverlays();
        }

        /// <summary>Esc: drop a pending action, else stop walking.</summary>
        public void Cancel()
        {
            if (Pending != null) { SetPending(null); return; }
            if (Strides.Stop()) RefreshOverlays();
        }

        public void EndTurn()
        {
            if (State.mode == "tactical") Dispatch(new In.EndTurn());
            else Dispatch(new In.AdvanceWorldBeat());
        }

        public void Select(string id)
        {
            if (id == null || State.E(id) == null) return;
            Selected = id;
            foreach (var t in tokens.Values) t.Selected = t.Id == id;
            SetPending(null);
            RefreshOverlays();
        }

        public void Say(string message) { Flash = message; flashLeft = 3; }
        void Announce(string message) { Banner = message; bannerLeft = 2.2f; }

        float fanfareAt = -10;
        /// <summary>One fanfare for a moment that earns two, as when the last foe is the Warden.</summary>
        void Fanfare()
        {
            if (Time.unscaledTime - fanfareAt < 4) return;
            fanfareAt = Time.unscaledTime;
            Sound.Play(SoundId.victory_fanfare);
        }

        // ---------------------------------------------------------------- the clock

        void Update() { if (AutoTick && Store != null) Advance(Time.deltaTime); }

        readonly List<Vector3> watched = new List<Vector3>();

        /// <summary>Out of doors, no tree may hide a creature on show or the tile under the pointer.</summary>
        void ClearTheView()
        {
            watched.Clear();
            foreach (var t in tokens.Values)
                if (t.Visible && !t.Dead) watched.Add(t.Position + Vector3.up);
            if (HoverCell is Tile at) watched.Add(WorldAt(at, 0.3f));
            Room.ClearTheView(watched, Rig.ToCamera);
        }

        public void Advance(float dt)
        {
            clock += dt;
            // long queues hurry up, but never while a hero is walking to a click
            var speed = queue.Count > 6 && !Strides.Walking ? 3 : 1;
            Play(dt * speed);
            foreach (var t in tokens.Values)
            {
                var was = t.Position;
                t.Tick(dt * speed, clock);
                Footsteps(t, was);
            }
            if (ambient.Count > 0)
            {
                ambientDone.Clear();
                foreach (var id in ambient)
                    if (!tokens.TryGetValue(id, out var at) || !at.Moving) ambientDone.Add(id);
                for (int i = 0; i < ambientDone.Count; i++) ambient.Remove(ambientDone[i]);
            }
            Strides.Tick(dt);
            EnemyTurn(dt);
            WorldClock(dt);

            Rig.Tick(dt);
            if (cutDirty || Mathf.Abs(Mathf.DeltaAngle(cutYaw, Rig.Yaw * Mathf.Rad2Deg)) > 3)
            {
                cutYaw = Rig.Yaw * Mathf.Rad2Deg;
                cutDirty = false;
                Room.SetCutaway(Rig.ToCamera, true);
                RefreshFlames();
            }
            Room.Tick(dt, clock);
            Fog.Tick(dt);
            foreach (var t in tokens.Values) t.SetVisible(t.Faction == "party" || Fog.IsVisible(t.LivePosition.x, t.LivePosition.y));
            ClearTheView();
            torchScratch.Clear();
            int torchIdx = 0;
            foreach (var t in tokens.Values)
            {
                if (t.Light != null && !t.LightOff && !t.Dead && t.Visible)
                {
                    torchScratch.Add(new RoomLightingController.Torch { at = t.Position + t.Root.right * 0.45f + Vector3.up * 2.1f, seed = torchIdx * 13.3f });
                    torchIdx++;
                }
            }
            Lighting.SetTorches(torchScratch);
            Lighting.Tick(dt, clock);
            Dice.Tick(dt, speed);
            Sound.Tick(dt);
            TickPointer(dt);
            Overlays.TickConePulse(clock);
            if ((coneWait -= dt) <= 0) { coneWait = 0.08f; DrawCones(); }
            Overlays.Tick(dt, Rig.Camera);
            if (bannerLeft > 0 && (bannerLeft -= dt) <= 0) Banner = null;
            if (flashLeft > 0 && (flashLeft -= dt) <= 0) Flash = null;
        }

        bool visionDirty;

        void Play(float dt)
        {
            if (hold > 0 && (hold -= dt) > 0) return;
            hold = 0;
            while (queue.Count > 0 && hold <= 0)
            {
                if (until != null) break;
                if (ambient.Count > 0 && Settle.Contains(queue.Peek().op)) break;       // guards finish their stride first
                Run(queue.Dequeue());
            }
            if (visionDirty) { visionDirty = false; RefreshVision(false); }
            if (until != null && until()) { until = null; }
            if (queue.Count == 0 && until == null && hold <= 0 && overlaysStale) RefreshOverlays();
        }

        void Footsteps(TokenView t, Vector3 was)
        {
            var moved = Vector3.Distance(was, t.Position);
            if (moved <= 0 || !t.Visible || t.Leaping) return;
            stride.TryGetValue(t.Id, out var walked);
            walked += moved;
            if (walked >= 1.2f)
            {
                walked = 0;
                var cell = t.LivePosition.Cell;
                var wet = State.surfaces.Get(Str.Key((int)cell.x, (int)cell.y))?.kind == "water";
                Sound.Play(wet ? SoundId.step_water : t.Hidden ? SoundId.step_sneak : Theme == "tavern" ? SoundId.step_wood : SoundId.step_stone);
            }
            stride[t.Id] = walked;
        }

        void EnemyTurn(float dt)
        {
            var s = State;
            var actor = s.turn.active;
            if (s.mode != "tactical" || actor == null || s.E(actor)?.faction != "hostile") { aiSteps = 0; aiTurn = null; aiWait = 0; return; }
            // the step limit is per turn: a new turn, or a new fight, starts counting again
            var turn = s.round + ":" + actor;
            if (turn != aiTurn) { aiTurn = turn; aiSteps = 0; }
            if (!AiEnabled || Busy || ambient.Count > 0 || tokens.Values.Any(t => t.Moving)) { aiWait = 0; return; }
            if (Seat != null && (!Seat.IsHost || Seat.Unacked > 0)) { aiWait = 0; return; }     // only the host runs the foes
            if ((aiWait += dt) < AiDelay) return;
            aiWait = 0;
            var intent = MonsterAi.Next(s, actor);
            if (++aiSteps > AiStepLimit) intent = new In.EndTurn();
            var events = Send(intent, false);
            if (intent is In.EndTurn) aiSteps = 0;
            else if (Seat != null) return;
            else if (events.All(e => e is Ev.Rejected || e is Ev.MoveRejected)) { Send(new In.EndTurn(), false); aiSteps = 0; }
        }

        void WorldClock(float dt)
        {
            var s = State;
            if (Seat != null && (!Seat.IsHost || Seat.Unacked > 0)) return;
            if (!WorldRuns || !awake || !AiEnabled || s.mode != "free_roam" || s.parley != null || Pending != null || Busy && !Strides.Walking) return;
            if ((beat += dt) < BeatSeconds || Busy) return;     // on a long walk the beat falls between two strides
            beat = 0;
            WorldBeats++;
            Send(new In.AdvanceWorldBeat(), false);
        }

        // ---------------------------------------------------------------- playing the director's commands

        Vector3 Spot(string id, float height = 0)
        {
            var t = Token(id);
            if (t != null) return t.Position + Vector3.up * height;
            var e = id == null ? null : Director.Mirror.E(id);
            return e != null ? WorldAt(e.pos, height) : Vector3.zero;
        }

        string Name(string id) => id == null ? "" : Director.Mirror.E(id)?.name ?? id;

        void Float(string id, string text, Color colour)
        {
            if (Director.Mirror.E(id) == null && Token(id) == null) return;
            var t = Token(id);
            if (t == null || t.Visible) Overlays.Float(text, Spot(id), colour);
        }

        void Run(BoardCmd c)
        {
            var mirror = Director.Mirror;
            switch (c.op)
            {
                case "walk":
                {
                    var t = Token(c.id);
                    if (t == null) break;
                    if (c.ambient)
                    {
                        ambient.Add(c.id);
                        t.Walk(c.path, c.facing, c.run, 1, BeatSeconds * 0.97f);
                        break;
                    }
                    ambient.Remove(c.id);
                    t.Walk(c.path, c.facing, c.run);
                    until = () => !t.Moving;
                    break;
                }
                case "door":
                    Sound.Play(c.state == "locked" ? SoundId.door_locked : c.from == "locked" ? SoundId.lock_pick : SoundId.door_open);
                    hold = Room.SetDoor(c.key, c.state);
                    Lighting.EdgeChanged(mirror, c.key);
                    break;
                case "edgeBreak":
                    Sound.Play(SoundId.wall_smash);
                    hold = Room.BreakEdge(c.key);
                    Lighting.EdgeChanged(mirror, c.key);
                    break;
                case "edgeReveal": hold = Room.RevealEdge(c.key); break;
                case "roll":
                    if (c.sides == 20) RollDie(c.value, c.by);
                    else { Say($"d{c.sides} → {c.value}"); hold = 0.4f; }
                    break;
                case "faction":
                    Token(c.id)?.SetFaction(c.faction);
                    conesDirty = true;
                    if (c.calmed) Float(c.id, "Stands down", Coords.Hex(0x8cf0b0));
                    else if (c.faction == "hostile") Float(c.id, "The truce is broken!", Coords.Hex(0xff8a70));
                    break;
                case "gear": Token(c.id)?.SetGear(c.gear, c.equipped); break;
                case "spawn":
                    if (c.entity.kind == "prop") Room.Add(c.entity);
                    else if (!tokens.ContainsKey(c.id)) { AddToken(c.entity); conesDirty = true; UpdateOpaqueCopyRequirement(); }
                    break;
                case "despawn":
                    Token(c.id)?.Dispose();
                    tokens.Remove(c.id);
                    conesDirty = true;
                    UpdateOpaqueCopyRequirement();
                    break;
                case "turn":
                    foreach (var t in tokens.Values) t.Active = t.Id == c.id;
                    if (c.id != null && mirror.E(c.id)?.faction == "party") { Select(c.id); Sound.Play(SoundId.turn_chime); Rig.Focus(Spot(c.id)); }
                    overlaysStale = true;
                    break;
                case "reject":
                    Say(c.reason);
                    break;
                case "vision": visionDirty = true; break;
                case "interrupt":
                    Announce(c.reason == "challenged" ? "“Halt!”" : c.reason == "spotted" ? $"{Name(c.id)} is spotted" : c.reason == "spotted_trap" ? "A trap!" : c.reason == "trap" ? "Trap!"
                        : c.reason == "blocked" ? "The way is blocked" : c.reason == "budget" ? "Out of movement" : c.reason == "downed" ? $"{Name(c.id)} falls" : c.reason == "slipped" ? $"{Name(c.id)} slips" : c.reason);
                    hold = 0.3f;
                    break;
                case "check":
                    if (c.big) { RollDie(c.check.die, c.id); }
                    else hold = 0.25f;
                    if (Token(c.id) != null) Float(c.id, $"{c.check.skillOrSave ?? c.check.kind} {c.check.total}" + (c.check.dc != null ? $" vs {c.check.dc}" : ""), c.check.Passed ? Coords.Hex(0xc8f0a0) : Coords.Hex(0xffb0a0));
                    break;
                case "awareness":
                    conesDirty = true;
                    if (c.state == "SUSPICIOUS") Float(c.id, "?", Coords.Hex(TabletopOverlays.Amber));
                    else if (c.state == "ALERT") Float(c.id, "!", Coords.Hex(0xff5a40));
                    break;
                case "hidden": Token(c.id)?.SetHidden(c.hidden); break;
                case "noise":
                    if (c.at != null && Fog.IsExplored(c.at.Value.x, c.at.Value.y)) Overlays.Float("♪ " + c.reason, WorldAt(c.at.Value), Coords.Hex(0xd8c8a0), 0.8f);
                    break;
                case "trapReveal": Room.RevealTrap(c.id); Overlays.ShowHazards(Room.RevealedTrapTiles()); break;
                case "trapFire":
                    Sound.Play(SoundId.trap_snap);
                    Room.RevealTrap(c.id); Overlays.ShowHazards(Room.RevealedTrapTiles());
                    hold = 0.35f;
                    break;
                case "trapDisarm": Room.DisarmTrap(c.id); Overlays.ShowHazards(Room.RevealedTrapTiles()); break;
                case "oa":
                    if (!c.hit) Sound.Play(SoundId.melee_miss);
                    Token(c.id)?.Attack(Spot(c.target), AnimParams.Slash);
                    Say($"{Name(c.id)} makes an opportunity attack — {(c.hit ? $"hit for {c.amount}" : "miss")}");
                    hold = 0.45f;
                    break;
                case "attack":
                {
                    var t = Token(c.id);
                    var at = Spot(c.target);
                    t?.Attack(at, c.ranged ? AnimParams.Shoot : AnimParams.Slash);
                    Sound.Play(c.ranged ? SoundId.bow_shot : c.hit ? SoundId.melee_hit : SoundId.melee_miss);
                    if (!c.hit) Float(c.target, "Miss", Coords.Hex(0xc8c8c8));
                    hold = c.ranged ? 0.55f : 0.4f;
                    break;
                }
                case "damage":
                    if (c.amount > 0) { Sound.Play(SoundId.melee_hit); Token(c.id)?.Hit(); }
                    Float(c.id, c.amount > 0 ? $"−{c.amount}" : "0 (immune)", Coords.Hex(0xff8070));
                    break;
                case "heal":
                    if (c.amount > 0) Sound.Play(SoundId.heal_chime);
                    Float(c.id, $"+{c.amount} HP", Coords.Hex(0x8cf0a0));
                    Token(c.id)?.SetDown(false);
                    break;
                case "condition":
                    Float(c.id, c.state, Coords.Hex(0xe0c8ff));
                    if (c.state == "downed") Token(c.id)?.SetDown(true);
                    break;
                case "conditionOff":
                    if (c.state == "downed") Token(c.id)?.SetDown(false);
                    break;
                case "downed":
                    Sound.Play(SoundId.downed_bell);
                    Token(c.id)?.SetDown(true);
                    Announce($"{Name(c.id)} is DOWN");
                    hold = 0.6f;
                    break;
                case "deathSave": Float(c.id, $"Death saves {c.pass}✓ {c.fail}✗", Coords.Hex(0xe0c8ff)); break;
                case "shade": Token(c.id)?.BecomeShade(); break;
                case "died": Token(c.id)?.Die(); conesDirty = true; hold = 0.5f; break;
                case "surfaces": RefreshSurfaces(); break;
                case "prop":
                {
                    var was = Room.PropBounds(c.id);
                    var e = mirror.E(c.id);
                    hold = Room.SetPropState(c.id, c.state, c.at, c.facing);
                    if (c.state == Waygate.Unsealed)
                    {
                        Announce("The chains break. The Waygate stands open.");
                        Fanfare();
                        if (was != null)
                        {
                            Lighting.Burst(was.Value.center, Coords.Hex(0xffc857), 1.4f, 70);
                            Lighting.Burst(was.Value.center + Vector3.up, Coords.Hex(0x3ddc84), 1.8f, 50);
                        }
                    }
                    if ((c.state == "broken" || c.state == "exploded") && e?.light != null && was != null) Lighting.Extinguish(was.Value.center);
                    if (c.state == "exploded") Lighting.Burst(WorldAt(e.pos, 1), Coords.Hex(0xff8a30), 0.7f, 60);
                    break;
                }
                case "shoved":
                {
                    var t = Token(c.id);
                    if (t == null || c.at == null) break;
                    t.Walk(new[] { c.at.Value }, Coords.Heading(t.Yaw), false, 6 / TokenView.WalkSpeed);
                    t.Hit();
                    hold = 0.35f;
                    break;
                }
                case "throw":
                    if (c.at != null) Token(c.id)?.Attack(WorldAt(c.at.Value), AnimParams.CastOneHanded);
                    Float(c.id, c.item.Replace('_', ' '), Coords.Hex(0xe8d8b0));
                    hold = 0.5f;
                    break;
                case "ability": PlayAbility(c); break;
                case "reactionUsed": Float(c.id, c.ability.Replace('_', ' '), Coords.Hex(0xb8e0ff)); break;
                case "face": Token(c.id)?.Face(c.facing); break;
                case "leap":
                {
                    var t = Token(c.id);
                    if (t == null || c.at == null) break;
                    ambient.Remove(c.id);
                    Sound.Play(SoundId.melee_miss);     // the whoosh of take-off
                    t.Leap(c.at.Value, c.facing, () => Sound.Play(SoundId.step_stone));
                    until = () => !t.Moving;
                    break;
                }
                case "blink":
                    if (c.at != null && Token(c.id) is TokenView moved)
                    {
                        Lighting.Burst(moved.Position + Vector3.up, Coords.Hex(0x90b0ff));
                        moved.Place(c.at.Value, Coords.Heading(moved.Yaw));
                        Lighting.Burst(moved.Position + Vector3.up, Coords.Hex(0x90b0ff));
                    }
                    break;
                case "mode":
                    aiSteps = 0; aiTurn = null;
                    SetCombat(c.state == "tactical");
                    Announce(c.state == "tactical" ? "Combat!" : "The fight is over");
                    Strides.Stop(Selected);
                    if (c.state != "tactical") { foreach (var t in tokens.Values) t.Active = false; if (!mirror.entities.Values.Any(e => e.faction == "hostile" && !e.dead)) Fanfare(); }
                    overlaysStale = true;
                    break;
                case "initiative": Announce("Roll for initiative"); hold = 0.4f; break;
                case "round": Say($"Round {c.value}"); break;
                case "budget": overlaysStale = true; break;
                case "rested": Announce("The party rests"); break;
                case "countered": Float(c.by, "Counterspell!", Coords.Hex(0xb8e0ff)); break;
                case "revealed":
                    Token(c.id)?.Reveal();
                    Token(c.id)?.SetCombat(mirror.mode == "tactical");
                    conesDirty = true;
                    Announce("It was never a chest!");
                    hold = 0.5f;
                    break;
                case "concentration": break;
                default: Debug.LogWarning("Board: unhandled command " + c.op); break;
            }
        }

        void RollDie(int value, string by)
        {
            var at = by != null && (Token(by) != null || Director.Mirror.E(by) != null) ? Spot(by) : Rig.Target;
            var right = Rig.transform.right; right.y = 0; right.Normalize();
            var toCamera = Rig.ToCamera;
            Dice.Roll(value, at - right * 1.6f + toCamera * 1.2f, at + right * 0.9f + toCamera * 1.5f, Rig.transform);
            Sound.Play(SoundId.dice_roll);
            var total = DiceView.Duration + 0.1f;
            var land = clock + total;
            until = () =>
            {
                if (clock < land) return false;
                if (value == 20 || value == 1) Sound.Play(value == 20 ? SoundId.dice_crit : SoundId.dice_fumble);
                return true;
            };
        }

        void PlayAbility(BoardCmd c)
        {
            var def = AbilityDefs.Get(c.ability);
            if (def == null || Token(c.id) == null) return;
            var t = Token(c.id);
            var cue = c.ability + " " + def.fx;
            bool Has(params string[] words) => words.Any(cue.Contains);
            if (Has("fire", "cinder")) Sound.Play(SoundId.spell_fire);
            else if (Has("frost", "ice_")) Sound.Play(SoundId.spell_frost);
            else if (Has("lightning", "shatter", "thunder", "chain")) Sound.Play(SoundId.spell_lightning);
            else if (Has("radiant", "guardians", "pillar", "ring_gold")) Sound.Play(SoundId.spell_radiant);
            else if (def.fx != "none" && def.fx != "heal") Sound.Play(SoundId.spell_arcane);
            var to = c.target != null ? Spot(c.target) : c.at != null ? WorldAt(c.at.Value) : t.Position + t.Root.forward;
            var trigger = Trigger(def.anim);
            if (trigger != null) t.Attack(to, trigger);
            Float(c.id, def.name, Coords.Hex(0xfbe9c0));
            if (def.fx != "none")
            {
                var colour = Has("fire", "cinder") ? 0xff7a30 : Has("frost", "ice_", "cold") ? 0x9fdcff : Has("lightning", "shatter", "thunder") ? 0xa8c8ff : Has("radiant", "gold", "heal") ? 0xffe6a0 : 0xb68cff;
                Lighting.Burst((def.target == "self" ? t.Position : to) + Vector3.up * 1.2f, Coords.Hex(colour), 0.8f, 40);
            }
            hold = def.anim == "none" ? 0.1f : 0.35f;
        }

        static string Trigger(string anim)
        {
            switch (anim)
            {
                case "slash": return AnimParams.Slash;
                case "slash_heavy": return AnimParams.SlashHeavy;
                case "slash_2h": return AnimParams.SlashTwoHanded;
                case "bow_shot": return AnimParams.Shoot;
                case "cast_1h": return AnimParams.CastOneHanded;
                case "cast_2h": return AnimParams.CastTwoHanded;
                case "cast_buff": return AnimParams.CastBuff;
                case "dodge": return AnimParams.Dodge;
                default: return null;
            }
        }

        void SetCombat(bool on)
        {
            foreach (var t in tokens.Values) t.SetCombat(on);
            Sound.SetZone(on ? AmbienceZone.Combat : Theme == "tavern" ? AmbienceZone.Tavern : Theme == "wildlands" ? AmbienceZone.Forest
                : Theme == "village" ? AmbienceZone.Town : AmbienceZone.Dungeon);
        }

        // ---------------------------------------------------------------- what the party can see

        void RefreshVision(bool instant)
        {
            visionDirty = false;
            var mirror = Director.Mirror;
            sight = null; fans.Clear(); conesDirty = true;
            Fog.SetVisible(Awareness.PartyVision(mirror).Ordered, instant);
            foreach (var t in tokens.Values)
            {
                var e = mirror.E(t.Id);
                if (e != null) t.LightOff = e.lightOff;
            }
            RefreshSurfaces();
            RefreshFlames();
            Overlays.ShowHazards(Room.RevealedTrapTiles());
        }

        void RefreshSurfaces()
        {
            var mirror = Director.Mirror;
            Overlays.ShowSurfaces(mirror, Fog.IsExplored);
            Lighting.SetFires(mirror.surfaces.Where(kv => kv.Value.kind == "fire").Select(kv => Str.ParseKey(kv.Key))
                .Where(p => Fog.IsExplored(p.x, p.y)).Select(p => ((int)p.x, (int)p.y)).ToList());
        }

        void RefreshFlames() => Lighting.ShowFlames((x, y) => Fog.IsExplored(x, y), Room.IsSideCut);

        /// <summary>Every visible watcher's sight, drawn from where its miniature is standing right now.</summary>
        void DrawCones()
        {
            if (ShowCones != lastShowCones || HoveredFoe != lastConeHover)
            {
                lastShowCones = ShowCones;
                lastConeHover = HoveredFoe;
                conesDirty = true;
            }
            if (!ShowCones)
            {
                if (!conesDirty) return;
                conesDirty = false;
                lastConeWatchers = 0;
                Overlays.ShowCones(Array.Empty<TabletopOverlays.Cone>(), clock);
                return;
            }
            var mirror = Director.Mirror;
            bool cullDistant = mirror.grid.w * mirror.grid.h > 900;
            Vector3 heroPos = Selected != null && Token(Selected) is TokenView sel ? sel.Position : Rig.Target;
            Vector3 camFocus = Rig.Target;
            if (cullDistant && (camFocus - lastConeFocus).sqrMagnitude > 16f)
            {
                lastConeFocus = camFocus;
                conesDirty = true;
            }
            const float maxDistWorld2 = (28f * Coords.Tile) * (28f * Coords.Tile);
            int watcherCount = 0;
            foreach (var t in tokens.Values)
            {
                var e = mirror.E(t.Id);
                if (e == null || !t.Visible || t.Dead || !Awareness.IsWatcher(e)) continue;
                bool wary = e.awareness == "SUSPICIOUS";
                if (cullDistant && !wary && e.awareness != "ALERT" && HoveredFoe != t.Id)
                {
                    float dh = (t.Position - heroPos).sqrMagnitude, dc = (t.Position - camFocus).sqrMagnitude;
                    if (dh > maxDistWorld2 && dc > maxDistWorld2) continue;
                }
                watcherCount++;
                if (!fans.TryGetValue(t.Id, out var c) || (c.at - t.Position).sqrMagnitude > 0.0025f || Mathf.Abs(Mathf.DeltaAngle(c.yaw, t.Yaw)) > 1f)
                    conesDirty = true;
            }
            if (watcherCount != lastConeWatchers) { lastConeWatchers = watcherCount; conesDirty = true; }
            if (!conesDirty) return;
            conesDirty = false;

            var cones = new List<TabletopOverlays.Cone>(watcherCount);
            foreach (var t in tokens.Values)
            {
                var e = mirror.E(t.Id);
                if (e == null || !t.Visible || t.Dead || !Awareness.IsWatcher(e)) continue;
                bool wary = e.awareness == "SUSPICIOUS";
                if (cullDistant && !wary && e.awareness != "ALERT" && HoveredFoe != t.Id)
                {
                    float dh = (t.Position - heroPos).sqrMagnitude, dc = (t.Position - camFocus).sqrMagnitude;
                    if (dh > maxDistWorld2 && dc > maxDistWorld2) continue;
                }
                if (!fans.TryGetValue(t.Id, out var cached) || (cached.at - t.Position).sqrMagnitude > 0.0025f || Mathf.Abs(Mathf.DeltaAngle(cached.yaw, t.Yaw)) > 1f)
                {
                    sight = sight ?? Awareness.Context(mirror);
                    var fan = Awareness.Fan(mirror, e, sight, new FanView
                    {
                        pos = t.LivePosition, heading = t.LiveHeading, step = 0.25,
                        rays = (e.vision?.coneDeg ?? 360) >= 360 ? 96 : 72, known = p => Fog.IsExplored(p.x, p.y),
                    });
                    fans[t.Id] = cached = (t.Position, t.Yaw, fan);
                }
                cones.Add(new TabletopOverlays.Cone
                {
                    at = t.Position, fan = cached.fan, wary = wary,
                    emphasis = HoveredFoe == null ? 1 : HoveredFoe == t.Id ? 1.35f : 0.7f,
                });
            }
            Overlays.ShowCones(cones, clock);
        }
    }
}
