using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aetherfall.View
{
    public enum AssetKind { Static, Prop, Character, Creature, Archetype, Weapon, Headwear, Ui, Fx }

    public enum Hand { Right, Left }

    [Serializable]
    public sealed class PrefabEntry
    {
        public string id;
        public AssetKind kind;
        public GameObject prefab;
        /// <summary>Rest-pose bounds in metres, around the prefab's own origin.</summary>
        public Bounds bounds;
        /// <summary>Where the artist's original origin sits, for layouts written against the source packs.</summary>
        public Vector3 sourcePivot;
        public string grip, tier, rarity, weaponType;
        public string[] tags;
    }

    [Serializable]
    public struct GripPose
    {
        public Hand hand;
        public string grip;
        public Quaternion rotation;
    }

    /// <summary>Every buildable thing by id. Written by AetherfallAssetBuilder; read-only at runtime.</summary>
    public sealed class PrefabCatalog : ScriptableObject
    {
        [SerializeField] List<PrefabEntry> entries = new List<PrefabEntry>();
        [SerializeField] List<GripPose> grips = new List<GripPose>();
        [SerializeField] Quaternion headRotation = Quaternion.identity;

        Dictionary<string, PrefabEntry> byId;

        public IReadOnlyList<PrefabEntry> Entries => entries;
        public IReadOnlyList<GripPose> Grips => grips;
        /// <summary>Turns headwear upright under the head joint.</summary>
        public Quaternion HeadRotation => headRotation;

        public bool TryGet(string id, out PrefabEntry entry)
        {
            if (byId == null)
            {
                byId = new Dictionary<string, PrefabEntry>(entries.Count, StringComparer.Ordinal);
                foreach (var e in entries) byId[e.id] = e;
            }
            return byId.TryGetValue(id, out entry);
        }

        public PrefabEntry Get(string id) => TryGet(id, out var e) ? e : throw new KeyNotFoundException($"No prefab '{id}' in {name}");

        public Quaternion Grip(Hand hand, string grip)
        {
            foreach (var g in grips) if (g.hand == hand && g.grip == grip) return g.rotation;
            return Quaternion.identity;
        }

        public void Fill(List<PrefabEntry> newEntries, List<GripPose> newGrips, Quaternion head)
        {
            entries = newEntries; grips = newGrips; headRotation = head; byId = null;
        }

        void OnEnable() => byId = null;
    }
}
