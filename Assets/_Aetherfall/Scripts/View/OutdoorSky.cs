// The open sky over the outdoor boards: a sun with its own angle and colour, the light that bounces about under it, and a
// colour grade, for full day on the roads and a golden evening in the villages. Indoors everything goes back to moonlight.
using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aetherfall.View
{
    public sealed class OutdoorSky : IDisposable
    {
        static readonly int FogFloorId = Shader.PropertyToID("_AetherFogFloor");

        readonly Volume volume;
        readonly VolumeProfile day, dusk;
        bool wanted = true;

        public OutdoorSky(Transform parent)
        {
            day = Grade("Wildlands day", 0.12f, 6, 8, 4);
            dusk = Grade("Golden dusk", 0.55f, 4, 6, 18);
            volume = new GameObject("Sky grade").AddComponent<Volume>();
            volume.transform.SetParent(parent, false);
            volume.isGlobal = true; volume.priority = 1; volume.enabled = false;
        }

        static VolumeProfile Grade(string name, float exposure, float contrast, float saturation, float warmth)
        {
            var p = ScriptableObject.CreateInstance<VolumeProfile>();
            p.name = name;
            var colour = p.Add<ColorAdjustments>();
            colour.postExposure.Override(exposure); colour.contrast.Override(contrast); colour.saturation.Override(saturation);
            p.Add<WhiteBalance>().temperature.Override(warmth);
            return p;
        }

        /// <summary>Whether effects are on at all; the grade only ever shows outdoors.</summary>
        public bool Effects { set { wanted = value; volume.enabled = value && volume.sharedProfile != null; } }

        /// <param name="theme">the dressing's: wildlands is day, village is evening, anything else is indoors</param>
        public void Set(string theme, Light sun)
        {
            var evening = theme == "village";
            var outdoors = evening || theme == "wildlands";
            volume.sharedProfile = !outdoors ? null : evening ? dusk : day;
            volume.enabled = wanted && outdoors;
            Shader.SetGlobalFloat(FogFloorId, !outdoors ? 0 : evening ? 0.68f : 0.62f);
            if (!outdoors)
            {
                sun.color = Coords.Hex(0x8ea6ff); sun.intensity = 0.8f; sun.transform.rotation = Quaternion.Euler(58, 38, 0);
                RenderSettings.ambientSkyColor = new Color(0.43f, 0.45f, 0.56f);
                RenderSettings.ambientEquatorColor = new Color(0.33f, 0.31f, 0.33f);
                RenderSettings.ambientGroundColor = new Color(0.19f, 0.15f, 0.13f);
                return;
            }
            sun.color = Coords.Hex(evening ? 0xffa04a : 0xfff1d8);
            sun.intensity = evening ? 2.3f : 1.7f;
            sun.transform.rotation = Quaternion.Euler(evening ? 34 : 48, evening ? -60 : -32, 0);
            RenderSettings.ambientSkyColor = evening ? new Color(0.62f, 0.55f, 0.74f) : new Color(0.62f, 0.72f, 0.88f);
            RenderSettings.ambientEquatorColor = evening ? new Color(0.74f, 0.52f, 0.42f) : new Color(0.55f, 0.56f, 0.5f);
            RenderSettings.ambientGroundColor = evening ? new Color(0.34f, 0.25f, 0.20f) : new Color(0.30f, 0.27f, 0.19f);
        }

        public void Dispose()
        {
            Shader.SetGlobalFloat(FogFloorId, 0);
            Kill.Object(day); Kill.Object(dusk);
        }
    }
}
