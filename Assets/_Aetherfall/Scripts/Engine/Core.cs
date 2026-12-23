// Small shared pieces: ordinal-sorted maps, positions, stable sorting and the seeded PRNG.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Aetherfall.Engine
{
    /// <summary>A string map that always iterates in ordinal key order, so every peer walks it the same way.</summary>
    public sealed class SMap<T> : SortedDictionary<string, T>
    {
        public SMap() : base(StringComparer.Ordinal) { }
        public SMap(IDictionary<string, T> source) : base(source, StringComparer.Ordinal) { }
        /// <summary>The value, or default when the key is missing (or null).</summary>
        public T Get(string key) => key != null && TryGetValue(key, out var v) ? v : default;
        public SMap<T> Copy() => new SMap<T>(this);
        public SMap<T> Copy(Func<T, T> clone)
        {
            var m = new SMap<T>();
            foreach (var kv in this) m.Add(kv.Key, clone(kv.Value));
            return m;
        }
        /// <summary>The keys as a list that stays valid while the map changes.</summary>
        public List<string> KeyList() => new List<string>(Keys);
    }

    /// <summary>A spot on the board. (3, 4) is the centre of cell (3, 4). 1 unit = 5 ft.</summary>
    public readonly struct Tile : IEquatable<Tile>
    {
        public readonly double x, y;
        public Tile(double x, double y) { this.x = x; this.y = y; }
        public bool Equals(Tile o) => x == o.x && y == o.y;
        public override bool Equals(object o) => o is Tile t && Equals(t);
        public override int GetHashCode() => unchecked(x.GetHashCode() * 397 ^ y.GetHashCode());
        public static bool operator ==(Tile a, Tile b) => a.Equals(b);
        public static bool operator !=(Tile a, Tile b) => !a.Equals(b);
        public override string ToString() => Str.Num(x) + "," + Str.Num(y);
        /// <summary>The grid cell this position is in.</summary>
        public Tile Cell => new Tile(Math.Floor(x + 0.5), Math.Floor(y + 0.5));
        public int CellX => (int)Math.Floor(x + 0.5);
        public int CellY => (int)Math.Floor(y + 0.5);
        public double Dist(Tile o) { double dx = x - o.x, dy = y - o.y; return Math.Sqrt(dx * dx + dy * dy); }
        public double Dist2(Tile o) { double dx = x - o.x, dy = y - o.y; return dx * dx + dy * dy; }
    }

    public static class Str
    {
        public static string Num(double v) => (v + 0.0).ToString("R", CultureInfo.InvariantCulture);
        public static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);
        /// <summary>Key of the cell holding (x, y): walls, light, surfaces and smoke stay on the grid.</summary>
        public static string Key(double x, double y) => Num((int)Math.Floor(x + 0.5)) + "," + Num((int)Math.Floor(y + 0.5));
        public static string Key(Tile t) => Key(t.x, t.y);
        public static string EdgeKey(double x, double y, string dir) => Num((int)x) + "," + Num((int)y) + "," + dir;
        public static Tile ParseKey(string k)
        {
            int c = k.IndexOf(',');
            return new Tile(double.Parse(k.Substring(0, c), CultureInfo.InvariantCulture), double.Parse(k.Substring(c + 1), CultureInfo.InvariantCulture));
        }
    }

    public static class Sorting
    {
        /// <summary>A stable sort, as Array.prototype.sort is: equal items keep the order they came in.</summary>
        public static List<T> Stable<T>(IEnumerable<T> items, Comparison<T> compare)
        {
            var list = new List<T>(items);
            var order = new int[list.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) => { int c = compare(list[a], list[b]); return c != 0 ? c : a - b; });
            var sorted = new List<T>(list.Count);
            foreach (int i in order) sorted.Add(list[i]);
            return sorted;
        }
    }

    /// <summary>mulberry32. The whole state is one uint32, so it travels inside snapshots and events.</summary>
    public sealed class RngState
    {
        public uint s;
        public RngState() { }
        public RngState(uint s) { this.s = s; }
        public RngState Copy() => new RngState(s);
    }

    public static class Rng
    {
        public static RngState Seed(long seed)
        {
            uint s = unchecked((uint)seed);
            return new RngState(s == 0 ? 0x9e3779b9u : s);
        }
        /// <summary>Advances the state in place; returns a value in [0, 1).</summary>
        public static double Next(RngState r)
        {
            unchecked
            {
                r.s += 0x6d2b79f5u;
                uint t = r.s;
                t = (t ^ (t >> 15)) * (t | 1u);
                t ^= t + (t ^ (t >> 7)) * (t | 61u);
                return (t ^ (t >> 14)) / 4294967296.0;
            }
        }
        public static int RollDie(RngState r, int sides) => 1 + (int)Math.Floor(Next(r) * sides);
        public static int Int(RngState r, int lo, int hi) => lo + (int)Math.Floor(Next(r) * (hi - lo + 1));
    }
}
