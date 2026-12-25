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
            public string quotedPrefix;
            public Func<object, object> get;
        }

        private static readonly string[] CellKindQuoted = { "\"floor\"", "\"void\"", "\"chasm\"", "\"water\"", "\"difficult\"" };

        private static string QuotedCellKind(CellKind k)
        {
            int idx = (int)k;
            return (uint)idx < (uint)CellKindQuoted.Length ? CellKindQuoted[idx] : "\"" + k.ToString().ToLowerInvariant() + "\"";
        }

        private static bool IsSortedOrdinalMap(IDictionary map)
        {
            var t = map.GetType();
            return t.IsGenericType && t.GetGenericTypeDefinition() == typeof(SMap<>);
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
                    var sb = new StringBuilder(field.Name.Length + 3);
                    Quote(sb, field.Name);
                    sb.Append(':');
                    list.Add(new Member { name = field.Name, quotedPrefix = sb.ToString(), get = field.GetValue });
                }
                if (typeof(EngineEvent).IsAssignableFrom(t) || typeof(Intent).IsAssignableFrom(t))
                {
                    var p = t.GetProperty("type");
                    list.Add(new Member { name = "type", quotedPrefix = "\"type\":", get = o => p.GetValue(o) });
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

        public static string Hash(object v)
        {
            unchecked
            {
                uint h = 0x811c9dc5u;
                HashValue(ref h, v);
                return h.ToString("x8", CultureInfo.InvariantCulture);
            }
        }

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
                case CellKind k: sb.Append(QuotedCellKind(k)); return;
                case CellKind[] cells:
                {
                    sb.Append('[');
                    for (int i = 0; i < cells.Length; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append(QuotedCellKind(cells[i]));
                    }
                    sb.Append(']');
                    return;
                }
                case int[] ints:
                {
                    sb.Append('[');
                    for (int i = 0; i < ints.Length; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append(Str.Num(ints[i]));
                    }
                    sb.Append(']');
                    return;
                }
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
                        sb.Append(m.quotedPrefix);
                        Write(sb, x);
                    }
                    sb.Append('}');
                    return;
                }
            }
        }

        private static void WriteMap(StringBuilder sb, IDictionary map)
        {
            sb.Append('{');
            bool first = true;
            if (IsSortedOrdinalMap(map))
            {
                var en = map.GetEnumerator();
                while (en.MoveNext())
                {
                    var x = en.Value;
                    if (x == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    Quote(sb, (string)en.Key);
                    sb.Append(':');
                    Write(sb, x);
                }
            }
            else
            {
                var keys = new List<string>(map.Count);
                foreach (var k in map.Keys) keys.Add((string)k);
                keys.Sort(string.CompareOrdinal);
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

        private static void HashChar(ref uint h, char c)
        {
            unchecked { h ^= c; h *= 0x01000193u; }
        }

        private static void HashRaw(ref uint h, string s)
        {
            unchecked
            {
                for (int i = 0; i < s.Length; i++) { h ^= s[i]; h *= 0x01000193u; }
            }
        }

        private static void HashLong(ref uint h, long val)
        {
            unchecked
            {
                if (val == 0) { h ^= '0'; h *= 0x01000193u; return; }
                ulong u;
                if (val < 0)
                {
                    h ^= '-'; h *= 0x01000193u;
                    u = (ulong)(-(val + 1)) + 1UL;
                }
                else u = (ulong)val;
                HashUlong(ref h, u);
            }
        }

        private static void HashUlong(ref uint h, ulong u)
        {
            unchecked
            {
                if (u < 10UL) { h ^= (uint)('0' + u); h *= 0x01000193u; return; }
                ulong div = 1UL;
                while (u / div >= 10UL) div *= 10UL;
                while (div > 0UL)
                {
                    ulong digit = u / div;
                    h ^= (uint)('0' + digit);
                    h *= 0x01000193u;
                    u -= digit * div;
                    div /= 10UL;
                }
            }
        }

        private static void HashQuoted(ref uint h, string s)
        {
            HashChar(ref h, '"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' || c == '\\') { HashChar(ref h, '\\'); HashChar(ref h, c); }
                else if (c == '\n') { HashChar(ref h, '\\'); HashChar(ref h, 'n'); }
                else if (c == '\r') { HashChar(ref h, '\\'); HashChar(ref h, 'r'); }
                else if (c == '\t') { HashChar(ref h, '\\'); HashChar(ref h, 't'); }
                else if (c < 0x20)
                {
                    HashChar(ref h, '\\'); HashChar(ref h, 'u');
                    HashRaw(ref h, ((int)c).ToString("x4", CultureInfo.InvariantCulture));
                }
                else HashChar(ref h, c);
            }
            HashChar(ref h, '"');
        }

        private static void HashValue(ref uint h, object v)
        {
            switch (v)
            {
                case null: HashRaw(ref h, "null"); return;
                case string s: HashQuoted(ref h, s); return;
                case bool b: HashRaw(ref h, b ? "true" : "false"); return;
                case double d: HashRaw(ref h, Str.Num(d)); return;
                case float f: HashRaw(ref h, Str.Num(f)); return;
                case int i: HashLong(ref h, i); return;
                case uint u: HashUlong(ref h, u); return;
                case long l: HashLong(ref h, l); return;
                case byte by: HashUlong(ref h, by); return;
                case CellKind k: HashRaw(ref h, QuotedCellKind(k)); return;
                case CellKind[] cells:
                {
                    HashChar(ref h, '[');
                    for (int i = 0; i < cells.Length; i++)
                    {
                        if (i > 0) HashChar(ref h, ',');
                        HashRaw(ref h, QuotedCellKind(cells[i]));
                    }
                    HashChar(ref h, ']');
                    return;
                }
                case int[] ints:
                {
                    HashChar(ref h, '[');
                    for (int i = 0; i < ints.Length; i++)
                    {
                        if (i > 0) HashChar(ref h, ',');
                        HashLong(ref h, ints[i]);
                    }
                    HashChar(ref h, ']');
                    return;
                }
                case IDictionary map: HashMap(ref h, map); return;
                case IEnumerable list:
                {
                    HashChar(ref h, '[');
                    bool first = true;
                    foreach (var item in list)
                    {
                        if (!first) HashChar(ref h, ',');
                        first = false;
                        HashValue(ref h, item);
                    }
                    HashChar(ref h, ']');
                    return;
                }
                default:
                {
                    HashChar(ref h, '{');
                    bool first = true;
                    foreach (var m in MembersOf(v.GetType()))
                    {
                        var x = m.get(v);
                        if (x == null) continue;
                        if (!first) HashChar(ref h, ',');
                        first = false;
                        HashRaw(ref h, m.quotedPrefix);
                        HashValue(ref h, x);
                    }
                    HashChar(ref h, '}');
                    return;
                }
            }
        }

        private static void HashMap(ref uint h, IDictionary map)
        {
            HashChar(ref h, '{');
            bool first = true;
            if (IsSortedOrdinalMap(map))
            {
                var en = map.GetEnumerator();
                while (en.MoveNext())
                {
                    var x = en.Value;
                    if (x == null) continue;
                    if (!first) HashChar(ref h, ',');
                    first = false;
                    HashQuoted(ref h, (string)en.Key);
                    HashChar(ref h, ':');
                    HashValue(ref h, x);
                }
            }
            else
            {
                var keys = new List<string>(map.Count);
                foreach (var k in map.Keys) keys.Add((string)k);
                keys.Sort(string.CompareOrdinal);
                foreach (var k in keys)
                {
                    var x = map[k];
                    if (x == null) continue;
                    if (!first) HashChar(ref h, ',');
                    first = false;
                    HashQuoted(ref h, k);
                    HashChar(ref h, ':');
                    HashValue(ref h, x);
                }
            }
            HashChar(ref h, '}');
        }
    }
}
