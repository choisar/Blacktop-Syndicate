using System;
using System.Collections.Generic;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Core.Telemetry;
using Blacktop.Unity.Adapters;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// Presentation and session bridge connecting pure C# VehicleSimulation to Unity PhysX
    /// (UnityPhysxVehicleController) while updating brake lights, nitrous flames, telemetry, and events (ARCH-01 / PHYS-01).
    /// </summary>
    public sealed class VehicleSimulationBridge : MonoBehaviour
    {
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
        private const float VehicleSwitchLiftMeters = 0.35f;
        public const string DefaultRosterSpecId = "proto_coupe_rwd_30t";
        private string _activeRosterSpecId = DefaultRosterSpecId;
        // U-02: aftermarket parts of the owned garage vehicle; applied only while that roster spec is driven.
        private string _ownedLoadoutSpecId = DefaultRosterSpecId;
        private IReadOnlyList<InstalledPartRecord> _ownedLoadoutParts = Array.Empty<InstalledPartRecord>();
        private TelemetryRecorder _telemetryRecorder;
        private UnityPhysxVehicleController _physxVehicle;

        private VehicleInputFrame _lastStepInput;
        private long _lastObservedTick = -1;

        private readonly DriverInputConditioner _inputConditioner = new DriverInputConditioner();
        private ExternalDriverOverride _externalOverride;
        private int _pendingShiftDelta;
        private float _throttleReleasedSeconds;

        /// <summary>Raised after the vehicle is reset to spawn (clear skidmarks, smoke, etc.).</summary>
        public event Action OnVehicleReset;

        /// <summary>Raised after each fixed simulation step (used by Phase 2 pre-impact/domain controllers).</summary>
        public event Action<VehicleSimulation, VehicleInputFrame> OnSimulationStepped;

        /// <summary>Raised after toggling between STREET_ACTION and COMPETITIVE PhysicsProfiles.</summary>
        public event Action OnProfileSwitched;

        /// <summary>Raised after resetting VehicleSetup back to baseline.</summary>
        public event Action OnSetupReset;

        /// <summary>Raised after the player vehicle spec was swapped to another roster entry (U-01 test-drive switcher).</summary>
        public event Action<VehicleRosterEntry> OnVehicleSpecSwitched;

        /// <summary>Roster spec id currently driven by the player (defaults to the RS-30T baseline coupe).</summary>
        public string ActiveRosterSpecId => _activeRosterSpecId;
        public VehicleRosterEntry ActiveRosterEntry => VehicleRosterCatalog.Find(_activeRosterSpecId);

        public VehicleSimulation Simulation => _simulation;
        public TelemetryRecorder TelemetryRecorder => _telemetryRecorder;
        public UnityPhysxVehicleController PhysxVehicle => _physxVehicle;
        public Rigidbody VehicleRigidbody => _physxVehicle != null ? _physxVehicle.Body : null;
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
            InitializeSimulationCore(worldQuery);
            EnsurePhysxVehicleAttached();
        }

        private void Awake()
        {
            if (_simulation == null)
            {
                UnityWorldCollisionQueryAdapter adapter = GetComponent<UnityWorldCollisionQueryAdapter>();
                if (adapter == null)
                    adapter = gameObject.AddComponent<UnityWorldCollisionQueryAdapter>();
                InitializeSimulationCore(adapter);
            }

            if (chassisVisualRoot != null && _physxVehicle == null)
                EnsurePhysxVehicleAttached();
        }

        private void Start()
        {
            if (_simulation == null)
            {
                UnityWorldCollisionQueryAdapter adapter = GetComponent<UnityWorldCollisionQueryAdapter>();
                if (adapter == null)
                    adapter = gameObject.AddComponent<UnityWorldCollisionQueryAdapter>();
                Initialize(adapter);
            }
            else if (_physxVehicle == null)
            {
                EnsurePhysxVehicleAttached();
            }
        }

        private void Update()
        {
            if (_simulation == null)
                return;

            if (_physxVehicle == null)
                EnsurePhysxVehicleAttached();

            HandleDiscreteHotkeys();
            _lastStepInput = SampleDriverInput(Time.deltaTime);
            _pendingShiftDelta = 0;

            if (_physxVehicle != null)
                _physxVehicle.SetInput(in _lastStepInput);

            ApplyVisualPose(_lastStepInput.Brake > 0.05 || _lastStepInput.Handbrake > 0.05);
        }

        private void FixedUpdate()
        {
            if (_simulation == null)
                return;

            if (_physxVehicle == null)
                EnsurePhysxVehicleAttached();

            long currentTick = _simulation.CurrentState.Tick;
            if (currentTick != _lastObservedTick)
            {
                _lastObservedTick = currentTick;
                _telemetryRecorder.ObserveStep(_simulation);
                OnSimulationStepped?.Invoke(_simulation, _lastStepInput);
            }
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

            if (_physxVehicle != null)
            {
                _physxVehicle.ActorContext = BuildPlayerActorContext();
                _physxVehicle.SyncMassPropertiesFromSetup();
            }

            OnProfileSwitched?.Invoke();
        }

        /// <summary>
        /// U-04: switches to the profile a world zone is bound to (COMPETITIVE / STREET_ACTION) with that zone's session
        /// capabilities. No-op when the profile and capabilities already match. Returns true when a switch happened.
        /// </summary>
        public bool SwitchToZoneProfile(string profileId, SessionCapabilityFlags capabilities)
        {
            if (_simulation == null)
                return false;

            PhysicsProfile target = string.Equals(profileId, PhysicsProfilePresets.CompetitiveId, StringComparison.Ordinal)
                ? _competitiveProfile
                : _streetActionProfile;
            if (_simulation.ActiveProfile.ProfileId == target.ProfileId && _simulation.SessionCapabilities.Equals(capabilities))
                return false;

            _simulation.SwitchPhysicsProfile(target, capabilities);
            if (_physxVehicle != null)
            {
                _physxVehicle.ActorContext = BuildPlayerActorContext();
                _physxVehicle.SyncMassPropertiesFromSetup();
            }

            OnProfileSwitched?.Invoke();
            return true;
        }

        /// <summary>Applies a (cloned) setup to the live simulation; core recomputes mass properties.</summary>
        public void ApplyLiveSetup(VehicleSetup setup)
        {
            if (_simulation == null || setup == null)
                return;
            _simulation.ApplyUpdatedSetup(setup);
            if (_physxVehicle != null)
                _physxVehicle.SyncMassPropertiesFromSetup();
        }

        public void ResetSetupToBaseline()
        {
            if (_simulation == null)
                return;
            _simulation.ApplyUpdatedSetup(PrototypeVehicleCatalog.CreateBaselineSetup());
            if (_physxVehicle != null)
                _physxVehicle.SyncMassPropertiesFromSetup();
            OnSetupReset?.Invoke();
        }

        public void ResetToSpawn()
        {
            if (_simulation == null)
                return;

            Quaternion spawnRot = Quaternion.Euler(spawnEulerDegrees);
            if (_physxVehicle != null)
                _physxVehicle.TeleportAndReset(spawnPosition, spawnRot);
            else
                _simulation.ResetVehicle(spawnPosition.ToCore(), spawnRot.ToCore());

            _telemetryRecorder.Clear();
            _lastObservedTick = _simulation.CurrentState.Tick;
            _inputConditioner.Reset();
            _throttleReleasedSeconds = 0f;
            _pendingShiftDelta = 0;
            _lastStepInput = new VehicleInputFrame();

            OnVehicleReset?.Invoke();
        }

        private void InitializeSimulationCore(UnityWorldCollisionQueryAdapter worldQuery)
        {
            _worldQuery = worldQuery;
            _competitiveProfile = PhysicsProfilePresets.CreatePrototypeCompetitive();
            _streetActionProfile = PhysicsProfilePresets.CreatePrototypeStreetAction();

            PhysicsProfile initialProfile = startInStreetActionProfile ? _streetActionProfile : _competitiveProfile;
            SessionCapabilityFlags initialFlags = startInStreetActionProfile
                ? SessionCapabilityFlags.OpenWorldAndHeistDirection
                : SessionCapabilityFlags.OfficialRaceDirection;

            _simulation = CreateSimulationForRosterSpec(
                _activeRosterSpecId,
                initialProfile,
                initialFlags,
                spawnPosition,
                Quaternion.Euler(spawnEulerDegrees));
            ResetTelemetryAndInputState();
        }

        private VehicleSimulation CreateSimulationForRosterSpec(
            string specId,
            PhysicsProfile profile,
            SessionCapabilityFlags flags,
            Vector3 position,
            Quaternion rotation)
        {
            VehicleRosterEntry entry = VehicleRosterCatalog.Find(specId);
            VehicleSpec spec = entry != null ? entry.CreateSpec() : PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec();
            if (string.Equals(specId, _ownedLoadoutSpecId, StringComparison.Ordinal) && _ownedLoadoutParts.Count > 0)
            {
                // Part mass goes into the spec: the setup's mounted-mass slot belongs to the gadget composer.
                spec = PartEffectComposer.ComposeSpec(spec, _ownedLoadoutParts, includePartMassInBaseMass: true);
            }
            VehicleSetup setup = PrototypeVehicleCatalog.CreateBaselineSetup();
            return new VehicleSimulation(spec, setup, profile, flags, _worldQuery, position.ToCore(), rotation.ToCore());
        }

        /// <summary>
        /// U-01: swaps the player vehicle to another roster entry (FWD / RWD / AWD) in place.
        /// A fresh core <see cref="VehicleSimulation"/> is created (damage, powertrain and telemetry start clean),
        /// the active physics profile is kept, and the PhysX controller is re-initialized so collider, mass and
        /// wheel mounts follow the new spec. The garage ownership record is not changed (test-drive switch only;
        /// purchase/ownership wiring is U-02).
        /// </summary>
        public bool SwitchVehicleSpec(string specId, bool respawnAtSpawnPoint = false)
        {
            if (_simulation == null || _worldQuery == null)
                return false;

            VehicleRosterEntry entry = VehicleRosterCatalog.Find(specId);
            if (entry == null)
                return false;

            Vector3 position = _physxVehicle != null && _physxVehicle.Body != null
                ? _physxVehicle.Body.position
                : _simulation.CurrentState.Position.ToUnity();
            Quaternion rotation = _physxVehicle != null && _physxVehicle.Body != null
                ? _physxVehicle.Body.rotation
                : _simulation.CurrentState.Orientation.ToUnity();

            if (respawnAtSpawnPoint)
            {
                position = spawnPosition;
                rotation = Quaternion.Euler(spawnEulerDegrees);
            }

            // Keep heading only and lift slightly so a taller ride height (H-45) does not spawn inside the road.
            Vector3 forward = Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up);
            Quaternion uprightRot = forward.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(forward.normalized, Vector3.up) : Quaternion.identity;
            position += Vector3.up * VehicleSwitchLiftMeters;

            _activeRosterSpecId = entry.SpecId;
            _simulation = CreateSimulationForRosterSpec(
                entry.SpecId,
                _simulation.ActiveProfile,
                _simulation.SessionCapabilities,
                position,
                uprightRot);
            ResetTelemetryAndInputState();
            _inputConditioner.Reset();
            EnsurePhysxVehicleAttached();
            if (_physxVehicle != null)
                _physxVehicle.TeleportAndReset(position, uprightRot);

            OnVehicleSpecSwitched?.Invoke(entry);
            OnVehicleReset?.Invoke();
            return true;
        }

        /// <summary>True when the driven roster spec is the owned garage vehicle, so its installed parts are active.</summary>
        public bool IsOwnedLoadoutActive => string.Equals(_activeRosterSpecId, _ownedLoadoutSpecId, StringComparison.Ordinal);

        /// <summary>
        /// U-02: re-injects the owned vehicle's installed parts (<see cref="PartEffectComposer"/>) into the live
        /// simulation and PhysX controller. The vehicle is rebuilt in place (pose kept, velocity zeroed) and its
        /// structural damage / tire wear are carried over with <see cref="VehicleSimulation.RestorePersistedCondition"/>
        /// (same uniform restore the garage save/load path uses), so changing parts never repairs the car.
        /// Meant for the Garage Hub (stationary). When another roster car is being test-driven, the loadout is only
        /// stored and takes effect when the owned spec is selected again.
        /// </summary>
        public void ApplyOwnedPartLoadout(string ownedRosterSpecId, IReadOnlyList<InstalledPartRecord> installedParts)
        {
            if (VehicleRosterCatalog.Find(ownedRosterSpecId) != null)
                _ownedLoadoutSpecId = ownedRosterSpecId;
            _ownedLoadoutParts = installedParts != null
                ? new List<InstalledPartRecord>(installedParts)
                : (IReadOnlyList<InstalledPartRecord>)Array.Empty<InstalledPartRecord>();

            if (_simulation == null || _worldQuery == null || !IsOwnedLoadoutActive)
                return;

            VehiclePhysicalState pre = _simulation.CurrentState;
            Vector3 position = _physxVehicle != null && _physxVehicle.Body != null ? _physxVehicle.Body.position : pre.Position.ToUnity();
            Quaternion rotation = _physxVehicle != null && _physxVehicle.Body != null ? _physxVehicle.Body.rotation : pre.Orientation.ToUnity();

            _simulation = CreateSimulationForRosterSpec(
                _activeRosterSpecId,
                _simulation.ActiveProfile,
                _simulation.SessionCapabilities,
                position,
                rotation);
            ResetTelemetryAndInputState();
            _inputConditioner.Reset();
            EnsurePhysxVehicleAttached();
            if (_physxVehicle != null)
                _physxVehicle.TeleportAndReset(position, rotation);

            _simulation.RestorePersistedCondition(
                pre.CumulativeStructuralDamageNormalized,
                pre.FrontLeft.WearNormalized,
                pre.FrontRight.WearNormalized,
                pre.RearLeft.WearNormalized,
                pre.RearRight.WearNormalized);

            OnVehicleReset?.Invoke();
        }

        /// <summary>Cycles the roster in catalog order (+1 next, -1 previous).</summary>
        public void CycleRosterVehicle(int direction)
        {
            var roster = VehicleRosterCatalog.All;
            if (roster.Count == 0)
                return;

            int current = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                if (string.Equals(roster[i].SpecId, _activeRosterSpecId, StringComparison.Ordinal))
                {
                    current = i;
                    break;
                }
            }

            int next = ((current + direction) % roster.Count + roster.Count) % roster.Count;
            SwitchVehicleSpec(roster[next].SpecId);
        }

        private void ResetTelemetryAndInputState()
        {
            double fixedRateHz = Time.fixedDeltaTime > 1e-5f ? 1.0 / Time.fixedDeltaTime : 120.0;
            _telemetryRecorder = new TelemetryRecorder(fixedSimulationRateHz: fixedRateHz, sampleIntervalTicks: 6);
            _lastObservedTick = _simulation.CurrentState.Tick;
            _lastStepInput = new VehicleInputFrame();
            _pendingShiftDelta = 0;
            _throttleReleasedSeconds = 0f;
        }

        private void EnsurePhysxVehicleAttached()
        {
            if (_simulation == null)
                return;

            GameObject host = chassisVisualRoot != null ? chassisVisualRoot.gameObject : gameObject;
            if (_physxVehicle != null && _physxVehicle.gameObject != host)
            {
                BoxCollider oldCol = _physxVehicle.ChassisCollider;
                Rigidbody oldRb = _physxVehicle.Body;
                SafeDestroy(_physxVehicle);
                if (oldCol != null)
                    SafeDestroy(oldCol);
                if (oldRb != null)
                    SafeDestroy(oldRb);
                _physxVehicle = null;
            }

            if (_physxVehicle == null)
            {
                _physxVehicle = host.GetComponent<UnityPhysxVehicleController>();
                if (_physxVehicle == null)
                    _physxVehicle = host.AddComponent<UnityPhysxVehicleController>();
            }

            _physxVehicle.Initialize(
                _simulation,
                wheelFrontLeft,
                wheelFrontRight,
                wheelRearLeft,
                wheelRearRight,
                entityId: "veh_rs30t_01",
                actorContext: BuildPlayerActorContext());
        }

        private ActorContext BuildPlayerActorContext()
        {
            bool streetAction = IsStreetActionActive;
            return new ActorContext(
                actorId: Phase2DomainSessionController.PlayerDriverId,
                sessionId: streetAction ? "unity_open" : "unity_official_race",
                sessionType: streetAction ? SessionType.OpenWorld : SessionType.OfficialRace,
                role: ActorRole.UninvolvedPlayer);
        }

        private static void SafeDestroy(UnityEngine.Object obj)
        {
            if (obj == null)
                return;
            if (Application.isPlaying)
                Destroy(obj);
            else
                DestroyImmediate(obj);
        }

        private void HandleDiscreteHotkeys()
        {
            if (Input.GetKeyDown(KeyCode.Tab))
                TogglePhysicsProfile();

            if (Input.GetKeyDown(KeyCode.R))
                ResetToSpawn();

            // U-01 test-drive switcher: C = next roster vehicle (C-16 FWD -> RS-30T RWD -> H-45 AWD -> GT-50 RWD)
            if (Input.GetKeyDown(KeyCode.C))
                CycleRosterVehicle(1);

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

        private void ApplyVisualPose(bool braking)
        {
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
