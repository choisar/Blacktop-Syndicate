using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.Telemetry;
using Blacktop.Unity.Adapters;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// Presentation bridge stepping pure C# VehicleSimulation on a fixed 120 Hz accumulator
    /// and interpolating visual chassis/wheel poses every render frame (ARCH-01 / PHYS-01).
    /// </summary>
    public sealed class VehicleSimulationBridge : MonoBehaviour
    {
        private const double FixedStepSeconds = VehicleSimulation.DefaultFixedDeltaTime; // 1 / 120 s
        private const int MaxSubstepsPerFrame = 12;

        [Header("Visual Rig Transforms")]
        public Transform chassisVisualRoot;
        public Transform wheelFrontLeft;
        public Transform wheelFrontRight;
        public Transform wheelRearLeft;
        public Transform wheelRearRight;
        public Renderer brakeLightRenderer;

        [Header("Spawn Pose")]
        public Vector3 spawnPosition = new Vector3(0f, 0.62f, -180f);
        public Vector3 spawnEulerDegrees = Vector3.zero;

        [Header("Session Defaults")]
        public bool startInStreetActionProfile = true;
        public bool autoShiftAssist = true;
        public bool requestElectronicAssists = true;

        private UnityWorldCollisionQueryAdapter _worldQuery;
        private PhysicsProfile _competitiveProfile;
        private PhysicsProfile _streetActionProfile;
        private VehicleSimulation _simulation;
        private TelemetryRecorder _telemetryRecorder;

        private VehicleVisualSnapshot _prevSnapshot;
        private VehicleVisualSnapshot _currSnapshot;
        private double _accumulatorSeconds;

        private float _smoothedSteer;
        private float _smoothedThrottle;
        private float _smoothedBrake;
        private int _pendingShiftDelta;

        public VehicleSimulation Simulation => _simulation;
        public TelemetryRecorder TelemetryRecorder => _telemetryRecorder;
        public bool IsStreetActionActive =>
            _simulation != null && _simulation.ActiveProfile.ProfileId == PhysicsProfilePresets.StreetActionId;

        public void Initialize(UnityWorldCollisionQueryAdapter worldQuery)
        {
            _worldQuery = worldQuery;
            _competitiveProfile = PhysicsProfilePresets.CreatePrototypeCompetitive();
            _streetActionProfile = PhysicsProfilePresets.CreatePrototypeStreetAction();

            VehicleSpec spec = PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec();
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();

            PhysicsProfile initialProfile = startInStreetActionProfile ? _streetActionProfile : _competitiveProfile;
            SessionCapabilityFlags initialFlags = startInStreetActionProfile
                ? SessionCapabilityFlags.OpenWorldAndHeistDirection
                : SessionCapabilityFlags.OfficialRaceDirection;

            _simulation = new VehicleSimulation(
                spec,
                setup,
                initialProfile,
                initialFlags,
                _worldQuery,
                spawnPosition.ToCore(),
                Quaternion.Euler(spawnEulerDegrees).ToCore());

            _telemetryRecorder = new TelemetryRecorder(fixedSimulationRateHz: 120.0, sampleIntervalTicks: 6);
            _prevSnapshot = _simulation.CurrentVisualSnapshot;
            _currSnapshot = _simulation.CurrentVisualSnapshot;
            _accumulatorSeconds = 0.0;
        }

        private void Awake()
        {
            if (_simulation == null)
            {
                UnityWorldCollisionQueryAdapter adapter = GetComponent<UnityWorldCollisionQueryAdapter>();
                if (adapter == null)
                    adapter = gameObject.AddComponent<UnityWorldCollisionQueryAdapter>();
                Initialize(adapter);
            }
        }

        private void Update()
        {
            if (_simulation == null)
                return;

            HandleDiscreteHotkeys();
            VehicleInputFrame input = SampleDriverInput(Time.deltaTime);

            _accumulatorSeconds += Mathf.Min(Time.deltaTime, 0.1f);
            int substeps = 0;

            while (_accumulatorSeconds >= FixedStepSeconds && substeps < MaxSubstepsPerFrame)
            {
                _prevSnapshot = _currSnapshot;
                VehicleInputFrame stepInput = substeps == 0
                    ? input
                    : new VehicleInputFrame(
                        input.Throttle,
                        input.Brake,
                        input.Steer,
                        input.Handbrake,
                        input.ClutchDisengage,
                        manualShiftDelta: 0,
                        input.AutoShiftAssist,
                        input.NitrousPressed,
                        input.RequestElectronicAssists);

                _simulation.Step(stepInput, FixedStepSeconds);
                _telemetryRecorder.ObserveStep(_simulation);
                _currSnapshot = _simulation.CurrentVisualSnapshot;

                _accumulatorSeconds -= FixedStepSeconds;
                substeps++;
            }

            _pendingShiftDelta = 0;

            double alpha = _accumulatorSeconds / FixedStepSeconds;
            VehicleVisualSnapshot renderPose = VehicleVisualSnapshot.Interpolate(_prevSnapshot, _currSnapshot, alpha);
            ApplyVisualPose(renderPose, input.Brake > 0.05 || input.Handbrake > 0.05);
        }

        public void TogglePhysicsProfile()
        {
            if (_simulation == null)
                return;

            if (IsStreetActionActive)
            {
                // Dedicated Test Track mode allows testing COMPETITIVE profile with Nitrous optional or strict Official flags
                _simulation.SwitchPhysicsProfile(_competitiveProfile, SessionCapabilityFlags.OfficialRaceDirection);
            }
            else
            {
                _simulation.SwitchPhysicsProfile(_streetActionProfile, SessionCapabilityFlags.OpenWorldAndHeistDirection);
            }
        }

        public void ResetToSpawn()
        {
            if (_simulation == null)
                return;

            _simulation.ResetVehicle(spawnPosition.ToCore(), Quaternion.Euler(spawnEulerDegrees).ToCore());
            _telemetryRecorder.Clear();
            _prevSnapshot = _simulation.CurrentVisualSnapshot;
            _currSnapshot = _simulation.CurrentVisualSnapshot;
            _accumulatorSeconds = 0.0;
        }

        private void HandleDiscreteHotkeys()
        {
            if (Input.GetKeyDown(KeyCode.Tab))
                TogglePhysicsProfile();

            if (Input.GetKeyDown(KeyCode.R))
                ResetToSpawn();

            if (Input.GetKeyDown(KeyCode.M))
                autoShiftAssist = !autoShiftAssist;

            if (Input.GetKeyDown(KeyCode.Z))
                requestElectronicAssists = !requestElectronicAssists;

            if (Input.GetKeyDown(KeyCode.E))
                _pendingShiftDelta = 1;
            else if (Input.GetKeyDown(KeyCode.Q))
                _pendingShiftDelta = -1;
        }

        private VehicleInputFrame SampleDriverInput(float dt)
        {
            float rawThrottle = (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) ? 1f : 0f;
            float rawBrake = (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) ? 1f : 0f;

            float rawSteer = 0f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) rawSteer -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) rawSteer += 1f;

            // Blend analog gamepad axis when present
            float axisH = Input.GetAxisRaw("Horizontal");
            if (Mathf.Abs(axisH) > Mathf.Abs(rawSteer))
                rawSteer = axisH;

            // Progressive speed-sensitive keyboard steering smoothing for high-speed controllability
            float speedKph = (float)_simulation.CurrentState.SpeedKph;
            float maxSteerFactorAtSpeed = Mathf.Lerp(1.0f, 0.42f, Mathf.Clamp01(speedKph / 210f));
            float targetSteer = rawSteer * maxSteerFactorAtSpeed;
            float steerRate = Mathf.Abs(targetSteer) > Mathf.Abs(_smoothedSteer) ? 4.8f : 7.5f;
            _smoothedSteer = Mathf.MoveTowards(_smoothedSteer, targetSteer, steerRate * dt);

            _smoothedThrottle = Mathf.MoveTowards(_smoothedThrottle, rawThrottle, 7.0f * dt);
            _smoothedBrake = Mathf.MoveTowards(_smoothedBrake, rawBrake, 9.0f * dt);

            float handbrake = Input.GetKey(KeyCode.Space) ? 1f : 0f;
            bool nitrous = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            return new VehicleInputFrame(
                throttle: _smoothedThrottle,
                brake: _smoothedBrake,
                steer: _smoothedSteer,
                handbrake: handbrake,
                clutchDisengage: 0.0,
                manualShiftDelta: _pendingShiftDelta,
                autoShiftAssist: autoShiftAssist,
                nitrousPressed: nitrous,
                requestElectronicAssists: requestElectronicAssists);
        }

        private void ApplyVisualPose(in VehicleVisualSnapshot pose, bool braking)
        {
            if (chassisVisualRoot != null)
                chassisVisualRoot.SetPositionAndRotation(pose.ChassisPosition.ToUnity(), pose.ChassisOrientation.ToUnity());

            if (wheelFrontLeft != null)
                wheelFrontLeft.SetPositionAndRotation(pose.FrontLeftWheel.CenterWorld.ToUnity(), pose.FrontLeftWheel.OrientationWorld.ToUnity());
            if (wheelFrontRight != null)
                wheelFrontRight.SetPositionAndRotation(pose.FrontRightWheel.CenterWorld.ToUnity(), pose.FrontRightWheel.OrientationWorld.ToUnity());
            if (wheelRearLeft != null)
                wheelRearLeft.SetPositionAndRotation(pose.RearLeftWheel.CenterWorld.ToUnity(), pose.RearLeftWheel.OrientationWorld.ToUnity());
            if (wheelRearRight != null)
                wheelRearRight.SetPositionAndRotation(pose.RearRightWheel.CenterWorld.ToUnity(), pose.RearRightWheel.OrientationWorld.ToUnity());

            if (brakeLightRenderer != null && brakeLightRenderer.material != null)
            {
                brakeLightRenderer.material.color = braking
                    ? new Color(1.0f, 0.15f, 0.1f)
                    : new Color(0.32f, 0.04f, 0.04f);
            }
        }
    }
}
