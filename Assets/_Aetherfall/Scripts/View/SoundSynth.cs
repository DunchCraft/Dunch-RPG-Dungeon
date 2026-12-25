// Every sound the board can make without a recording: short recipes of filtered noise and swept tones, and three looping
// ambience beds, rendered to sample buffers. Pure maths with its own random stream; it never touches the rules' dice.
using System;

namespace Aetherfall.View
{
    public enum SoundId
    {
        ui_click, tome_open, tome_tab, equip_gear, talent_learn, loot_pickup, dice_roll, dice_crit,
        dice_fumble, turn_chime, ping_look, ping_attack, ping_danger, ping_hold,
        step_stone, step_water, step_wood, step_sneak, door_open, door_locked, lock_pick, wall_smash, trap_snap,
        melee_hit, melee_miss, bow_shot, spell_fire, spell_frost, spell_lightning, spell_radiant, spell_arcane,
        heal_chime, downed_bell, victory_fanfare, defeat_toll,
    }

    public enum AmbienceZone { None, Tavern, Dungeon, Combat, Forest, Town }

    public static class SoundSynth
    {
        public const int Rate = 44100, BedRate = 22050, BedSeconds = 16;

        enum Filter { Bandpass, Lowpass, Highpass }

        sealed class Mix
        {
            float[] data = new float[Rate / 4];
            public int Length;
            public readonly Random Random;
            public Mix(int seed) => Random = new Random(seed);

            public void Add(int at, float value)
            {
                if (at >= data.Length) Array.Resize(ref data, Math.Max(data.Length * 2, at + 1));
                data[at] += value;
                if (at >= Length) Length = at + 1;
            }

            public float[] Samples()
            {
                var output = new float[Math.Max(1, Length)];
                for (var i = 0; i < Length; i++) output[i] = Math.Max(-1, Math.Min(1, data[i]));
                return output;
            }

            static double Envelope(double t, double d, double volume, double attack)
            {
                double rise = Math.Min(attack, d * 0.26), mid = d * 0.39, floor = 0.00001;
                if (t < rise) return floor + (volume - floor) * t / rise;
                if (t < mid) return volume * Math.Pow(0.49, (t - rise) / (mid - rise));
                var from = volume * 0.49;
                return from * Math.Pow(floor / from, (t - mid) / (d - mid));
            }

            /// <summary>Noise through a resonant filter whose frequency slides.</summary>
            public void Burst(double delay, double hz, double d, double volume, Filter type = Filter.Bandpass, double to = 0, double attack = 0.003)
            {
                if (to <= 0) to = hz * 0.68;
                int start = (int)(delay * Rate), count = (int)(d * Rate);
                double x1 = 0, x2 = 0, y1 = 0, y2 = 0, b0 = 0, b1 = 0, b2 = 0, a1 = 0, a2 = 0;
                for (var i = 0; i < count; i++)
                {
                    var t = (double)i / Rate;
                    if ((i & 31) == 0)
                    {
                        var f = Math.Min(Rate * 0.45, hz * Math.Pow(to / hz, t / d));
                        double w = 2 * Math.PI * f / Rate, cos = Math.Cos(w), sin = Math.Sin(w);
                        // the low and high pass quality is in decibels, the band pass quality is a plain ratio
                        var alpha = sin / (2 * (type == Filter.Bandpass ? 1.7 : Math.Pow(10, 0.7 / 20)));
                        double a0 = 1 + alpha;
                        if (type == Filter.Bandpass) { b0 = alpha / a0; b1 = 0; b2 = -alpha / a0; }
                        else if (type == Filter.Lowpass) { b0 = (1 - cos) / 2 / a0; b1 = (1 - cos) / a0; b2 = b0; }
                        else { b0 = (1 + cos) / 2 / a0; b1 = -(1 + cos) / a0; b2 = b0; }
                        a1 = -2 * cos / a0; a2 = (1 - alpha) / a0;
                    }
                    var x = Random.NextDouble() * 2 - 1;
                    var y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                    x2 = x1; x1 = x; y2 = y1; y1 = y;
                    Add(start + i, (float)(y * Envelope(t, d, volume, attack)));
                }
            }

