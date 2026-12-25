// Plays the board's sounds and keeps one ambience bed going, crossfading when the scene changes. A recording listed in the
// AudioOverrideCatalog wins over the synthesized recipe.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Aetherfall.View
{
    [NoAutoStaticsCleanup]     // read-only synthesized ambience sample cache
    public sealed class SoundscapeController : MonoBehaviour
    {
        public const float Master = 0.75f, BedLevel = 0.07f, Crossfade = 0.8f, StepGap = 1f / 7;
        static readonly ConcurrentDictionary<AmbienceZone, float[]> BedSamplesCache = new ConcurrentDictionary<AmbienceZone, float[]>();
        static bool prewarmStarted;

        readonly Dictionary<SoundId, AudioClip> clips = new Dictionary<SoundId, AudioClip>();
        readonly Dictionary<AmbienceZone, AudioClip> beds = new Dictionary<AmbienceZone, AudioClip>();
        readonly List<AudioClip> made = new List<AudioClip>();
        readonly List<SoundId> played = new List<SoundId>();
        readonly AudioSource[] ambience = new AudioSource[2];
        AudioSource effects, steps;
        AudioOverrideCatalog overrides;
        int front;
        float lastStep = -1;

        public AmbienceZone Zone { get; private set; }
        public IReadOnlyList<SoundId> LastPlayed => played;
        public bool Muted { get => effects != null && effects.mute; set { effects.mute = steps.mute = ambience[0].mute = ambience[1].mute = value; } }

        public void Setup(AudioOverrideCatalog catalog)
        {
            overrides = catalog;
            if (effects != null) return;
            effects = Source(); steps = Source();
            for (var i = 0; i < 2; i++) { ambience[i] = Source(); ambience[i].loop = true; ambience[i].volume = 0; }
            if (!prewarmStarted)
            {
                prewarmStarted = true;
                Task.Run(() =>
                {
                    foreach (AmbienceZone z in Enum.GetValues(typeof(AmbienceZone)))
                        if (z != AmbienceZone.None) BedSamplesCache.GetOrAdd(z, SoundSynth.Bed);
                });
            }
        }

        AudioSource Source()
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false; s.spatialBlend = 0; s.volume = Master;
            return s;
        }

        AudioClip Make(string name, float[] samples, int rate)
        {
            var clip = AudioClip.Create(name, samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            made.Add(clip);
            return clip;
        }

        public AudioClip Clip(SoundId id)
        {
            if (overrides != null && overrides.Find(id.ToString()) is AudioClip recorded) return recorded;
            if (!clips.TryGetValue(id, out var clip)) clips[id] = clip = Make(id.ToString(), SoundSynth.Render(id), SoundSynth.Rate);
            return clip;
        }

        public void Play(SoundId id)
        {
            var step = id == SoundId.step_stone || id == SoundId.step_water || id == SoundId.step_wood || id == SoundId.step_sneak;
            if (step)
            {
                if (Time.unscaledTime - lastStep < StepGap) return;
                lastStep = Time.unscaledTime;
            }
            played.Add(id);
            if (played.Count > 128) played.RemoveAt(0);
            if (effects == null) return;
            var source = step ? steps : effects;
            if (step) source.pitch = Random.Range(0.96f, 1.04f);
            source.PlayOneShot(Clip(id));
        }

        public void SetZone(AmbienceZone zone)
        {
            if (zone == Zone || effects == null) return;
            Zone = zone;
            front = 1 - front;
            if (zone == AmbienceZone.None) return;
            var key = "amb_" + zone.ToString().ToLowerInvariant();
            var clip = overrides != null ? overrides.Find(key) : null;
            if (clip == null && !beds.TryGetValue(zone, out clip))
                beds[zone] = clip = Make(key, BedSamplesCache.GetOrAdd(zone, SoundSynth.Bed), SoundSynth.BedRate);
            ambience[front].clip = clip;
            ambience[front].volume = 0;
            ambience[front].Play();
        }

        public void Tick(float dt)
        {
            if (effects == null) return;
            for (var i = 0; i < 2; i++)
            {
                var goal = i == front && Zone != AmbienceZone.None ? BedLevel : 0;
                ambience[i].volume = Mathf.MoveTowards(ambience[i].volume, goal, dt * BedLevel / Crossfade);
                if (goal == 0 && ambience[i].volume == 0 && ambience[i].isPlaying) ambience[i].Stop();
            }
        }

        void OnDestroy() { foreach (var c in made) Kill.Object(c); }
    }
}
