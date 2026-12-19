using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// U-01 (T3-3): procedural look per roster vehicle. Scales the "BodyShell" visual root from the active
    /// <see cref="VehicleSpec.ChassisHalfExtents"/> (relative to the RS-30T the meshes were authored for),
    /// scales the wheel visuals from <see cref="VehicleSpec.WheelRadiusMeters"/>, and recolors the body paint.
    /// Physics never reads these transforms: the chassis BoxCollider and wheel mounts come from the spec.
    /// [Prototype / Non-Final — WORLD-CONTENT DEFERRED] colours and proportions are placeholder art direction.
    /// </summary>
    public sealed class VehicleRosterVisualPreset : MonoBehaviour
    {
        // Dimensions the procedural RS-30T meshes in PrototypeTrackBootstrap were authored against.
        private static readonly Vector3 AuthoredHalfExtents = new Vector3(0.92f, 0.56f, 2.24f);
        private const float AuthoredWheelRadius = 0.335f;

        public VehicleSimulationBridge bridge;
        public Transform bodyShell;
        public Material bodyPaint;
        public Material hoodPaint;
        public Material doorPaint;

        private bool _subscribed;

        private void OnEnable() => TrySubscribe();

        private void Start()
        {
            TrySubscribe();
            ApplyActivePreset();
        }

        private void OnDisable()
        {
            if (_subscribed && bridge != null)
                bridge.OnVehicleSpecSwitched -= HandleSpecSwitched;
            _subscribed = false;
        }

        private void TrySubscribe()
        {
            if (_subscribed || bridge == null)
                return;
            bridge.OnVehicleSpecSwitched += HandleSpecSwitched;
            _subscribed = true;
        }

        private void HandleSpecSwitched(VehicleRosterEntry entry) => ApplyActivePreset();

        public void ApplyActivePreset()
        {
            if (bridge == null || bridge.Simulation == null)
                return;

            VehicleSpec spec = bridge.Simulation.Spec;
            Vec3 half = spec.ChassisHalfExtents;

            if (bodyShell != null)
            {
                bodyShell.localScale = new Vector3(
                    (float)half.X / AuthoredHalfExtents.x,
                    (float)half.Y / AuthoredHalfExtents.y,
                    (float)half.Z / AuthoredHalfExtents.z);
            }

            float wheelScale = (float)spec.WheelRadiusMeters / AuthoredWheelRadius;
            ScaleWheel(bridge.wheelFrontLeft, wheelScale);
            ScaleWheel(bridge.wheelFrontRight, wheelScale);
            ScaleWheel(bridge.wheelRearLeft, wheelScale);
            ScaleWheel(bridge.wheelRearRight, wheelScale);

            Color paint = ResolvePaint(bridge.ActiveRosterSpecId);
            SetColor(bodyPaint, paint);
            SetColor(hoodPaint, paint * 0.88f);
            SetColor(doorPaint, paint * 0.93f);
        }

        /// <summary>[Prototype / Non-Final — WORLD-CONTENT DEFERRED]</summary>
        public static Color ResolvePaint(string specId)
        {
            switch (specId)
            {
                case "proto_compact_fwd_16": return new Color(0.86f, 0.62f, 0.12f); // C-16: mustard hatch
                case "proto_heavy_awd_45": return new Color(0.20f, 0.24f, 0.20f);   // H-45: olive heist heavy
                case "proto_track_gt_rwd_50": return new Color(0.78f, 0.10f, 0.12f); // GT-50: track red
                default: return new Color(0.10f, 0.36f, 0.82f);                     // RS-30T: original blue
            }
        }

        private static void ScaleWheel(Transform wheel, float scale)
        {
            if (wheel != null)
                wheel.localScale = new Vector3(1f, scale, scale);
        }

        private static void SetColor(Material mat, Color c)
        {
            if (mat == null)
                return;
            c.a = 1f;
            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", c);
            if (mat.HasProperty("_Color"))
                mat.SetColor("_Color", c);
        }
    }
}