            /// <summary>A tone that slides from one pitch to another, optionally with a metallic modulator.</summary>
            public void Note(double delay, double hz, double d, double volume, double to = 0, bool sine = false, double fm = 0)
            {
                if (to <= 0) to = hz;
                int start = (int)(delay * Rate), count = (int)(d * Rate);
                double phase = 0, modulator = 0;
                for (var i = 0; i < count; i++)
                {
                    var t = (double)i / Rate;
                    var f = hz * Math.Pow(to / hz, t / d);
                    if (fm > 0 && t < d * 0.65)
                    {
                        modulator += hz * 2.73 / Rate;
                        f += Math.Sin(2 * Math.PI * modulator) * Envelope(t, d * 0.65, fm, 0.001);
                    }
                    phase += f / Rate;
                    var p = phase - Math.Floor(phase);
                    var wave = sine ? Math.Sin(2 * Math.PI * p) : p < 0.25 ? 4 * p : p < 0.75 ? 2 - 4 * p : 4 * p - 4;
                    Add(start + i, (float)(wave * Envelope(t, d, volume, 0.006)));
                }
            }

            public void Bell(double at, double f, double d = 0.72, double volume = 0.085)
            {
                Note(at, f, d, volume, f * 0.999, true);
                Note(at, f * 2.01, d * 0.53, volume * 0.32, f * 2, true);
            }

            public void Clack(double at, double f, double volume)
            {
                Burst(at, f, 0.063, volume);
                Note(at, f * 0.18, 0.084, volume * 0.54, f * 0.098);
            }
        }

