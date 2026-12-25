// Perspective tabletop camera: hold Q/E or right-drag to orbit freely, wheel to zoom (closer looks lower, further looks
// steeper), left-drag or WASD/arrows to pan. Span / Zoom is the height of world visible at the target.
using UnityEngine;

namespace Aetherfall.View
{
    [RequireComponent(typeof(Camera))]
    public sealed class TacticalCameraRig : MonoBehaviour
    {
        public const float Fov = 38;
        public const float PitchMin = 24 * Mathf.Deg2Rad, PitchMax = 56 * Mathf.Deg2Rad;
        public const float OrbitSpeed = 2, ZoomHome = 0.97f, ZoomMin = 0.6f, ZoomMax = 3.5f;
        /// <summary>The old isometric angle; the default at the usual room zoom.</summary>
        public static readonly float DefaultPitch = Mathf.Atan(1 / Mathf.Sqrt(2));

        public static float PitchForZoom(float zoom, float basePitch) => Mathf.Clamp(basePitch - 0.11f * Mathf.Log(zoom / ZoomHome, 2), PitchMin, PitchMax);

        public Vector3 Target;
        /// <summary>Radians. The camera stands at (sin yaw, -cos yaw) from the target on the ground.</summary>
        public float Yaw = Mathf.PI / 4;
        public float Zoom = 1, Span = 30;
        public float PitchBase { get; private set; } = DefaultPitch;
        public float Pitch { get; private set; } = DefaultPitch;
        public Rect Bounds = new Rect(-100, -100, 200, 200);
        /// <summary>-1, 0 or +1: Q and E held.</summary>
        public float Turn;
        /// <summary>WASD or the arrows: x right, y away from the camera.</summary>
        public Vector2 Pan;
        public bool UseInsets = true;
        /// <summary>Screen pixels the HUD covers on each side; the board centres in what is left.</summary>
        public float InsetLeft, InsetRight = 260, InsetBottom = 90;
        public System.Func<float, float, float> GroundAt;
        public delegate bool Raycaster(Ray ray, out Vector3 hit);
        public Raycaster RaycastFloor;

        float Ground(float x, float z) => GroundAt != null ? GroundAt(x, z) : 0f;

        Camera cam;
        float yawVelocity, yawLeft;
        Vector3? goal;

        public Camera Camera => cam != null ? cam : cam = GetComponent<Camera>();
        /// <summary>Horizontal unit vector from the target toward the camera.</summary>
        public Vector3 ToCamera => new Vector3(Mathf.Sin(Yaw), 0, -Mathf.Cos(Yaw));
        Vector3 Right => new Vector3(Mathf.Cos(Yaw), 0, Mathf.Sin(Yaw));
        Vector3 Forward => new Vector3(-Mathf.Sin(Yaw), 0, Mathf.Cos(Yaw));
        public float Distance => Span / Zoom / 2 / Mathf.Tan(Fov * Mathf.Deg2Rad / 2);

        void Awake()
        {
            var c = Camera;
            c.fieldOfView = Fov; c.nearClipPlane = 0.5f; c.farClipPlane = 400;
        }

        /// <summary>Right- or middle-drag, in pixels (x right, y down).</summary>
        public void Orbit(float dx, float dy)
        {
            yawLeft = 0;
            Yaw -= dx * 0.006f;
            var off = PitchForZoom(Zoom, 0.7f) - 0.7f;       // drag from what is on screen, so the ends of the range have no dead travel
            Pitch = Mathf.Clamp(Pitch + dy * 0.004f, PitchMin, PitchMax);
            PitchBase = Pitch - off;
            Place();
        }

        public void ZoomBy(float factor) => Zoom = Mathf.Clamp(Zoom * factor, ZoomMin, ZoomMax);

        /// <summary>One eighth of a turn, eased.</summary>
        public void Rotate(int direction) => yawLeft += direction * Mathf.PI / 4;

        public void Focus(Vector3 point) => goal = new Vector3(point.x, Ground(point.x, point.z), point.z);

        public void Look(Vector3 point)
        {
            Target = new Vector3(point.x, Ground(point.x, point.z), point.z);
            goal = null;
            Clamp();
            Target.y = Ground(Target.x, Target.z);
            Place();
        }

        /// <summary>Left-drag, in pixels (x right, y down).</summary>
        public void PanPixels(float dx, float dy)
        {
            var k = Span / Zoom / Mathf.Max(1, Camera.pixelHeight);
            Target += Right * (-dx * k) + Forward * (dy * k / Mathf.Sin(Pitch));
            goal = null;
            Clamp();
            Target.y = Mathf.Lerp(Target.y, Ground(Target.x, Target.z), 0.35f);
        }

        void Clamp()
        {
            Target.x = Mathf.Clamp(Target.x, Bounds.xMin, Bounds.xMax);
            Target.z = Mathf.Clamp(Target.z, Bounds.yMin, Bounds.yMax);
        }

        public void Tick(float dt)
        {
            yawVelocity += (Turn * OrbitSpeed - yawVelocity) * Mathf.Min(1, dt * 14);
            if (Turn == 0 && Mathf.Abs(yawVelocity) < 0.01f) yawVelocity = 0;
            var part = Mathf.Abs(yawLeft) < 1e-3f ? yawLeft : yawLeft * Mathf.Min(1, dt * 8);
            yawLeft -= part;
            Yaw += yawVelocity * dt + part;
            Pitch += (PitchForZoom(Zoom, PitchBase) - Pitch) * Mathf.Min(1, dt * 7);
            var speed = 14 * dt / Zoom;
            if (Pan != Vector2.zero)
            {
                Target += Right * (Pan.x * speed) + Forward * (Pan.y * speed);
                goal = null;
                Clamp();
            }
            if (goal != null)
            {
                Target = Vector3.Lerp(Target, goal.Value, Mathf.Min(1, dt * 5));
                if (Vector3.Distance(Target, goal.Value) < 0.01f) goal = null;
                Clamp();
            }
            else if (GroundAt != null) Target.y = Mathf.Lerp(Target.y, Ground(Target.x, Target.z), Mathf.Min(1, dt * 10));
            Place();
        }

        /// <summary>Pixels the target is drawn away from the middle of the screen (x right, y down), clear of the HUD.</summary>
        public Vector2 Shift => UseInsets
            ? new Vector2((InsetLeft - InsetRight) / 2, -Mathf.Min(Camera.pixelHeight * 0.175f, InsetBottom / 2))
            : Vector2.zero;

        public void Place()
        {
            var d = Distance;
            var flat = Mathf.Cos(Pitch) * d;
            var position = Target + ToCamera * flat + Vector3.up * (Mathf.Sin(Pitch) * d);
            transform.SetPositionAndRotation(position, Quaternion.LookRotation(Target - position));
            var c = Camera;
            var shift = Shift;
            var m = Matrix4x4.Perspective(Fov, c.aspect, c.nearClipPlane, c.farClipPlane);
            m.m02 = -2 * shift.x / Mathf.Max(1, c.pixelWidth);
            m.m12 = 2 * shift.y / Mathf.Max(1, c.pixelHeight);
            c.projectionMatrix = m;
        }

        /// <summary>Where the pointer meets the floor.</summary>
        public bool Floor(Vector2 screen, out Vector3 point)
        {
            var ray = Camera.ScreenPointToRay(screen);
            if (RaycastFloor != null) return RaycastFloor(ray, out point);
            point = default;
            if (ray.direction.y >= -1e-4f) return false;
            point = ray.GetPoint(-ray.origin.y / ray.direction.y);
            return true;
        }
    }
}
