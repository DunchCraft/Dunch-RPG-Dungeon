// The d20 on the table. The rules decide the number; the die tumbles and always comes to rest with that face tipped up
// toward the camera, numeral upright.
using UnityEngine;

namespace Aetherfall.View
{
    public sealed class DiceView
    {
        public const float Duration = 1.1f, Scale = 1.1f, ShowAfter = 4;

        readonly DieFace[] faces;
        readonly Transform die;
        Vector3 from, to, spinAxis, toward = Vector3.up;
        Quaternion rest = Quaternion.identity;
        float t = 1, shown, spins;

        public int Value { get; private set; } = 20;
        public bool Rolling => t < 1;
        public bool Visible => die != null && die.gameObject.activeSelf;
        public Transform Die => die;

        public DiceView(Transform parent, PrefabCatalog catalog, DieFace[] values)
        {
            faces = values;
            if (!catalog.TryGet("ui_tabletop_d20", out var entry)) return;
            var go = Object.Instantiate(entry.prefab, parent);
            go.name = "d20";
            die = go.transform;
            die.localScale = Vector3.one * Scale;
            go.SetActive(false);
        }

        public void Roll(int value, Vector3 start, Vector3 end, Transform view)
        {
            if (die == null || faces == null || faces.Length == 0) return;
            Value = Mathf.Clamp(value, 1, 20);
            from = start; to = end; t = 0; shown = 0;
            var back = -view.forward; back.y = 0;
            toward = (back.normalized * 0.55f + Vector3.up).normalized;
            foreach (var f in faces)
            {
                if (f.value != Value) continue;
                var up = Vector3.ProjectOnPlane(view.up, toward).normalized;
                rest = Quaternion.LookRotation(toward, up) * Quaternion.Inverse(Quaternion.LookRotation(f.normal, f.up));
            }
            spinAxis = new Vector3(Random.value - 0.5f, 0.3f, Random.value - 0.5f).normalized;
            spins = 3 + Random.value * 2;
            die.gameObject.SetActive(true);
            Pose();
        }

        /// <summary>The value on the face pointing most nearly at the viewer.</summary>
        public int TopFace()
        {
            var best = -2f;
            var value = 0;
            foreach (var f in faces)
            {
                var d = Vector3.Dot(die.rotation * f.normal.normalized, toward);
                if (d > best) { best = d; value = f.value; }
            }
            return value;
        }

        void Pose()
        {
            var e = 1 - Mathf.Pow(1 - t, 3);
            var p = Vector3.Lerp(from, to, e);
            p.y += 0.5f + Mathf.Abs(Mathf.Sin(t * Mathf.PI * 3)) * (1 - t) * 1.4f;
            die.SetPositionAndRotation(p, Quaternion.AngleAxis(spins * 360 * (1 - e), spinAxis) * rest);
        }

        public void Tick(float dt, float speed = 1)
        {
            if (die == null) return;
            if (t < 1) { t = Mathf.Min(1, t + dt * speed / Duration); Pose(); }
            else if (die.gameObject.activeSelf && (shown += dt) > ShowAfter) die.gameObject.SetActive(false);
        }
    }
}