        public static float[] Render(SoundId id)
        {
            var m = new Mix(1000 + (int)id);
            switch (id)
            {
                case SoundId.dice_roll:
                {
                    var times = new[] { 0, 0.084, 0.204, 0.37, 0.60 };
                    for (var i = 0; i < times.Length; i++) m.Clack(times[i], 1540 - i * 142, 0.27 - i * 0.032);
                    break;
                }
                case SoundId.dice_crit: { var i = 0; foreach (var f in new[] { 784, 988, 1175, 1568 }) m.Bell(i++ * 0.07, f); break; }
                case SoundId.dice_fumble: m.Clack(0, 630, 0.29); m.Note(0.05, 128, 0.34, 0.16, 46); break;
                case SoundId.ui_click: m.Clack(0, 1940, 0.084); break;
                case SoundId.step_wood: m.Clack(0, 1222, 0.107); m.Note(0.01, 220, 0.1, 0.04, 171); break;
                case SoundId.step_stone: m.Clack(0, 2050, 0.12); m.Burst(0.016, 3300, 0.07, 0.054); break;
                case SoundId.step_water: m.Burst(0, 480, 0.25, 0.18, Filter.Bandpass, 2800, 0.026); m.Burst(0.06, 3200, 0.18, 0.044, Filter.Highpass); break;
                case SoundId.step_sneak: m.Burst(0, 880, 0.15, 0.06, Filter.Bandpass, 1700, 0.035); m.Burst(0.04, 2200, 0.11, 0.032, Filter.Bandpass, 620, 0.022); break;
                case SoundId.tome_open:
                case SoundId.tome_tab:
                    m.Burst(0, 1300, id == SoundId.tome_open ? 0.38 : 0.19, 0.14, Filter.Bandpass, 4800, 0.04);
                    m.Burst(0.05, 4900, 0.13, 0.033, Filter.Highpass);
                    if (id == SoundId.tome_open) m.Clack(0.18, 690, 0.15);
                    break;
                case SoundId.equip_gear:
                case SoundId.loot_pickup:
                {
                    m.Burst(0, 750, 0.25, 0.22, Filter.Lowpass);
                    var times = new[] { 0, 0.054, 0.109 };
                    for (var i = 0; i < 3; i++) m.Bell(times[i], (id == SoundId.equip_gear ? 463 : 1280) + i * 165, 0.18, 0.055);
                    break;
                }
                case SoundId.door_open: m.Note(0, 186, 0.56, 0.082, 98, false, 144); m.Burst(0.01, 540, 0.52, 0.22, Filter.Bandpass, 260); m.Clack(0.42, 754, 0.38); break;
                case SoundId.door_locked:
                case SoundId.lock_pick:
                    foreach (var t in new[] { 0, 0.097 })
                    {
                        m.Clack(t, id == SoundId.lock_pick ? 2900 : 1250, 0.2);
                        m.Bell(t, id == SoundId.lock_pick ? 1950 : 370, 0.135, 0.07);
                    }
                    break;
                case SoundId.trap_snap: m.Burst(0, 3450, 0.16, 0.37); m.Note(0, 1450, 0.22, 0.12, 160, false, 500); break;
                case SoundId.wall_smash:
                    m.Burst(0, 1250, 0.93, 0.52, Filter.Lowpass, 105); m.Note(0, 115, 0.52, 0.21, 39);
                    foreach (var t in new[] { 0.1, 0.23, 0.4 }) m.Clack(t, 790, 0.19);
                    break;
                case SoundId.melee_hit: m.Note(0, 178, 0.17, 0.2, 58); m.Burst(0, 780, 0.16, 0.36); m.Bell(0.008, 635, 0.22, 0.06); break;
                case SoundId.melee_miss: m.Burst(0, 430, 0.24, 0.29, Filter.Bandpass, 3150, 0.055); m.Burst(0.055, 1700, 0.18, 0.13); break;
                case SoundId.bow_shot: m.Note(0, 470, 0.27, 0.115, 144, false, 170); m.Burst(0.02, 3200, 0.19, 0.14); break;
                case SoundId.spell_fire: m.Burst(0, 400, 0.89, 0.52, Filter.Lowpass, 4000, 0.14); m.Burst(0.15, 1900, 0.8, 0.34, Filter.Lowpass, 90); break;
                case SoundId.spell_frost:
                {
                    m.Burst(0, 5100, 0.69, 0.083, Filter.Highpass, 2800, 0.075);
                    var i = 0;
                    foreach (var f in new[] { 1520, 2290, 3060 }) m.Bell(0.07 * i++, f, 0.51, 0.043);
                    break;
                }
                case SoundId.spell_lightning:
                {
                    var times = new[] { 0, 0.035, 0.11, 0.18, 0.205 };
                    for (var i = 0; i < times.Length; i++) m.Burst(times[i], 4300 - i * 630, 0.084, 0.26, Filter.Highpass);
                    m.Note(0.02, 930, 0.29, 0.091, 64, false, 630);
                    break;
                }
                case SoundId.spell_arcane: m.Note(0, 233, 0.69, 0.088, 696, true, 74); m.Note(0.018, 237, 0.66, 0.085, 703, true); m.Burst(0, 500, 0.7, 0.12, Filter.Bandpass, 2100, 0.11); break;
                case SoundId.heal_chime:
                case SoundId.spell_radiant:
                {
                    var root = id == SoundId.heal_chime ? 523 : 392;
                    m.Bell(0, root, 1.2); m.Bell(0.085, root * 1.5, 1.1); m.Note(0.1, root / 2.0, 0.86, 0.05);
                    break;
                }
                case SoundId.defeat_toll:
                case SoundId.downed_bell:
                    m.Bell(0, 147, 1.75, 0.16); m.Bell(0.02, 222, 1.29, 0.075);
                    if (id == SoundId.defeat_toll) m.Bell(0.72, 98, 2, 0.16);
                    break;
                case SoundId.victory_fanfare:
                {
                    var i = 0;
                    foreach (var f in new[] { 294, 440, 587, 740, 880 }) { m.Bell(i * 0.14, f, 1); m.Note(i * 0.14, f / 2.0, 0.58, 0.075); i++; }
                    break;
                }
                case SoundId.talent_learn: { var i = 0; foreach (var f in new[] { 659, 988, 1318 }) m.Bell(i++ * 0.075, f, 0.96); break; }
                default:
                {
                    var (a, b) = id == SoundId.turn_chime ? (523, 784) : id == SoundId.ping_look ? (659, 880) : id == SoundId.ping_attack ? (440, 330) : id == SoundId.ping_danger ? (392, 370) : (494, 587);
                    m.Bell(0, a, 0.41, 0.06); m.Bell(0.105, b, 0.41, 0.06);
                    break;
                }
            }
            return m.Samples();
        }

