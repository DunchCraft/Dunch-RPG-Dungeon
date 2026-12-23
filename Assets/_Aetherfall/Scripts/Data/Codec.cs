// Reads back what Canon writes (engine states, intents, events), for snapshots, the wire and the save file. A field
// that was left out because it was empty comes back empty, so a state read back hashes the same as the one written.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Aetherfall.Engine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aetherfall.Data
{
    public static class Codec
    {
        const int MaxDepth = 48;

        static readonly Dictionary<string, Type> Intents = Named(typeof(In), typeof(Intent), o => ((Intent)o).type);
        static readonly Dictionary<string, Type> Events = Named(typeof(Ev), typeof(EngineEvent), o => ((EngineEvent)o).type);

        static Dictionary<string, Type> Named(Type holder, Type kind, Func<object, string> name)
        {
            var map = new Dictionary<string, Type>(StringComparer.Ordinal);
            foreach (var t in holder.GetNestedTypes().Where(t => kind.IsAssignableFrom(t) && !t.IsAbstract)) map[name(Activator.CreateInstance(t))] = t;
            return map;
        }

        public static string Write(object value) => Canon.Stringify(value);

        /// <summary>Parse text from outside: one value, no trailing data, a limit on nesting. Throws on anything else.</summary>
        public static JToken Parse(string json)
        {
            using var reader = new JsonTextReader(new StringReader(json)) { MaxDepth = MaxDepth, DateParseHandling = DateParseHandling.None };
            var token = JToken.ReadFrom(reader);
            if (reader.Read()) throw new FormatException("text after the JSON value");
            return token;
        }

        public static T Read<T>(string json) => (T)Value(Parse(json), typeof(T));
        public static T Read<T>(JToken token) => (T)Value(token, typeof(T));

        static FormatException Bad(Type type) => new FormatException("unexpected JSON for " + type.Name);

        static object Value(JToken t, Type type)
        {
            var empty = t == null || t.Type == JTokenType.Null;
            var inner = Nullable.GetUnderlyingType(type);
            if (empty)
            {
                if (inner != null || !type.IsValueType) return null;
                throw Bad(type);
            }
            type = inner ?? type;

            if (type == typeof(string)) return t.Type == JTokenType.String ? (string)t : throw Bad(type);
            if (type == typeof(bool)) return t.Type == JTokenType.Boolean ? (bool)t : throw Bad(type);
            if (type == typeof(double)) return (double)t;
            if (type == typeof(float)) return (float)t;
            if (type == typeof(int)) return (int)t;
            if (type == typeof(uint)) return (uint)t;
            if (type == typeof(long)) return (long)t;
            if (type == typeof(byte)) return (byte)t;
            if (type.IsEnum) return Enum.Parse(type, (string)t, true);

            if (type == typeof(Intent)) return Typed(t, type, Intents);
            if (type == typeof(EngineEvent)) return Typed(t, type, Events);

            if (type.IsArray)
            {
                var items = t as JArray ?? throw Bad(type);
                var element = type.GetElementType();
                var array = Array.CreateInstance(element, items.Count);
                for (var i = 0; i < items.Count; i++) array.SetValue(Value(items[i], element), i);
                return array;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                var items = t as JArray ?? throw Bad(type);
                var list = (IList)Activator.CreateInstance(type);
                var element = type.GetGenericArguments()[0];
                foreach (var item in items) list.Add(Value(item, element));
                return list;
            }
            if (typeof(IDictionary).IsAssignableFrom(type))
            {
                var obj = t as JObject ?? throw Bad(type);
                var map = (IDictionary)Activator.CreateInstance(type);
                var element = MapValue(type);
                foreach (var p in obj.Properties()) map[p.Name] = Value(p.Value, element);
                return map;
            }
            return Record(t as JObject ?? throw Bad(type), type);
        }

        static Type MapValue(Type type)
        {
            for (var t = type; t != null; t = t.BaseType)
                if (t.IsGenericType && t.GetGenericArguments().Length == 2) return t.GetGenericArguments()[1];
            throw Bad(type);
        }

        static object Typed(JToken t, Type kind, Dictionary<string, Type> known)
        {
            var obj = t as JObject ?? throw Bad(kind);
            var name = obj["type"]?.Type == JTokenType.String ? (string)obj["type"] : null;
            if (name == null || !known.TryGetValue(name, out var type)) throw Bad(kind);
            return Record(obj, type);
        }

        static object Record(JObject obj, Type type)
        {
            var target = Activator.CreateInstance(type);   // runs the field initialisers
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var token = obj[field.Name];
                if (token != null) field.SetValue(target, Value(token, field.FieldType));
                else if (!field.FieldType.IsValueType || Nullable.GetUnderlyingType(field.FieldType) != null) field.SetValue(target, null);
            }
            return target;
        }

        /// <summary>A number formatted the same way everywhere.</summary>
        public static string Num(double v) => v.ToString("R", CultureInfo.InvariantCulture);
    }
}
