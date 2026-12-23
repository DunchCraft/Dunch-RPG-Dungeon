using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aetherfall.View
{
    /// <summary>
    /// Recorded sounds that replace synthesized ones. Add an entry whose id matches a <see cref="SoundId"/> name (dice_roll,
    /// door_open, ...) or a bed (amb_tavern, amb_dungeon, amb_combat); every id left out keeps its synthesized recipe.
    /// </summary>
    [CreateAssetMenu(menuName = "Aetherfall/Audio Override Catalog")]
    public sealed class AudioOverrideCatalog : ScriptableObject
    {
        [Serializable]
        public struct Entry { public string id; public AudioClip clip; }

        [SerializeField] List<Entry> entries = new List<Entry>();

        public AudioClip Find(string id)
        {
            foreach (var e in entries) if (e.id == id) return e.clip;
            return null;
        }
    }
}