        /// <summary>A sixteen second loop at <see cref="BedRate"/>: hearth crackle, underground air and drips, or a war drum.</summary>
        public static float[] Bed(AmbienceZone zone)
        {
            const int length = BedRate * BedSeconds;
            var data = new float[length];
            var random = new Random(77 + (int)zone);
            const double tau = 2 * Math.PI;
            double low = 0, mid = 0, high = 0, band = 0, warm = 0, pop = 0, drop = 0;
            for (var i = 0; i < length; i++)
            {
                var t = (double)i / BedRate;
                var white = random.NextDouble() * 2 - 1;
                var seam = Math.Min(1, Math.Min(i / 700.0, (length - i - 1) / 700.0));
                if (zone == AmbienceZone.Tavern)
                {
                    low = 0.996 * low + 0.004 * white; mid = 0.96 * mid + 0.04 * white; high = 0.82 * high + 0.18 * white;
                    warm += 0.12 * (low * 3 + mid + high * 0.42 - warm);
                    if (random.NextDouble() < 3.0 / BedRate) pop = 0.24 + random.NextDouble() * 0.38;
                    data[i] = (float)(seam * (warm * 0.79 + white * pop)); pop *= 0.982;
                }
                else if (zone == AmbienceZone.Dungeon)
                {
                    var f = tau * (145 + 35 * Math.Sin(t * tau / 8)) / BedRate;
                    low += f * band; band += f * (white - low - 0.33 * band);
                    if (random.NextDouble() < 0.42 / BedRate) drop = 0.24;
                    data[i] = (float)(seam * (band * 1.35 + drop * Math.Sin(tau * 794 * t - 35 * drop))); drop *= 0.99948;
                }
                else if (zone == AmbienceZone.Forest || zone == AmbienceZone.Town)
                {
                    // wind in two layers swelling over the loop; birds out in the woods, a smith at work in the village
                    low = 0.99 * low + 0.01 * white; mid = 0.9 * mid + 0.1 * white;
                    var swell = 0.55 + 0.45 * Math.Sin(t * tau / 8) * Math.Sin(t * tau * 3 / 16 + 1);
                    var wind = low * 2.2 * swell + (mid - low) * 0.12 * swell * swell;
                    if (random.NextDouble() < (zone == AmbienceZone.Forest ? 0.9 : 0.35) / BedRate) { drop = 0.16; pop = 2200 + random.NextDouble() * 1400; high = t; }
                    var age = t - high;
                    var call = drop * (zone == AmbienceZone.Forest
                        ? Math.Sin(tau * (pop * age + 1800 * age * age)) * (0.6 + 0.4 * Math.Sin(tau * 11 * age))
                        : Math.Sin(tau * 620 * age) * Math.Exp(-9 * age));
                    data[i] = (float)(seam * (wind + call)); drop *= 0.9994;
                }
                else
                {
                    warm += 0.028 * (white - warm);
                    var pulse = 0.5 + 0.5 * Math.Cos(tau * t * 1.25);
                    data[i] = (float)(seam * (warm * 0.48 + (0.13 + 0.18 * Math.Pow(pulse, 4)) * Math.Sin(tau * 55 * t) + 0.08 * Math.Sin(tau * 110 * t + Math.Sin(tau * t / 4))));
                }
            }
            return data;
        }
    }
}
