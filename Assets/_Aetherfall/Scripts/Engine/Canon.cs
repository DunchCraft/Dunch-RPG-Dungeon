// Stable JSON (sorted keys, empty values left out) and FNV-1a 32-bit, used to prove two states are identical.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace Aetherfall.Engine
{
    public static class Canon
    {
        private sealed class Member
        {
            public string name;
            public Func<object, object> get;
        }

        // A cache of each type's members, in name order. Filling it twice gives the same answer, so it is safe to keep.
        private static readonly object Gate = new object();
        private static readonly Dictionary<Type, Member[]> Members = new Dictionary<Type, Member[]>();

        private static Member[] MembersOf(Type t)
        {
            lock (Gate)
            {
                if (Members.TryGetValue(t, out var found)) return found;
                var list = new List<Member>();
                foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    var field = f;
                    list.Add(new Member { name = field.Name, get = field.GetValue });
                }
                if (typeof(EngineEvent).IsAssignableFrom(t) || typeof(Intent).IsAssignableFrom(t))
                {
                    var p = t.GetProperty("type");
                    list.Add(new Member { name = "type", get = o => p.GetValue(o) });
                }
                list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                var members = list.ToArray();
                Members[t] = members;
                return members;
            }
        }

        public static string Stringify(object v)
        {
            var sb = new StringBuilder();
            Write(sb, v);
            return sb.ToString();
        }

        public static string Fnv1a(string s)
        {
            unchecked
            {
                uint h = 0x811c9dc5u;
                foreach (char c in s) { h ^= c; h *= 0x01000193u; }
                return h.ToString("x8", CultureInfo.InvariantCulture);
            }
        }

        public static string Hash(object v) => Fnv1a(Stringify(v));

        private static void Write(StringBuilder sb, object v)
        {
            switch (v)
            {
                case null: sb.Append("null"); return;
                case string s: Quote(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case double d: sb.Append(Str.Num(d)); return;
                case float f: sb.Append(Str.Num(f)); return;
                case int i: sb.Append(Str.Num(i)); return;
                case uint u: sb.Append(u.ToString(CultureInfo.InvariantCulture)); return;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); return;
                case byte by: sb.Append(Str.Num(by)); return;
                case CellKind k: Quote(sb, k.ToString().ToLowerInvariant()); return;
                case IDictionary map: WriteMap(sb, map); return;
                case IEnumerable list:
                {
                    sb.Append('[');
                    bool first = true;
                    foreach (var item in list)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        Write(sb, item);
                    }
                    sb.Append(']');
                    return;
                }
                default:
                {
                    sb.Append('{');
                    bool first = true;
                    foreach (var m in MembersOf(v.GetType()))
                    {
                        var x = m.get(v);
                        if (x == null) continue;
                        if (!first) sb.Append(',');
                        first = false;
                        Quote(sb, m.name);
                        sb.Append(':');
                        Write(sb, x);
                    }
                    sb.Append('}');
                    return;
                }
            }
        }

        private static void WriteMap(StringBuilder sb, IDictionary map)
        {
            // every map in the state is an SMap; sorting here keeps the promise for any other map too
            var keys = new List<string>();
            foreach (var k in map.Keys) keys.Add((string)k);
            keys.Sort(string.CompareOrdinal);
            sb.Append('{');
            bool first = true;
            foreach (var k in keys)
            {
                var x = map[k];
                if (x == null) continue;
                if (!first) sb.Append(',');
                first = false;
                Quote(sb, k);
                sb.Append(':');
                Write(sb, x);
            }
            sb.Append('}');
        }

        private static void Quote(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(c);
            }
            sb.Append('"');
        }
    }
}
