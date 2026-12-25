using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aetherfall.View
{
    /// <summary>Which way a die's model faces when it shows one value.</summary>
    [Serializable]
    public struct DieFace
    {
        public int value;
        /// <summary>Outward direction of the face, and the direction its numeral reads upwards, both in model space.</summary>
        public Vector3 normal, up;
    }

    /// <summary>Everything the tabletop needs from the project, gathered so a build carries it. Written by TabletopBuilder.</summary>
    public sealed class TabletopAssets : ScriptableObject
    {
        public PrefabCatalog catalog;
        public Shader overlay, rim, fog, terrain;
        public DieFace[] d20;
        public AudioOverrideCatalog audio;
        /// <summary>What metal reflects, and the post-processing of the board.</summary>
        public Cubemap reflection;
        public VolumeProfile post;
    }
}
