using Blacktop.Core.Physics;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// Circular Ring Circuit Mission Tracker & Autopilot (toggled via F3 or Unity CLI).
    /// Tracks full 360-deg clockwise lap completion, Condition 1 (>=160 km/h),
    /// Condition 2 (outer wall collision), and Jump Ramp airtime for both manual and autopilot runs.
    /// </summary>
    public sealed class PrototypeTrackAutopilot : MonoBehaviour
    {
        public VehicleSimulationBridge bridge;
        public TelemetryDebugHudAndExporter hudExporter;
        public bool autopilotEnabled = false;
        public KeyCode toggleKey = KeyCode.F3;

        public float CumulativeLapAngleDeg { get; private set; }
        public float LapProgressPercent => Mathf.Clamp01(CumulativeLapAngleDeg / 360f) * 100f;
        public double PeakSpeedKph { get; private set; }
        public int WallImpactCount { get; private set; }
        public double PeakWallImpactImpulse { get; private set; }
        public float TotalAirborneSeconds { get; private set; }

        public bool Condition1TopSpeedMet => PeakSpeedKph >= 160.0;
        public bool Condition2WallHitMet => WallImpactCount >= 1;
        public bool JumpAchieved => TotalAirborneSeconds >= 0.15f;
        public bool LapCompleted => CumulativeLapAngleDeg >= 360f;
        public bool MissionComplete => LapCompleted && Condition1TopSpeedMet && Condition2WallHitMet && JumpAchieved;

        private bool _wasEnabled;
        private bool _angleInitialized;
        private float _prevThetaDeg;
        private float _wallCooldown;
        private bool _exportedOnFinish;
        private VehicleSimulationBridge _subscribedBridge;

        private void Awake()
        {
            if (hudExporter == null)
                hudExporter = GetComponent<TelemetryDebugHudAndExporter>();
        }

        private void OnEnable()
        {
            TrySubscribe();
        }

        private void OnDisable()
        {
            if (_subscribedBridge != null)
            {
                _subscribedBridge.OnVehicleReset -= ResetMissionMetrics;
                _subscribedBridge = null;
            }
            if (bridge != null)
                bridge.ClearExternalDriverOverride();
            _wasEnabled = false;
        }

        private void TrySubscribe()
        {
            if (bridge != null && _subscribedBridge != bridge)
            {
                if (_subscribedBridge != null)
                    _subscribedBridge.OnVehicleReset -= ResetMissionMetrics;
                bridge.OnVehicleReset += ResetMissionMetrics;
                _subscribedBridge = bridge;
            }
        }

        public void ResetMissionMetrics()
        {
            CumulativeLapAngleDeg = 0f;
            PeakSpeedKph = 0.0;
            WallImpactCount = 0;
            PeakWallImpactImpulse = 0.0;
            TotalAirborneSeconds = 0f;
            _angleInitialized = false;
            _wallCooldown = 0f;
            _exportedOnFinish = false;
        }

        private void Update()
        {
            TrySubscribe();
            if (hudExporter == null)
                hudExporter = GetComponent<TelemetryDebugHudAndExporter>();

            if (Input.GetKeyDown(toggleKey))
                autopilotEnabled = !autopilotEnabled;

            if (bridge == null || bridge.Simulation == null)
                return;

            float dt = Time.deltaTime;
            VehiclePhysicalState s = bridge.Simulation.CurrentState;
            UpdateMissionMetrics(in s, dt);

            if (!autopilotEnabled)
            {
                if (_wasEnabled)
                {
                    bridge.ClearExternalDriverOverride();
                    _wasEnabled = false;
                }
                return;
            }

            _wasEnabled = true;

            if (MissionComplete)
            {
                if (!_exportedOnFinish && hudExporter != null)
                {
                    _exportedOnFinish = true;
                    hudExporter.ExportCurrentTelemetry();
                }

                bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride
                {
                    Active = true,
                    Throttle = 0f,
                    Brake = s.SpeedKph > 4.0 ? 0.65f : 0f,
                    Steer = 0f,
                    Handbrake = 0f,
                    Nitrous = false
                });
                return;
            }

            DriveCircularMissionAutopilot(in s);
        }

        private void UpdateMissionMetrics(in VehiclePhysicalState s, float dt)
        {
            if (s.SpeedKph > PeakSpeedKph)
                PeakSpeedKph = s.SpeedKph;

            if (s.IsAirborne)
                TotalAirborneSeconds += dt;

            _wallCooldown = Mathf.Max(0f, _wallCooldown - dt);
            if (s.LastCollisionImpulseNewtonSec > 1500.0)
            {
                if (s.LastCollisionImpulseNewtonSec > PeakWallImpactImpulse)
                    PeakWallImpactImpulse = s.LastCollisionImpulseNewtonSec;

                if (_wallCooldown <= 0f)
                {
                    WallImpactCount++;
                    _wallCooldown = 0.45f;
                }
            }

            float thetaDeg = ComputeClockwiseAngleDeg((float)s.Position.X, (float)s.Position.Z);
            if (!_angleInitialized)
            {
                _prevThetaDeg = thetaDeg;
                _angleInitialized = true;
                return;
            }

            float delta = Mathf.DeltaAngle(_prevThetaDeg, thetaDeg);
            CumulativeLapAngleDeg = Mathf.Max(0f, CumulativeLapAngleDeg + delta);
            _prevThetaDeg = thetaDeg;
        }

        private void DriveCircularMissionAutopilot(in VehiclePhysicalState s)
        {
            Vector3 pos = new Vector3((float)s.Position.X, 0f, (float)s.Position.Z);
            Vector3 fwd = new Vector3((float)s.Orientation.Forward.X, 0f, (float)s.Orientation.Forward.Z).normalized;
            if (fwd.sqrMagnitude < 1e-4f)
                fwd = Vector3.forward;

            float thetaDeg = ComputeClockwiseAngleDeg(pos.x, pos.z);
            float speedKph = (float)s.SpeedKph;

            // Default centerline follow
            float targetRadius = PrototypeTrackBootstrap.RingRadiusMeters;
            float lookAheadDeg = 12f;
            float targetSpeedKph = 188f;
            bool allowNitrous = false;

            if (CumulativeLapAngleDeg < 125f)
            {
                // Phase A1: High-speed sprint to exceed >= 160 km/h before the 150-deg jump ramp
                targetRadius = PrototypeTrackBootstrap.RingRadiusMeters;
                targetSpeedKph = 195f;
                allowNitrous = speedKph > 55f && !Condition1TopSpeedMet;
            }
            else if (CumulativeLapAngleDeg < 185f)
            {
                // Phase A2: Line up cleanly with jump ramp at R = 206m (150 deg) and land back on track
                targetRadius = PrototypeTrackBootstrap.RingRadiusMeters - 4.0f;
                targetSpeedKph = 172f;
                allowNitrous = false;
            }
            else if (!Condition2WallHitMet && CumulativeLapAngleDeg < 330f)
            {
                // Phase B: Controlled shallow grazing contact with outer safety wall (R = 225m)
                targetRadius = PrototypeTrackBootstrap.OuterWallRadiusMeters + 1.0f;
                lookAheadDeg = 15f;
                targetSpeedKph = 96f;
            }
            else
            {
                // Phase C: Re-center and complete the 360-deg lap cleanly across Start/Finish
                targetRadius = PrototypeTrackBootstrap.RingRadiusMeters;
                targetSpeedKph = 145f;
            }

            float targetRad = (thetaDeg + lookAheadDeg) * Mathf.Deg2Rad;
            Vector3 targetPos = new Vector3(-Mathf.Cos(targetRad), 0f, Mathf.Sin(targetRad)) * targetRadius;
            Vector3 dir = (targetPos - pos).normalized;

            float signedAngleDeg = Vector3.SignedAngle(fwd, dir, Vector3.up);
            float steer = s.IsAirborne ? 0f : Mathf.Clamp(signedAngleDeg / 26f, -1f, 1f);

            float speedErr = targetSpeedKph - speedKph;
            float throttle = 0f;
            float brake = 0f;
            if (speedErr > 4f)
                throttle = Mathf.Clamp01(speedErr / 18f);
            else if (speedErr < -6f)
                brake = Mathf.Clamp01((-speedErr - 6f) / 26f);
            else
                throttle = 0.25f;

            if (s.IsAirborne)
            {
                throttle = 0.2f;
                brake = 0f;
            }

            bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride
            {
                Active = true,
                Throttle = throttle,
                Brake = brake,
                Steer = steer,
                Handbrake = 0f,
                Nitrous = allowNitrous && throttle > 0.8f
            });
        }

        private static float ComputeClockwiseAngleDeg(float x, float z)
        {
            // x = -R * cos(theta), z = R * sin(theta) -> atan2(z, -x) in [0, 360)
            float deg = Mathf.Atan2(z, -x) * Mathf.Rad2Deg;
            if (deg < 0f) deg += 360f;
            return deg;
        }
    }
}
