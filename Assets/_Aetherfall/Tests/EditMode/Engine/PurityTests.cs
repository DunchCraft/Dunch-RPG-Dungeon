using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Aetherfall.Data;
using Aetherfall.Engine;
using NUnit.Framework;

namespace Aetherfall.Tests.EditMode
{
    /// <summary>The reflection and source audit behind "noEngineReferences": nothing non-deterministic can reach the rules.</summary>
    public sealed class PurityTests
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        static IEnumerable<Type> Flatten(Type t)
        {
            yield return t;
            if (t.HasElementType) foreach (var x in Flatten(t.GetElementType())) yield return x;
            if (t.IsGenericType) foreach (var a in t.GetGenericArguments()) foreach (var x in Flatten(a)) yield return x;
        }

        [Test]
        public void NoTypeInTheRulesOrDataExposesAUnityType([Values(typeof(Store), typeof(RoomCatalog))] Type anchor)
        {
            var bad = new List<string>();
            foreach (var type in anchor.Assembly.GetTypes())
            {
                var used = new List<Type>();
                if (type.BaseType != null) used.Add(type.BaseType);
                used.AddRange(type.GetInterfaces());
                used.AddRange(type.GetFields(All).Select(f => f.FieldType));
                used.AddRange(type.GetProperties(All).Select(p => p.PropertyType));
                foreach (var m in type.GetMethods(All)) { used.Add(m.ReturnType); used.AddRange(m.GetParameters().Select(p => p.ParameterType)); }
                foreach (var u in used.SelectMany(Flatten))
                    if ((u.Namespace ?? "").StartsWith("Unity", StringComparison.Ordinal)) bad.Add(type.FullName + " -> " + u.FullName);
            }
            Assert.That(bad, Is.Empty);
        }

        [Test]
        public void SourcesNeverAskForUnityClocksOrUnseededDice([Values("Engine", "Data")] string assembly)
        {
            var forbidden = new Regex(@"UnityEngine|UnityEditor|MonoBehaviour|Time\.deltaTime|DateTime\.|System\.Random|new Random\(|Guid\.NewGuid|Environment\.TickCount|Stopwatch");
            var files = Directory.GetFiles("Assets/_Aetherfall/Scripts/" + assembly, "*.cs", SearchOption.AllDirectories);
            Assert.That(files, Is.Not.Empty);
            var hits = files.SelectMany(f => File.ReadAllLines(f).Select((line, i) => (f, line, i)))
                .Where(x => !x.line.TrimStart().StartsWith("//", StringComparison.Ordinal) && forbidden.IsMatch(x.line))
                .Select(x => Path.GetFileName(x.f) + ":" + (x.i + 1) + " " + x.line.Trim()).ToList();
            Assert.That(hits, Is.Empty);
        }

        /// <summary>Walks every table reachable from a busy state: each must iterate in key order, never in hash order.</summary>
        [Test]
        public void EveryTableInTheStateIteratesInKeyOrder()
        {
            var st = new Store(Encounters.BuildFloorEncounter(FloorBuilder.Build(5), new FloorOptions { level = 5, seed = 5, tier = "hard" }));
            st.Dispatch(new In.EnterTactical());
            var seen = new HashSet<object>();
            var bad = new List<string>();
            void Visit(object value, string path)
            {
                if (value == null || value is string || value.GetType().IsPrimitive || value.GetType().IsEnum) return;
                if (!value.GetType().IsValueType && !seen.Add(value)) return;
                var type = value.GetType();
                if (value is IDictionary && !(type.IsGenericType && type.GetGenericTypeDefinition() == typeof(SMap<>))) bad.Add(path + " is " + type.Name);
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>)) bad.Add(path + " is a HashSet");
                if (value is IDictionary map) { foreach (var k in map.Keys) Visit(map[k], path + "." + k); return; }
                if (value is IEnumerable list) { int i = 0; foreach (var item in list) Visit(item, path + "[" + i++ + "]"); return; }
                // GridState keeps a private memo of light and navigation; it is derived data, never hashed or replicated
                foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance)) Visit(f.GetValue(value), path + "." + f.Name);
            }
            Visit(st.state, "state");
            Assert.That(bad, Is.Empty);
        }

        [Test]
        public void TheOrderEntitiesAreAddedInDoesNotMatter()
        {
            var entities = new[] { TestKit.Hero("fighter", 1, 1), TestKit.Hero("rogue", 2, 1), TestKit.Skeleton("a", 8, 1, 6), TestKit.Skeleton("b", 9, 2, 6) };
            Store Run(IEnumerable<Entity> order)
            {
                var st = new Store(TestKit.Arena(TestKit.Open(14), order));
                st.Dispatch(new In.EnterTactical());
                for (int i = 0; i < 40 && st.state.mode == "tactical"; i++)
                {
                    var id = st.state.turn.active;
                    st.Dispatch(st.state.E(id).faction == "party" ? HeroBot.Next(st.state, id) : MonsterAi.Next(st.state, id));
                }
                return st;
            }
            Assert.That(Run(entities.Reverse()).Hash(), Is.EqualTo(Run(entities).Hash()));
        }
    }
}
