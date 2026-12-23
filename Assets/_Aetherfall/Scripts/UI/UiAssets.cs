// Everything the HUD draws, gathered into one asset so a build carries it. Written by AetherfallUiAssetBuilder.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Aetherfall.UI
{
    [Serializable]
    public struct NamedSprite
    {
        /// <summary>group/name: frame, sprite, icon, portrait or slot</summary>
        public string key;
        public Sprite sprite;
    }

    public sealed class UiAssets : ScriptableObject
    {
        public PanelSettings panel;
        public VisualTreeAsset root;
        public StyleSheet kit, styles;
        public List<NamedSprite> sprites = new List<NamedSprite>();

        Dictionary<string, Sprite> byKey;

        public Sprite Find(string key)
        {
            if (byKey == null || byKey.Count != sprites.Count)
            {
                byKey = new Dictionary<string, Sprite>(sprites.Count, StringComparer.Ordinal);
                foreach (var s in sprites) byKey[s.key] = s.sprite;
            }
            return byKey.TryGetValue(key, out var found) ? found : null;
        }

        public Sprite Frame(string name) => Find("frame/" + name);
        public Sprite Art(string name) => Find("sprite/" + name);
        /// <summary>A painted ability or item, or a line glyph; a plain dot of info when the name has neither.</summary>
        public Sprite Icon(string name) => Find("icon/" + name) ?? Find("icon/info");
        public bool Painted(string name) => Find("painted/" + name) != null;
        public Sprite Portrait(string name) => Find("portrait/" + name);
    }
}
