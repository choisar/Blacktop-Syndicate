using System;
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

        private const float ReverseEngageThrottleReleaseSeconds = 0.2f;

        public struct ExternalDriverOverride
        {
            public bool Active;
            public float Throttle;
            public float Brake;
            public float Steer;
            public float Handbrake;
            public bool Nitrous;
        }

        [Header("Visual Rig Transforms")]
        public Transform chassisVisualRoot;
        public Transform wheelFrontLeft;
        public Transform wheelFrontRight;
        public Transform wheelRearLeft;
        public Transform wheelRearRight;
        public Renderer brakeLightRenderer;
        public GameObject nitrousFlameVisualRoot;

        [Header("Spawn Pose")]
        public Vector3 spawnPosition = new Vector3(-210f, 0.62f, 0f);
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

        private readonly DriverInputConditioner _inputConditioner = new DriverInputConditioner();
        private ExternalDriverOverride _externalOverride;
        private int _pendingShiftDelta;
        private float _throttleReleasedSeconds;

        /// <summary>Raised after the vehicle is reset to spawn (clear skidmarks, smoke, etc.).</summary>
        public event Action OnVehicleReset;

        /// <summary>Raised after each 120 Hz simulation step (used by Phase 2 pre-impact/domain controllers).</summary>
        public event Action<VehicleSimulation, VehicleInputFrame> OnSimulationStepped;

        /// <summary>Raised after toggling between STREET_ACTION and COMPETITIVE PhysicsProfiles.</summary>
        public event Action OnProfileSwitched;

        /// <summary>Raised after resetting VehicleSetup back to baseline.</summary>
        public event Action OnSetupReset;

        public VehicleSimulation Simulation => _simulation;
        public TelemetryRecorder TelemetryRecorder => _telemetryRecorder;
        public bool IsStreetActionActive =>
            _simulation != null && _simulation.ActiveProfile.ProfileId == PhysicsProfilePresets.StreetActionId;

        /// <summary>Last driver pedal demand (post reverse mapping, pre smoothing), 0..1.</summary>
        public float RawThrottle { get; private set; }
        public float RawBrake { get; private set; }
        public float SmoothedThrottle => (float)_inputConditioner.SmoothedThrottle;
        public float SmoothedBrake => (float)_inputConditioner.SmoothedBrake;
        public float SmoothedSteer => (float)_inputConditioner.SmoothedSteer;

        public void SetExternalDriverOverride(ExternalDriverOverride ov) => _externalOverride = ov;
        public void ClearExternalDriverOverride() => _externalOverride.Active = false;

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
                OnSimulationStepped?.Invoke(_simulation, stepInput);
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

            OnProfileSwitched?.Invoke();
        }

        /// <summary>Applies a (cloned) setup to the live simulation; core recomputes mass properties.</summary>
        public void ApplyLiveSetup(VehicleSetup setup)
        {
            if (_simulation == null || setup == null)
                return;
            _simulation.ApplyUpdatedSetup(setup);
        }

        public void ResetSetupToBaseline()
        {
            if (_simulation == null)
                return;
            _simulation.ApplyUpdatedSetup(PrototypeVehicleCatalog.CreateBaselineSetup());
            OnSetupReset?.Invoke();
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
            _inputConditioner.Reset();
            _throttleReleasedSeconds = 0f;

            OnVehicleReset?.Invoke();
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
            VehiclePhysicalState state = _simulation.CurrentState;
            float rawThrottle;
            float rawBrake;
            float rawSteer;
            float handbrake;
            bool nitrous;

            if (_externalOverride.Active)
            {
                rawThrottle = Mathf.Clamp01(_externalOverride.Throttle);
                rawBrake = Mathf.Clamp01(_externalOverride.Brake);
                rawSteer = Mathf.Clamp(_externalOverride.Steer, -1f, 1f);
                handbrake = Mathf.Clamp01(_externalOverride.Handbrake);
                nitrous = _externalOverride.Nitrous;
            }
            else
            {
                bool wHeld = Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow);
                bool sHeld = Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow);

                rawThrottle = wHeld ? 1f : 0f;
                rawBrake = sHeld ? 1f : 0f;

                int gear = state.Powertrain.CurrentGear;
                float fwdSpeed = (float)state.ForwardSpeedMps;

                _throttleReleasedSeconds = wHeld ? 0f : _throttleReleasedSeconds + dt;

                // Arcade auto-reverse (logic lives in the bridge, not core)
                if (autoShiftAssist)
                {
                    if (gear == -1)
                    {
                        rawThrottle = sHeld ? 1f : 0f;
                        rawBrake = wHeld ? 1f : 0f;
                        if (wHeld && fwdSpeed > -0.8f)
                            _pendingShiftDelta = 1;
                    }
                    else if (gear >= 0 && fwdSpeed < 0.8f && sHeld && !wHeld
                        && _throttleReleasedSeconds > ReverseEngageThrottleReleaseSeconds)
                    {
                        _pendingShiftDelta = -1;
                    }
                }

                rawSteer = 0f;
                if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) rawSteer -= 1f;
                if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) rawSteer += 1f;

                float axisH = Input.GetAxisRaw("Horizontal");
                if (Mathf.Abs(axisH) > Mathf.Abs(rawSteer))
                    rawSteer = axisH;

                handbrake = Input.GetKey(KeyCode.Space) ? 1f : 0f;
                nitrous = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            }

            RawThrottle = rawThrottle;
            RawBrake = rawBrake;

            return _inputConditioner.Condition(
                rawThrottle: rawThrottle,
                rawBrake: rawBrake,
                rawSteer: rawSteer,
                handbrake: handbrake,
                manualShiftDelta: _pendingShiftDelta,
                autoShiftAssist: autoShiftAssist,
                nitrousPressed: nitrous,
                requestElectronicAssists: requestElectronicAssists,
                spec: _simulation.Spec,
                profile: _simulation.ActiveProfile,
                state: state,
                dt: dt);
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

            if (nitrousFlameVisualRoot != null && _simulation != null)
            {
                bool nosActive = _simulation.CurrentState.Powertrain.IsNitrousActive;
                if (nitrousFlameVisualRoot.activeSelf != nosActive)
                    nitrousFlameVisualRoot.SetActive(nosActive);
            }
        }
    }
}
