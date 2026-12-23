using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Aetherfall.EditorTools
{
    /// <summary>Editor-side view of asset-catalog.json, which the Blender forge writes.</summary>
    [NoAutoStaticsCleanup]
    public sealed class ArtCatalog
    {
        public const string Root = "Assets/_Aetherfall";
        public const string ArtRoot = Root + "/Art";
        public const string FilePath = ArtRoot + "/asset-catalog.json";

        public Dictionary<string, JObject> grips = new Dictionary<string, JObject>();
        public SortedDictionary<string, Archetype> archetypes = new SortedDictionary<string, Archetype>(StringComparer.Ordinal);
        public SortedDictionary<string, Asset> assets = new SortedDictionary<string, Asset>(StringComparer.Ordinal);

        static ArtCatalog cached;
        static DateTime stamp;

        public static ArtCatalog Load()
        {
            var t = File.GetLastWriteTimeUtc(FilePath);
            if (cached != null && t == stamp) return cached;
            var c = JsonConvert.DeserializeObject<ArtCatalog>(File.ReadAllText(FilePath));
            foreach (var p in c.assets) p.Value.id = p.Key;
            foreach (var p in c.archetypes) p.Value.id = p.Key;
            cached = c; stamp = t;
            return c;
        }

        public Asset this[string id] => assets.TryGetValue(id, out var a) ? a : throw new KeyNotFoundException($"'{id}' is not in {FilePath}");

        /// <summary>Everything placed in the world, i.e. all but the animation clips and the shared texture sets.</summary>
        public IEnumerable<Asset> Models => assets.Values.Where(a => a.kind != "animation" && a.kind != "material");

        public sealed class Asset
        {
            [JsonIgnore] public string id;
            public string category, kind, fbx, path, rig, clip, grip, tier, rarity, weaponType, socket, archetype;
            public bool loop, doubleSided;
            public int fps = 30, frames;
            public Box bounds, floorCutout;
            public float[] sourcePivot;
            public string[] materials, tags;
            public Textures textures;
            public MeshInfo[] meshInfo;
            public Clip[] clips;
            public Dictionary<string, string> sockets, gear;
            [JsonProperty("meshes")] JToken Meshes { set => meshInfo = value is JArray a ? a.Select(m => m.Type == JTokenType.String ? new MeshInfo { name = (string)m } : m.ToObject<MeshInfo>()).ToArray() : null; }

            [JsonIgnore] public string Folder => path ?? fbx.Substring(0, fbx.LastIndexOf('/'));
            [JsonIgnore] public bool IsHumanoid => rig == "humanoid";
        }

        public sealed class Textures { public string albedo, normal, mask, emission; public bool alphaClip; public int size; }

        public sealed class MeshInfo
        {
            public string name, material, surface, stateOf;
            public float? emissionIntensity;
            public float alpha = 1, ior = 1.33f;
            public bool refraction, defaultHidden;
        }

        public sealed class Clip { public string name; public int frames, fps = 30; public bool loop; public Box bounds; }

        public sealed class Archetype
        {
            [JsonIgnore] public string id;
            public string asset, tint;
            public string[] hideMeshes;
            public Dictionary<string, string> gear;
            public float scale = 1;
        }

        public sealed class Box
        {
            public float[] min, max;
            public Bounds ToBounds() { var b = new Bounds(); b.SetMinMax(V3(min), V3(max)); return b; }
        }

        public static Vector3 V3(float[] v) => v == null ? Vector3.zero : new Vector3(v[0], v[1], v[2]);
    }
}
