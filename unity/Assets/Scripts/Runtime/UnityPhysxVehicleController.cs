// Conceptually inspired by / adapted from:
// - JustInvoke/Randomation-Vehicle-Physics (MIT License, Copyright (c) Justin Couch)
// - SergeyMakeev/ArcadeCarPhysics (MIT License, Copyright (c) 2018 Sergey Makeev)
// Hybrid Unity PhysX chassis/suspension/tire backend feeding Blacktop.Core's VehicleSimulation (ARCH-01 / PHYS-01).
// [Prototype / Non-Final — PHYS-MODEL DEFERRED]

using System;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Blacktop.Unity.Adapters;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// Unity PhysX rigid-body vehicle controller combining 4-wheel raycast suspension,
    /// asymmetric bump/rebound damping, front/rear anti-roll bars, causal combined-slip + profile-driven
    /// tire forces, grounded-only aero downforce, and in-flight leveling while delegating powertrain,
    /// damage, telemetry, and domain rules to pure C# VehicleSimulation (ARCH-01 / PHYS-01).
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    [DefaultExecutionOrder(-10)]
    public sealed class UnityPhysxVehicleController : MonoBehaviour
    {
        private const int IgnoreRaycastLayer = 2;
        private const int SuspensionRaycastMask = ~(1 << IgnoreRaycastLayer);
        private const int MaxRaycastHits = 16;

        private const double AmbientTempCelsius = 25.0;
        private const double OptimalTireTempCelsius = 85.0;
        private const double BrakeThermostatAmbientC = 25.0;
        private const double PeakKappa = 0.13;
        private const double PeakAlphaRad = 8.5 * MathUtil.Deg2Rad;
        private const double MinimumCollisionFallbackMassFactor = 0.5;
        private const float TireForceHubBlend = 0.22f;

        private readonly RaycastHit[] _raycastHits = new RaycastHit[MaxRaycastHits];
        private readonly WheelDynamicState[] _wheels = new WheelDynamicState[4];
        private readonly Transform[] _wheelTransforms = new Transform[4];
        private readonly double[] _springDamperLoads = new double[4];
        private readonly double[] _driveTorquesNm = new double[4];
        private readonly double[] _brakeTorquesNm = new double[4];
        private readonly double[] _effectiveWheelInertia = new double[4];
        private readonly Vec3[] _substepForceSums = new Vec3[4];
        private readonly double[] _substepLongForceSums = new double[4];
        private readonly double[] _substepLatForceSums = new double[4];

        private Rigidbody _rb;
        private BoxCollider _collider;
        private PhysicsMaterial _chassisPhysicsMaterial;
        private VehicleSimulation _simulation;
        private VehicleInputFrame _currentInput;
        private int _pendingManualShiftDelta;
        private ArcadeHandlingTimers _arcadeTimers;

        private long _tick;
        private double _elapsedSeconds;
        private double _cumulativeDistanceMeters;
        private Vector3 _prevStepPosition;
        private bool _hasPrevStepPosition;
        private Vector3 _prevLinearVelocity;
        private bool _hasPrevStepVelocity;
        private double _pendingCollisionImpulseNewtonSec;

        public Rigidbody Body => _rb;
        public BoxCollider ChassisCollider => _collider;
        public VehicleSimulation Simulation => _simulation;
        public string EntityId { get; set; }
        public ActorContext ActorContext { get; set; }
        public PreImpactKinematicsRecorder PreImpactRecorder { get; } = new PreImpactKinematicsRecorder();
        public double FrontalDamageAttenuation { get; set; } = 1.0;

        public event Action<UnityPhysxVehicleController, Collision> OnPhysxCollision;

        public void Initialize(
            VehicleSimulation simulation,
            Transform wheelFL,
            Transform wheelFR,
            Transform wheelRL,
            Transform wheelRR,
            string entityId,
            ActorContext actorContext)
        {
            _simulation = simulation ?? throw new ArgumentNullException(nameof(simulation));
            _wheelTransforms[0] = wheelFL;
            _wheelTransforms[1] = wheelFR;
            _wheelTransforms[2] = wheelRL;
            _wheelTransforms[3] = wheelRR;
            EntityId = entityId ?? string.Empty;
            ActorContext = actorContext;

            EnsureRigidbodyAndCollider(_simulation.Spec);

            VehiclePhysicalState s = _simulation.CurrentState;
            Vector3 initPos = s.Position.ToUnity();
            Quaternion initRot = s.Orientation.ToUnity();

            transform.SetPositionAndRotation(initPos, initRot);
            _rb.position = initPos;
            _rb.rotation = initRot;
            _rb.linearVelocity = s.LinearVelocity.ToUnity();
            _rb.angularVelocity = s.AngularVelocity.ToUnity();

            SyncMassPropertiesFromSetup();

            _wheels[0] = s.FrontLeft;
            _wheels[1] = s.FrontRight;
            _wheels[2] = s.RearLeft;
            _wheels[3] = s.RearRight;

            _tick = s.Tick;
            _elapsedSeconds = s.ElapsedSeconds;
            _cumulativeDistanceMeters = s.CumulativeDistanceMeters;
            _prevStepPosition = initPos;
            _hasPrevStepPosition = true;
            _prevLinearVelocity = _rb.linearVelocity;
            _hasPrevStepVelocity = false;
            _pendingCollisionImpulseNewtonSec = 0.0;
            _arcadeTimers = default;
            _currentInput = new VehicleInputFrame();
            _pendingManualShiftDelta = 0;

            PreImpactRecorder.Clear();
            UpdateWheelVisualTransforms(initPos, initRot);
        }

        public void SetInput(in VehicleInputFrame input)
        {
            if (input.ManualShiftDelta != 0)
                _pendingManualShiftDelta = input.ManualShiftDelta;

            _currentInput = new VehicleInputFrame(
                throttle: input.Throttle,
                brake: input.Brake,
                steer: input.Steer,
                handbrake: input.Handbrake,
                clutchDisengage: input.ClutchDisengage,
                manualShiftDelta: 0,
                autoShiftAssist: input.AutoShiftAssist,
                nitrousPressed: input.NitrousPressed,
                requestElectronicAssists: input.RequestElectronicAssists);
        }

        public void SyncMassPropertiesFromSetup()
        {
            if (_simulation == null || _rb == null)
                return;

            VehicleSpec spec = _simulation.Spec;
            VehicleSetup setup = _simulation.Setup;

            double baseMass = spec.BaseMassKg;
            double extraMass = System.Math.Max(0.0, setup.AdditionalMountedMassKg);
            double totalMass = System.Math.Max(1.0, baseMass + extraMass);

            Vec3 weightedComOffset =
                (spec.LocalCenterOfMassOffset * baseMass + setup.AdditionalMassLocalOffset * extraMass) / totalMass;

            Vec3 rExtra = setup.AdditionalMassLocalOffset - weightedComOffset;
            double extraIxx = extraMass * (rExtra.Y * rExtra.Y + rExtra.Z * rExtra.Z);
            double extraIyy = extraMass * (rExtra.X * rExtra.X + rExtra.Z * rExtra.Z);
            double extraIzz = extraMass * (rExtra.X * rExtra.X + rExtra.Y * rExtra.Y);

            _rb.mass = (float)totalMass;
            _rb.centerOfMass = weightedComOffset.ToUnity();
            _rb.inertiaTensorRotation = Quaternion.identity;
            _rb.inertiaTensor = new Vector3(
                Mathf.Max(50f, (float)(spec.PrincipalInertiaKgM2.X + extraIxx)),
                Mathf.Max(50f, (float)(spec.PrincipalInertiaKgM2.Y + extraIyy)),
                Mathf.Max(50f, (float)(spec.PrincipalInertiaKgM2.Z + extraIzz)));
        }

        public void TeleportAndReset(Vector3 position, Quaternion rotation)
        {
            if (_simulation == null)
                return;

            Quaternion normalizedRot = NormalizeQuaternion(rotation);

            transform.SetPositionAndRotation(position, normalizedRot);
            if (_rb != null)
            {
                _rb.position = position;
                _rb.rotation = normalizedRot;
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
                _rb.WakeUp();
            }

            _simulation.ResetVehicle(position.ToCore(), normalizedRot.ToCore());
            SyncMassPropertiesFromSetup();

            for (int i = 0; i < 4; i++)
            {
                _wheels[i] = WheelDynamicState.CreateInitial();
                _springDamperLoads[i] = 0.0;
                _driveTorquesNm[i] = 0.0;
                _brakeTorquesNm[i] = 0.0;
            }

            _arcadeTimers = default;
            _tick = 0;
            _elapsedSeconds = 0.0;
            _cumulativeDistanceMeters = 0.0;
            _prevStepPosition = position;
            _hasPrevStepPosition = true;
            _prevLinearVelocity = Vector3.zero;
            _hasPrevStepVelocity = false;
            _pendingCollisionImpulseNewtonSec = 0.0;
            _currentInput = new VehicleInputFrame();
            _pendingManualShiftDelta = 0;

            PreImpactRecorder.Clear();
            UpdateWheelVisualTransforms(position, normalizedRot);
        }

        private void FixedUpdate()
        {
            if (_simulation == null || _rb == null)
                return;

            double fixedDt = Time.fixedDeltaTime;
            if (fixedDt <= 1e-5)
                return;

            int shiftDelta = _pendingManualShiftDelta;
            _pendingManualShiftDelta = 0;

            VehicleInputFrame stepInput = shiftDelta != 0
                ? new VehicleInputFrame(
                    _currentInput.Throttle,
                    _currentInput.Brake,
                    _currentInput.Steer,
                    _currentInput.Handbrake,
                    _currentInput.ClutchDisengage,
                    shiftDelta,
                    _currentInput.AutoShiftAssist,
                    _currentInput.NitrousPressed,
                    _currentInput.RequestElectronicAssists)
                : _currentInput;

            VehicleSpec spec = _simulation.Spec;
            VehicleSetup setup = _simulation.Setup;
            PhysicsProfile profile = _simulation.ActiveProfile;
            VehicleDamageSnapshot dmg = _simulation.DamageSnapshot;

            VehicleInputFrame effectiveInput = dmg.IsWrecked
                ? new VehicleInputFrame(
                    throttle: 0.0,
                    brake: System.Math.Max(stepInput.Brake, 0.35),
                    steer: 0.0,
                    handbrake: stepInput.Handbrake,
                    clutchDisengage: 1.0,
                    manualShiftDelta: 0,
                    autoShiftAssist: stepInput.AutoShiftAssist,
                    nitrousPressed: false,
                    requestElectronicAssists: false)
                : stepInput;

            Vector3 chassisPos = _rb.position;
            Quaternion chassisRot = _rb.rotation;
            Quat chassisCoreRot = chassisRot.ToCore();
            Vector3 chassisUp = chassisRot * Vector3.up;
            Vector3 chassisDown = -chassisUp;
            Vector3 chassisForward = chassisRot * Vector3.forward;

            // 1. Steering geometry with damage authority / pull + 4-corner raycast suspension + ARBs
            UpdateSteeringAngles(in spec, in effectiveInput, in dmg);
            StepSuspensionAndAntiRollBars(in spec, in setup, in dmg, chassisPos, chassisRot, chassisUp, chassisDown, fixedDt);

            // 2. Pure C# Powertrain & Brake Solver
            PowertrainState pt = _simulation.StepExternalPowertrain(
                in stepInput,
                _rb.linearVelocity.ToCore(),
                chassisCoreRot,
                _wheels,
                fixedDt,
                out double _,
                out double frontAxleBrakeTorqueNm,
                out double rearAxleBrakeTorqueNm);

            DistributeAxleTorquesAndInertia(in spec, in profile, in pt, frontAxleBrakeTorqueNm, rearAxleBrakeTorqueNm, fixedDt);

            // 3. Airborne & handbrake drift timers (ArcadeCarPhysics MIT)
            bool allAirborne = !_wheels[0].IsGrounded && !_wheels[1].IsGrounded && !_wheels[2].IsGrounded && !_wheels[3].IsGrounded;
            ArcadeCarPhysicsPort.UpdateTimers(ref _arcadeTimers, allAirborne, effectiveInput.Handbrake > 0.1, in profile, fixedDt);

            // 4. Causal combined-slip & profile-parameterized tire forces + wheel spin integration
            StepTireForcesAndWheelSpin(in spec, in setup, in profile, in effectiveInput, chassisPos, chassisRot, in chassisCoreRot, chassisForward, fixedDt);

            // 5. Oversteer yaw stability counter-moment strictly parameterized by profile (0 in COMPETITIVE)
            ApplyYawStabilityAssist(in spec, in profile, in effectiveInput, chassisRot, chassisUp);

            // 6. Aerodynamic drag (always) and aerodynamic downforce (grounded-only)
            ApplyAerodynamics(in spec, in chassisCoreRot, chassisRot, chassisUp, allAirborne);

            // 7. Gentle in-flight roll/pitch leveling stabilization when all 4 wheels are airborne
            if (allAirborne && profile.FlightStabilizationGain > 0.0)
                ApplyInFlightStabilization(in profile, chassisRot, chassisUp, fixedDt);

            // 8. Update wheel visuals and sync unified pure C# state + pre-impact buffer
            UpdateWheelVisualTransforms(chassisPos, chassisRot);

            _tick++;
            _elapsedSeconds += fixedDt;

            if (_hasPrevStepPosition)
                _cumulativeDistanceMeters += Vector3.Distance(chassisPos, _prevStepPosition);
            _prevStepPosition = chassisPos;
            _hasPrevStepPosition = true;

            Vector3 currentLinearVelocity = _rb.linearVelocity;
            Vector3 worldAccel = _hasPrevStepVelocity
                ? (currentLinearVelocity - _prevLinearVelocity) / (float)fixedDt
                : Vector3.zero;
            _prevLinearVelocity = currentLinearVelocity;
            _hasPrevStepVelocity = true;

            Vec3 posCore = chassisPos.ToCore();
            Vec3 velCore = currentLinearVelocity.ToCore();
            Vec3 angVelCore = _rb.angularVelocity.ToCore();
            Vec3 localVel = chassisCoreRot.InverseRotate(velCore);
            Vec3 localAccel = chassisCoreRot.InverseRotate(worldAccel.ToCore());
            Vec3 localOmega = chassisCoreRot.InverseRotate(angVelCore);

            double speedMps = velCore.Length;
            double longG = localAccel.Z / RigidBody6Dof.GravityMps2;
            double latG = localAccel.X / RigidBody6Dof.GravityMps2;
            double yawRateDegPerSec = localOmega.Y * MathUtil.Rad2Deg;

            double frontSlipIntensity = System.Math.Max(_wheels[0].TireSlipIntensityNormalized, _wheels[1].TireSlipIntensityNormalized);
            double rearSlipIntensity = System.Math.Max(_wheels[2].TireSlipIntensityNormalized, _wheels[3].TireSlipIntensityNormalized);

            VehiclePhysicalState state = new VehiclePhysicalState(
                _tick,
                _elapsedSeconds,
                _cumulativeDistanceMeters,
                in posCore,
                in chassisCoreRot,
                in velCore,
                in angVelCore,
                speedMps,
                localVel.Z,
                localVel.X,
                longG,
                latG,
                yawRateDegPerSec,
                in pt,
                in _wheels[0],
                in _wheels[1],
                in _wheels[2],
                in _wheels[3],
                _simulation.CurrentState.CumulativeStructuralDamageNormalized,
                frontSlipIntensity,
                rearSlipIntensity,
                _pendingCollisionImpulseNewtonSec,
                _simulation.DamageSnapshot);

            _pendingCollisionImpulseNewtonSec = 0.0;

            VehicleVisualSnapshot visualSnap = new VehicleVisualSnapshot(
                in posCore,
                in chassisCoreRot,
                BuildWheelVisualPose(0, in spec, in setup, in posCore, in chassisCoreRot),
                BuildWheelVisualPose(1, in spec, in setup, in posCore, in chassisCoreRot),
                BuildWheelVisualPose(2, in spec, in setup, in posCore, in chassisCoreRot),
                BuildWheelVisualPose(3, in spec, in setup, in posCore, in chassisCoreRot));

            _simulation.SyncFromExternalPhysicsBackend(in state, in visualSnap, in stepInput, in pt);
            PreImpactRecorder.Record(in state, in stepInput);
        }

        private void LateUpdate()
        {
            if (_simulation == null)
                return;

            // RigidbodyInterpolation.Interpolate smoothly updates transform pose between FixedUpdates;
            // keep sibling wheel transforms locked to the interpolated chassis pose at render rate.
            UpdateWheelVisualTransforms(transform.position, transform.rotation);
        }

        private void OnCollisionEnter(Collision col)
        {
            if (_simulation == null || _rb == null || col == null || col.collider == null)
                return;

            if (col.collider.GetComponentInParent<VehicleDebrisMarker>() != null)
                return;

            double impulseMag = col.impulse.magnitude;
            if (impulseMag < 1.0)
            {
                impulseMag = col.relativeVelocity.magnitude * _rb.mass * MinimumCollisionFallbackMassFactor;
            }

            Vector3 worldPoint = transform.position;
            Vector3 worldNormal = transform.up;
            if (col.contactCount > 0)
            {
                ContactPoint cp = col.GetContact(0);
                worldPoint = cp.point;
                worldNormal = cp.normal;
            }
            else if (col.impulse.sqrMagnitude > 1e-4f)
            {
                worldNormal = col.impulse.normalized;
            }

            Vec3 localPoint = transform.InverseTransformPoint(worldPoint).ToCore();
            Vec3 localNormal = transform.InverseTransformDirection(worldNormal).ToCore().Normalized();

            bool isFrontalImpact = localPoint.LengthSquared > 1e-4 &&
                Vec3.Dot(Vec3.Forward, localPoint.Normalized()) > 0.35;
            double damageMultiplier = isFrontalImpact ? FrontalDamageAttenuation : 1.0;

            if (impulseMag > _pendingCollisionImpulseNewtonSec)
                _pendingCollisionImpulseNewtonSec = impulseMag;

            _simulation.ApplyExternalImpactToDamageModel(in localPoint, in localNormal, impulseMag, damageMultiplier);
            OnPhysxCollision?.Invoke(this, col);
        }

        private void OnDestroy()
        {
            if (_chassisPhysicsMaterial != null)
            {
                if (Application.isPlaying)
                    Destroy(_chassisPhysicsMaterial);
                else
                    DestroyImmediate(_chassisPhysicsMaterial);
                _chassisPhysicsMaterial = null;
            }
        }

        private void EnsureRigidbodyAndCollider(VehicleSpec spec)
        {
            _rb = GetComponent<Rigidbody>();
            if (_rb == null)
                _rb = gameObject.AddComponent<Rigidbody>();

            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.useGravity = true;
            _rb.linearDamping = 0f;
            _rb.angularDamping = 0.08f;
            _rb.maxAngularVelocity = 25f;

            _collider = GetComponent<BoxCollider>();
            if (_collider == null)
                _collider = gameObject.AddComponent<BoxCollider>();

            Vec3 halfExtents = spec.ChassisHalfExtents;
            float bottomLocalY = Mathf.Max((float)spec.WheelMountHeightLocalY - 0.14f, -(float)halfExtents.Y * 0.50f);
            float topLocalY = (float)halfExtents.Y * 1.25f;
            float boxHeight = Mathf.Max(0.45f, topLocalY - bottomLocalY);
            float centerY = 0.5f * (topLocalY + bottomLocalY);

            _collider.center = new Vector3(0f, centerY, 0f);
            _collider.size = new Vector3((float)(halfExtents.X * 2.0), boxHeight, (float)(halfExtents.Z * 2.0));

            if (_chassisPhysicsMaterial == null)
            {
                _chassisPhysicsMaterial = new PhysicsMaterial("VehicleChassisMat")
                {
                    dynamicFriction = 0.08f,
                    staticFriction = 0.08f,
                    bounciness = 0.12f,
                    frictionCombine = PhysicsMaterialCombine.Minimum,
                    bounceCombine = PhysicsMaterialCombine.Average
                };
            }
            _collider.sharedMaterial = _chassisPhysicsMaterial;
        }

        private void UpdateSteeringAngles(in VehicleSpec spec, in VehicleInputFrame effectiveInput, in VehicleDamageSnapshot dmg)
        {
            double effectiveSteer = dmg.IsWrecked
                ? 0.0
                : MathUtil.Clamp(effectiveInput.Steer * dmg.SteeringAuthorityMultiplier + dmg.SteeringPullNormalized, -1.0, 1.0);
            double maxSteerRad = spec.MaxSteerAngleDegrees * MathUtil.Deg2Rad;
            double baseSteer = effectiveSteer * maxSteerRad;

            _wheels[0].SteerAngleRadians = baseSteer > 0.0 ? baseSteer * 0.94 : baseSteer * 1.06;
            _wheels[1].SteerAngleRadians = baseSteer > 0.0 ? baseSteer * 1.06 : baseSteer * 0.94;
            _wheels[2].SteerAngleRadians = 0.0;
            _wheels[3].SteerAngleRadians = 0.0;
        }

        private void StepSuspensionAndAntiRollBars(
            in VehicleSpec spec,
            in VehicleSetup setup,
            in VehicleDamageSnapshot dmg,
            Vector3 chassisPos,
            Quaternion chassisRot,
            Vector3 chassisUp,
            Vector3 chassisDown,
            double fixedDt)
        {
            double maxCastDist = setup.SuspensionRestLengthMeters + spec.WheelRadiusMeters;
            double minSpringLen = setup.SuspensionRestLengthMeters - setup.SuspensionMaxTravelMeters;

            for (int i = 0; i < 4; i++)
            {
                WheelIndex idx = (WheelIndex)i;
                bool isFront = i < 2;
                Vector3 mountLocal = spec.GetWheelMountLocalPosition(idx).ToUnity();
                Vector3 mountWorld = chassisPos + (chassisRot * mountLocal);

                _wheels[i].PreviousCompressionMeters = _wheels[i].CompressionMeters;

                if (dmg.IsWheelDetached(idx))
                {
                    _wheels[i].IsGrounded = false;
                    _wheels[i].CompressionMeters = 0.0;
                    _wheels[i].CompressionVelocityMps = 0.0;
                    _wheels[i].NormalLoadNewton = 0.0;
                    _wheels[i].ContactPointWorld = mountWorld.ToCore();
                    _wheels[i].ContactNormalWorld = Vec3.Up;
                    _wheels[i].WheelCenterWorld = mountWorld.ToCore();
                    _wheels[i].SurfaceFrictionScale = 1.0;
                    _springDamperLoads[i] = 0.0;
                    continue;
                }

                if (TryRaycastWheelGround(mountWorld, chassisDown, (float)maxCastDist, out RaycastHit bestHit))
                {
                    double springLength = MathUtil.Clamp(
                        bestHit.distance - spec.WheelRadiusMeters,
                        minSpringLen,
                        setup.SuspensionRestLengthMeters);

                    double compression = System.Math.Max(0.0, setup.SuspensionRestLengthMeters - springLength);
                    double compVel = MathUtil.Clamp(
                        (compression - _wheels[i].PreviousCompressionMeters) / fixedDt,
                        -18.0,
                        18.0);

                    double springK = isFront ? setup.FrontSpringRateNPerM : setup.RearSpringRateNPerM;
                    double damperC = isFront ? setup.FrontDamperNSecPerM : setup.RearDamperNSecPerM;
                    double effectiveDamper = compVel >= 0.0 ? damperC : damperC * 1.25;

                    double rawForce = compression * springK + compVel * effectiveDamper;
                    double normalCos = System.Math.Max(0.25, Vector3.Dot(bestHit.normal, chassisUp));

                    double surfaceFriction = 1.0;
                    if (bestHit.collider.TryGetComponent(out UnitySurfaceGripTag gripTag))
                    {
                        surfaceFriction = gripTag.surfaceFrictionScale;
                    }
                    else
                    {
                        UnitySurfaceGripTag parentTag = bestHit.collider.GetComponentInParent<UnitySurfaceGripTag>();
                        if (parentTag != null)
                            surfaceFriction = parentTag.surfaceFrictionScale;
                    }

                    _wheels[i].IsGrounded = true;
                    _wheels[i].CompressionMeters = compression;
                    _wheels[i].CompressionVelocityMps = compVel;
                    _wheels[i].ContactPointWorld = bestHit.point.ToCore();
                    _wheels[i].ContactNormalWorld = bestHit.normal.ToCore().Normalized();
                    _wheels[i].WheelCenterWorld = (mountWorld + chassisDown * (float)springLength).ToCore();
                    _wheels[i].SurfaceFrictionScale = surfaceFriction;
                    _springDamperLoads[i] = System.Math.Max(0.0, rawForce * normalCos);
                }
                else
                {
                    _wheels[i].IsGrounded = false;
                    _wheels[i].CompressionMeters = System.Math.Max(0.0, _wheels[i].PreviousCompressionMeters - 1.2 * fixedDt);
                    _wheels[i].CompressionVelocityMps = (_wheels[i].CompressionMeters - _wheels[i].PreviousCompressionMeters) / fixedDt;
                    _wheels[i].NormalLoadNewton = 0.0;
                    _wheels[i].ContactPointWorld = (mountWorld + chassisDown * (float)maxCastDist).ToCore();
                    _wheels[i].ContactNormalWorld = Vec3.Up;
                    _wheels[i].WheelCenterWorld = (mountWorld + chassisDown * (float)(setup.SuspensionRestLengthMeters - _wheels[i].CompressionMeters)).ToCore();
                    _wheels[i].SurfaceFrictionScale = 1.0;
                    _springDamperLoads[i] = 0.0;
                }
            }

            ApplyAxleAntiRollAndCommitNormalLoads(0, 1, setup.FrontAntiRollStiffnessNPerM);
            ApplyAxleAntiRollAndCommitNormalLoads(2, 3, setup.RearAntiRollStiffnessNPerM);
        }

        private bool TryRaycastWheelGround(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit bestHit)
        {
            int hitCount = Physics.RaycastNonAlloc(
                origin,
                direction,
                _raycastHits,
                maxDistance,
                SuspensionRaycastMask,
                QueryTriggerInteraction.Ignore);

            bool found = false;
            float bestDist = float.PositiveInfinity;
            bestHit = default;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _raycastHits[i];
                Collider col = hit.collider;
                if (col == null || col == _collider || hit.rigidbody == _rb)
                    continue;
                if (col.gameObject.layer == IgnoreRaycastLayer)
                    continue;
                if (col.GetComponentInParent<VehicleDebrisMarker>() != null)
                    continue;

                if (hit.distance < bestDist)
                {
                    bestDist = hit.distance;
                    bestHit = hit;
                    found = true;
                }
            }

            return found;
        }

        private void ApplyAxleAntiRollAndCommitNormalLoads(int leftIndex, int rightIndex, double arbStiffness)
        {
            double arbTransfer = 0.0;
            if (_wheels[leftIndex].IsGrounded || _wheels[rightIndex].IsGrounded)
            {
                arbTransfer = (_wheels[leftIndex].CompressionMeters - _wheels[rightIndex].CompressionMeters) * arbStiffness;
            }

            double fzLeft = _wheels[leftIndex].IsGrounded ? System.Math.Max(0.0, _springDamperLoads[leftIndex] + arbTransfer) : 0.0;
            double fzRight = _wheels[rightIndex].IsGrounded ? System.Math.Max(0.0, _springDamperLoads[rightIndex] - arbTransfer) : 0.0;

            _wheels[leftIndex].NormalLoadNewton = fzLeft;
            _wheels[rightIndex].NormalLoadNewton = fzRight;

            if (fzLeft > 0.0)
            {
                _rb.AddForceAtPosition(
                    (_wheels[leftIndex].ContactNormalWorld * fzLeft).ToUnity(),
                    _wheels[leftIndex].ContactPointWorld.ToUnity(),
                    ForceMode.Force);
            }

            if (fzRight > 0.0)
            {
                _rb.AddForceAtPosition(
                    (_wheels[rightIndex].ContactNormalWorld * fzRight).ToUnity(),
                    _wheels[rightIndex].ContactPointWorld.ToUnity(),
                    ForceMode.Force);
            }
        }

        private void DistributeAxleTorquesAndInertia(
            in VehicleSpec spec,
            in PhysicsProfile profile,
            in PowertrainState pt,
            double frontAxleBrakeTorqueNm,
            double rearAxleBrakeTorqueNm,
            double fixedDt)
        {
            // U-01 (T3-3): reflected engine inertia follows the drivetrain layout exactly like the core
            // PowertrainAndBrakeSolver (RWD: rear only; FWD/AWD: split by FrontTorqueShare).
            double gearRatio = GetTotalGearRatio(_simulation.Setup, pt.CurrentGear);
            double reflectedPerDrivenWheel = (pt.CurrentGear != 0 && pt.ClutchEngagement > 1e-3)
                ? 0.5 * pt.ClutchEngagement * spec.EngineInertiaKgM2 * gearRatio * gearRatio
                : 0.0;
            double frontShare = spec.Drivetrain == DrivetrainLayout.RearWheelDrive ? 0.0 : spec.FrontTorqueShare;

            _effectiveWheelInertia[0] = spec.WheelRotationalInertiaKgM2 + reflectedPerDrivenWheel * frontShare;
            _effectiveWheelInertia[1] = spec.WheelRotationalInertiaKgM2 + reflectedPerDrivenWheel * frontShare;
            _effectiveWheelInertia[2] = spec.WheelRotationalInertiaKgM2 + reflectedPerDrivenWheel * (1.0 - frontShare);
            _effectiveWheelInertia[3] = spec.WheelRotationalInertiaKgM2 + reflectedPerDrivenWheel * (1.0 - frontShare);

            // U-01 (T3-3): use the per-wheel drive torque the core solver already split (center split + per-axle LSD)
            // instead of re-deriving a rear-only LSD here. For RWD this is the identical expression the old Unity
            // path computed (same wheel speeds, same LSD constants), so RS-30T / GT-50 behaviour is unchanged.
            _driveTorquesNm[0] = _simulation.GetLastDriveTorqueNm(WheelIndex.FrontLeft);
            _driveTorquesNm[1] = _simulation.GetLastDriveTorqueNm(WheelIndex.FrontRight);
            _driveTorquesNm[2] = _simulation.GetLastDriveTorqueNm(WheelIndex.RearLeft);
            _driveTorquesNm[3] = _simulation.GetLastDriveTorqueNm(WheelIndex.RearRight);

            _brakeTorquesNm[0] = 0.5 * frontAxleBrakeTorqueNm;
            _brakeTorquesNm[1] = 0.5 * frontAxleBrakeTorqueNm;
            _brakeTorquesNm[2] = 0.5 * rearAxleBrakeTorqueNm;
            _brakeTorquesNm[3] = 0.5 * rearAxleBrakeTorqueNm;

            if (profile.EnableThermalSimulation)
            {
                double airSpeedAbs = _rb.linearVelocity.magnitude;
                for (int i = 0; i < 4; i++)
                {
                    double brakePower = _brakeTorquesNm[i] * System.Math.Abs(_wheels[i].AngularVelocityRadPerSec);
                    double brakeHeating = brakePower * 0.00042 * profile.ThermalAccumulationScale;
                    double brakeCooling = (0.035 + 0.0055 * airSpeedAbs) * (_wheels[i].BrakeTemperatureCelsius - BrakeThermostatAmbientC);
                    _wheels[i].BrakeTemperatureCelsius = MathUtil.Clamp(
                        _wheels[i].BrakeTemperatureCelsius + (brakeHeating - brakeCooling) * fixedDt,
                        BrakeThermostatAmbientC,
                        900.0);
                }
            }
        }

        private void StepTireForcesAndWheelSpin(
            in VehicleSpec spec,
            in VehicleSetup setup,
            in PhysicsProfile profile,
            in VehicleInputFrame effectiveInput,
            Vector3 chassisPos,
            Quaternion chassisRot,
            in Quat chassisCoreRot,
            Vector3 chassisForward,
            double fixedDt)
        {
            int substeps = Mathf.Clamp(Mathf.CeilToInt((float)(fixedDt / (1.0 / 120.0))), 1, 4);
            double subDt = fixedDt / substeps;

            Vec3 rbWorldCom = (chassisPos + (chassisRot * _rb.centerOfMass)).ToCore();
            Vec3 baseLinVel = _rb.linearVelocity.ToCore();
            Vec3 baseAngVel = _rb.angularVelocity.ToCore();
            Vec3 fwdCore = chassisForward.ToCore();

            double totalMassKg = System.Math.Max(1.0, _rb.mass);
            Vec3 invInertiaLocal = new Vec3(
                1.0 / System.Math.Max(1.0, _rb.inertiaTensor.x),
                1.0 / System.Math.Max(1.0, _rb.inertiaTensor.y),
                1.0 / System.Math.Max(1.0, _rb.inertiaTensor.z));

            double brakeOrHandbrake = System.Math.Max(effectiveInput.Brake, effectiveInput.Handbrake);
            double retention = MathUtil.Clamp(profile.PostPeakGripRetention, 0.50, 0.98);

            for (int i = 0; i < 4; i++)
            {
                _substepForceSums[i] = Vec3.Zero;
                _substepLongForceSums[i] = 0.0;
                _substepLatForceSums[i] = 0.0;
            }

            Vec3 accumVelDelta = Vec3.Zero;
            Vec3 accumAngVelDelta = Vec3.Zero;

            for (int s = 0; s < substeps; s++)
            {
                Vec3 stepNetForce = Vec3.Zero;
                Vec3 stepNetTorque = Vec3.Zero;
                Vec3 currentLinVel = baseLinVel + accumVelDelta;
                Vec3 currentAngVel = baseAngVel + accumAngVelDelta;

                for (int i = 0; i < 4; i++)
                {
                    bool isFront = i < 2;
                    double wheelInertia = System.Math.Max(spec.WheelRotationalInertiaKgM2, _effectiveWheelInertia[i]);
                    ref WheelDynamicState w = ref _wheels[i];

                    if (!w.IsGrounded || w.NormalLoadNewton <= 1e-3)
                    {
                        w.AngularVelocityRadPerSec += (_driveTorquesNm[i] / wheelInertia) * subDt;
                        double freeBrakeStep = (_brakeTorquesNm[i] / wheelInertia) * subDt;
                        w.AngularVelocityRadPerSec = MathUtil.MoveTowards(w.AngularVelocityRadPerSec, 0.0, freeBrakeStep);
                        w.RotationAngleRadians += w.AngularVelocityRadPerSec * subDt;
                        w.LongitudinalSlipRatio = 0.0;
                        w.LateralSlipAngleRadians = 0.0;
                        w.LongitudinalForceNewton = 0.0;
                        w.LateralForceNewton = 0.0;
                        w.TireSlipIntensityNormalized = 0.0;
                        CoolTireInAir(ref w, in profile, subDt);
                        continue;
                    }

                    Vec3 normal = w.ContactNormalWorld;
                    Vec3 fwdOnPlane = Vec3.ProjectOnPlane(fwdCore, normal).Normalized();
                    if (fwdOnPlane.LengthSquared <= MathUtil.Epsilon)
                        fwdOnPlane = Vec3.Forward;
                    Vec3 rightOnPlane = Vec3.Cross(normal, fwdOnPlane).Normalized();

                    double cosS = System.Math.Cos(w.SteerAngleRadians);
                    double sinS = System.Math.Sin(w.SteerAngleRadians);
                    Vec3 wheelFwd = (fwdOnPlane * cosS + rightOnPlane * sinS).Normalized();
                    Vec3 wheelRight = (rightOnPlane * cosS - fwdOnPlane * sinS).Normalized();

                    Vec3 rContact = w.ContactPointWorld - rbWorldCom;
                    Vec3 vContact = currentLinVel + Vec3.Cross(currentAngVel, rContact);
                    double vLong = Vec3.Dot(vContact, wheelFwd);
                    double vLat = Vec3.Dot(vContact, wheelRight);

                    w.AngularVelocityRadPerSec += (_driveTorquesNm[i] / wheelInertia) * subDt;

                    double rimSpeed = w.AngularVelocityRadPerSec * spec.WheelRadiusMeters;
                    double vDenomLong = System.Math.Max(System.Math.Abs(vLong), 1.6);
                    double vDenomLat = System.Math.Max(System.Math.Abs(vLong), 2.0);

                    double kappa = (rimSpeed - vLong) / vDenomLong;
                    double alpha = System.Math.Atan2(-vLat, vDenomLat);

                    w.LongitudinalSlipRatio = kappa;
                    w.LateralSlipAngleRadians = alpha;

                    double loadDeltaRatio = (w.NormalLoadNewton - spec.NominalCornerLoadNewton) / spec.NominalCornerLoadNewton;
                    double loadMuFactor = MathUtil.Clamp(1.0 - spec.TireLoadSensitivity * loadDeltaRatio, 0.65, 1.18);

                    double camberDeg = isFront ? setup.FrontCamberDegrees : setup.RearCamberDegrees;
                    double camberFactor = 1.0 + MathUtil.Clamp((-camberDeg) * 0.012, -0.04, 0.035);

                    double thermalGripFactor = EvaluateThermalGripFactor(w.SurfaceTemperatureCelsius, profile.EnableThermalSimulation);
                    double wearGripFactor = profile.EnableWearSimulation
                        ? MathUtil.Clamp(1.0 - 0.32 * w.WearNormalized, 0.55, 1.0)
                        : 1.0;

                    double baseMu = spec.BaseTireFrictionMu * w.SurfaceFrictionScale * loadMuFactor * thermalGripFactor * wearGripFactor;
                    double maxLongForce = baseMu * profile.LongitudinalGripMultiplier * w.NormalLoadNewton;
                    double maxLatForce = baseMu * camberFactor * profile.LateralGripMultiplier * w.NormalLoadNewton;

                    double sx = kappa / PeakKappa;
                    double sy = alpha / PeakAlphaRad;
                    double sCombined = System.Math.Sqrt(sx * sx + sy * sy);

                    double fx = 0.0;
                    double fy = 0.0;
                    if (sCombined > 1e-6)
                    {
                        double curveMag = System.Math.Abs(EvaluateTireCurve(sCombined, dropOffFloor: retention));
                        fx = (sx / sCombined) * curveMag * maxLongForce;

                        double strictCombinedFy = (sy / sCombined) * curveMag * maxLatForce;
                        double pureLatFy = EvaluateTireCurve(sy, dropOffFloor: retention) * maxLatForce;
                        double spinLatRetention = (sx > 0.0) ? MathUtil.Clamp01(profile.WheelspinLateralRetention) : 0.0;
                        fy = MathUtil.Lerp(strictCombinedFy, pureLatFy, spinLatRetention);
                    }

                    if (profile.ArcadeLateralGripBlend > 0.0)
                    {
                        double slipperyScale = ArcadeCarPhysicsPort.ComputeSlipperyLateralScale(in _arcadeTimers, in profile, !isFront);
                        double arcadeFy = ArcadeCarPhysicsPort.ComputeArcadeLateralForceNewton(vLat, totalMassKg, maxLatForce, slipperyScale, subDt);
                        fy = MathUtil.Lerp(fy, arcadeFy, MathUtil.Clamp01(profile.ArcadeLateralGripBlend));
                        fy = MathUtil.Clamp(fy, -maxLatForce, maxLatForce);
                    }

                    double planarSpeed = System.Math.Sqrt(vLong * vLong + vLat * vLat);
                    if (planarSpeed < 0.75 && effectiveInput.Throttle < 0.02)
                    {
                        double holdBlend = 1.0 - (planarSpeed / 0.75);
                        double holdGain = brakeOrHandbrake > 0.05 ? 4800.0 : 1400.0;
                        double maxStopLong = System.Math.Abs(vLong) * (totalMassKg * 0.25) / subDt;
                        double maxStopLat = System.Math.Abs(vLat) * (totalMassKg * 0.25) / subDt;

                        double holdFx = MathUtil.Clamp(-vLong * holdGain, -System.Math.Min(maxLongForce, maxStopLong), System.Math.Min(maxLongForce, maxStopLong));
                        double holdFy = MathUtil.Clamp(-vLat * holdGain, -System.Math.Min(maxLatForce, maxStopLat), System.Math.Min(maxLatForce, maxStopLat));

                        fx = MathUtil.Lerp(fx, holdFx, holdBlend);
                        fy = MathUtil.Lerp(fy, holdFy, holdBlend);
                    }

                    {
                        double exLong = System.Math.Max(0.0, (System.Math.Abs(kappa) - 0.09) / 0.35);
                        double exLat = System.Math.Max(0.0, (System.Math.Abs(alpha) * MathUtil.Rad2Deg - 4.5) / 14.0);
                        double rawIntensity = 1.0 - (1.0 - MathUtil.Clamp01(exLong)) * (1.0 - MathUtil.Clamp01(exLat));
                        rawIntensity = System.Math.Max(rawIntensity, System.Math.Sqrt(exLong * exLong + exLat * exLat) * 0.85);
                        double speedGate = System.Math.Max(MathUtil.Clamp01(planarSpeed / 2.2), MathUtil.Clamp01(System.Math.Abs(rimSpeed) / 4.0));
                        w.TireSlipIntensityNormalized = MathUtil.Clamp01(rawIntensity * speedGate);
                    }

                    double rollingResistance = -MathUtil.Clamp(vLong, -1.0, 1.0) * (0.014 * w.NormalLoadNewton);
                    double totalLongForce = fx + rollingResistance;

                    Vec3 worldTireForce = wheelFwd * totalLongForce + wheelRight * fy;
                    _substepForceSums[i] += worldTireForce;
                    _substepLongForceSums[i] += totalLongForce;
                    _substepLatForceSums[i] += fy;

                    stepNetForce += worldTireForce;
                    Vec3 appPoint = w.ContactPointWorld + (w.WheelCenterWorld - w.ContactPointWorld) * TireForceHubBlend;
                    stepNetTorque += Vec3.Cross(appPoint - rbWorldCom, worldTireForce);

                    double roadReactionTorque = -fx * spec.WheelRadiusMeters;
                    w.AngularVelocityRadPerSec += (roadReactionTorque / wheelInertia) * subDt;

                    double brakeStepRad = (_brakeTorquesNm[i] / wheelInertia) * subDt;
                    w.AngularVelocityRadPerSec = MathUtil.MoveTowards(w.AngularVelocityRadPerSec, 0.0, brakeStepRad);

                    if (System.Math.Abs(_driveTorquesNm[i]) < 5.0 && _brakeTorquesNm[i] < 5.0)
                    {
                        double freeRollOmega = vLong / spec.WheelRadiusMeters;
                        w.AngularVelocityRadPerSec = MathUtil.Lerp(w.AngularVelocityRadPerSec, freeRollOmega, MathUtil.Clamp01(12.0 * subDt));
                    }

                    w.RotationAngleRadians += w.AngularVelocityRadPerSec * subDt;

                    double slipSpeedLong = System.Math.Abs(rimSpeed - vLong);
                    double slipPowerWatts = System.Math.Abs(fx) * slipSpeedLong + System.Math.Abs(fy) * System.Math.Abs(vLat);
                    UpdateTireThermalAndWear(ref w, in profile, slipPowerWatts, System.Math.Abs(vLong), subDt);
                }

                accumVelDelta += (stepNetForce / totalMassKg) * subDt;
                Vec3 localTau = chassisCoreRot.InverseRotate(stepNetTorque);
                Vec3 localAlpha = new Vec3(
                    localTau.X * invInertiaLocal.X,
                    localTau.Y * invInertiaLocal.Y,
                    localTau.Z * invInertiaLocal.Z);
                accumAngVelDelta += chassisCoreRot.Rotate(localAlpha) * subDt;
            }

            double invSubsteps = 1.0 / substeps;
            for (int i = 0; i < 4; i++)
            {
                if (!_wheels[i].IsGrounded || _wheels[i].NormalLoadNewton <= 1e-3)
                    continue;

                _wheels[i].LongitudinalForceNewton = _substepLongForceSums[i] * invSubsteps;
                _wheels[i].LateralForceNewton = _substepLatForceSums[i] * invSubsteps;

                Vec3 avgForce = _substepForceSums[i] * invSubsteps;
                Vec3 appPoint = _wheels[i].ContactPointWorld + (_wheels[i].WheelCenterWorld - _wheels[i].ContactPointWorld) * TireForceHubBlend;
                _rb.AddForceAtPosition(avgForce.ToUnity(), appPoint.ToUnity(), ForceMode.Force);
            }
        }

        private void ApplyYawStabilityAssist(
            in VehicleSpec spec,
            in PhysicsProfile profile,
            in VehicleInputFrame effectiveInput,
            Quaternion chassisRot,
            Vector3 chassisUp)
        {
            if (profile.YawStabilityAssistGain <= 0.0)
                return;

            bool rearGrounded = _wheels[2].IsGrounded || _wheels[3].IsGrounded;
            if (!rearGrounded)
                return;

            Quaternion invRot = Quaternion.Inverse(chassisRot);
            Vector3 localVel = invRot * _rb.linearVelocity;
            if (localVel.z <= 4.0f)
                return;

            double maxSteerRad = spec.MaxSteerAngleDegrees * MathUtil.Deg2Rad;
            double neutralDesiredYawRate =
                (localVel.z / spec.WheelbaseMeters) * System.Math.Tan(effectiveInput.Steer * maxSteerRad * 0.65);

            Vector3 localOmega = invRot * _rb.angularVelocity;
            double actualYawRate = localOmega.y;

            double overRotation = 0.0;
            if (actualYawRate > 0.0 && actualYawRate > System.Math.Max(0.0, neutralDesiredYawRate))
                overRotation = actualYawRate - System.Math.Max(0.0, neutralDesiredYawRate);
            else if (actualYawRate < 0.0 && actualYawRate < System.Math.Min(0.0, neutralDesiredYawRate))
                overRotation = actualYawRate - System.Math.Min(0.0, neutralDesiredYawRate);

            double sideslipRad = System.Math.Atan2(localVel.x, localVel.z);
            double deadzoneRad = profile.YawStabilityDeadzoneDeg * MathUtil.Deg2Rad;
            if (deadzoneRad > 0.0)
                sideslipRad = System.Math.Sign(sideslipRad) * System.Math.Max(0.0, System.Math.Abs(sideslipRad) - deadzoneRad);

            double stabilizingYawTorque = profile.YawStabilityAssistGain * (sideslipRad * 1.45 - overRotation * 0.90);
            stabilizingYawTorque = MathUtil.Clamp(stabilizingYawTorque, -16500.0, 16500.0);
            _rb.AddTorque(chassisUp * (float)stabilizingYawTorque, ForceMode.Force);
        }

        private void ApplyAerodynamics(
            in VehicleSpec spec,
            in Quat chassisCoreRot,
            Quaternion chassisRot,
            Vector3 chassisUp,
            bool allAirborne)
        {
            Vec3 vel = _rb.linearVelocity.ToCore();
            double speedSq = vel.LengthSquared;
            if (speedSq <= 1e-4)
                return;

            double speed = System.Math.Sqrt(speedSq);
            Vec3 velDir = vel / speed;
            double dynamicPressure = 0.5 * RigidBody6Dof.AirDensityKgPerM3 * speedSq;
            Vec3 dragForce = -velDir * (dynamicPressure * spec.FrontalAreaTimesCd);
            _rb.AddForce(dragForce.ToUnity(), ForceMode.Force);

            if (allAirborne)
                return;

            double forwardSpeed = System.Math.Max(0.0, Vec3.Dot(vel, chassisCoreRot.Forward));
            double aeroPressureFwd = 0.5 * RigidBody6Dof.AirDensityKgPerM3 * forwardSpeed * forwardSpeed;
            Vector3 downDir = -chassisUp;
            float halfWb = (float)(spec.WheelbaseMeters * 0.5);

            Vector3 frontAeroPoint = _rb.position + (chassisRot * new Vector3(0f, 0f, halfWb));
            Vector3 rearAeroPoint = _rb.position + (chassisRot * new Vector3(0f, 0f, -halfWb));

            _rb.AddForceAtPosition(downDir * (float)(aeroPressureFwd * spec.FrontDownforceAreaTimesCl), frontAeroPoint, ForceMode.Force);
            _rb.AddForceAtPosition(downDir * (float)(aeroPressureFwd * spec.RearDownforceAreaTimesCl), rearAeroPoint, ForceMode.Force);
        }

        private void ApplyInFlightStabilization(
            in PhysicsProfile profile,
            Quaternion chassisRot,
            Vector3 chassisUp,
            double fixedDt)
        {
            Vector3 levelAxis = Vector3.Cross(chassisUp, Vector3.up);
            _rb.AddTorque(levelAxis * (float)(profile.FlightStabilizationGain * _rb.mass), ForceMode.Force);

            if (profile.FlightAngularDamping > 0.0)
            {
                Quaternion invRot = Quaternion.Inverse(chassisRot);
                Vector3 localOmega = invRot * _rb.angularVelocity;
                float damp = Mathf.Clamp01((float)(profile.FlightAngularDamping * fixedDt));
                localOmega.x *= (1f - damp);
                localOmega.z *= (1f - damp);
                _rb.angularVelocity = chassisRot * localOmega;
            }
        }

        private void UpdateWheelVisualTransforms(Vector3 chassisPos, Quaternion chassisRot)
        {
            if (_simulation == null)
                return;

            VehicleSpec spec = _simulation.Spec;
            VehicleSetup setup = _simulation.Setup;
            VehicleDamageSnapshot dmg = _simulation.DamageSnapshot;

            for (int i = 0; i < 4; i++)
            {
                Transform wheelTf = _wheelTransforms[i];
                if (wheelTf == null)
                    continue;

                WheelIndex idx = (WheelIndex)i;
                if (dmg.IsWheelDetached(idx))
                    continue;

                Vector3 mountLocal = spec.GetWheelMountLocalPosition(idx).ToUnity();
                float springLength = (float)MathUtil.Clamp(
                    setup.SuspensionRestLengthMeters - _wheels[i].CompressionMeters,
                    setup.SuspensionRestLengthMeters - setup.SuspensionMaxTravelMeters,
                    setup.SuspensionRestLengthMeters);

                Vector3 worldCenter = chassisPos + (chassisRot * (mountLocal + Vector3.down * springLength));
                Quaternion steerRot = Quaternion.AngleAxis((float)(_wheels[i].SteerAngleRadians * MathUtil.Rad2Deg), Vector3.up);
                Quaternion spinRot = Quaternion.AngleAxis((float)(_wheels[i].RotationAngleRadians * MathUtil.Rad2Deg), Vector3.right);
                Quaternion worldRot = chassisRot * steerRot * spinRot;

                wheelTf.SetPositionAndRotation(worldCenter, worldRot);
            }
        }

        private WheelVisualPose BuildWheelVisualPose(
            int index,
            in VehicleSpec spec,
            in VehicleSetup setup,
            in Vec3 chassisPos,
            in Quat chassisRot)
        {
            ref WheelDynamicState w = ref _wheels[index];
            Quat steerRot = Quat.FromAxisAngle(Vec3.Up, w.SteerAngleRadians);
            Quat spinRot = Quat.FromAxisAngle(Vec3.Right, w.RotationAngleRadians);
            Quat worldWheelRot = chassisRot * steerRot * spinRot;
            Vec3 center = w.WheelCenterWorld.LengthSquared > 0.0
                ? w.WheelCenterWorld
                : chassisPos + chassisRot.Rotate(
                    spec.GetWheelMountLocalPosition((WheelIndex)index) + new Vec3(0.0, -setup.SuspensionRestLengthMeters, 0.0));
            return new WheelVisualPose(in center, in worldWheelRot, w.CompressionMeters);
        }

        private static double GetTotalGearRatio(in VehicleSetup setup, int gear)
        {
            if (gear == -1)
                return setup.ReverseGearRatio * setup.FinalDriveRatio;
            if (gear <= 0 || gear > setup.ForwardGearRatios.Length)
                return 0.0;
            return setup.ForwardGearRatios[gear - 1] * setup.FinalDriveRatio;
        }

        private static double EvaluateTireCurve(double normalizedSlip, double dropOffFloor)
        {
            double absS = System.Math.Abs(normalizedSlip);
            double sign = normalizedSlip >= 0.0 ? 1.0 : -1.0;

            if (absS <= 1.0)
            {
                double u = absS;
                return sign * (u * (2.0 - u));
            }

            double excess = absS - 1.0;
            double decay = dropOffFloor + (1.0 - dropOffFloor) / (1.0 + 0.55 * excess * excess);
            return sign * decay;
        }

        private static double EvaluateThermalGripFactor(double surfaceTempC, bool thermalEnabled)
        {
            if (!thermalEnabled)
                return 1.0;

            double delta = surfaceTempC - OptimalTireTempCelsius;
            if (delta < 0.0)
            {
                double coldPenalty = (delta / 65.0) * (delta / 65.0) * 0.08;
                return MathUtil.Clamp(1.0 - coldPenalty, 0.88, 1.0);
            }

            double hotPenalty = (delta / 45.0) * (delta / 45.0) * 0.16;
            return MathUtil.Clamp(1.0 - hotPenalty, 0.72, 1.0);
        }

        private static void UpdateTireThermalAndWear(
            ref WheelDynamicState w,
            in PhysicsProfile profile,
            double slipPowerWatts,
            double airSpeedMps,
            double dt)
        {
            if (profile.EnableThermalSimulation)
            {
                double heatingDegPerSec = (slipPowerWatts * 0.00055) * profile.ThermalAccumulationScale;
                double convectiveCooling = (0.045 + 0.006 * airSpeedMps) * (w.SurfaceTemperatureCelsius - AmbientTempCelsius);
                double coreExchange = 0.18 * (w.SurfaceTemperatureCelsius - w.CoreTemperatureCelsius);

                w.SurfaceTemperatureCelsius += (heatingDegPerSec - convectiveCooling - coreExchange) * dt;
                w.CoreTemperatureCelsius += (coreExchange * 0.35 - 0.012 * (w.CoreTemperatureCelsius - AmbientTempCelsius)) * dt;
                w.SurfaceTemperatureCelsius = MathUtil.Clamp(w.SurfaceTemperatureCelsius, AmbientTempCelsius, 180.0);
                w.CoreTemperatureCelsius = MathUtil.Clamp(w.CoreTemperatureCelsius, AmbientTempCelsius, 160.0);
            }

            if (profile.EnableWearSimulation && profile.WearRateScale > 0.0)
            {
                double overheatMultiplier = w.SurfaceTemperatureCelsius > 105.0
                    ? 1.0 + (w.SurfaceTemperatureCelsius - 105.0) * 0.03
                    : 1.0;
                double wearDelta = slipPowerWatts * 1.4e-8 * profile.WearRateScale * overheatMultiplier * dt;
                w.WearNormalized = MathUtil.Clamp01(w.WearNormalized + wearDelta);
            }
        }

        private static void CoolTireInAir(ref WheelDynamicState w, in PhysicsProfile profile, double dt)
        {
            if (!profile.EnableThermalSimulation)
                return;
            w.SurfaceTemperatureCelsius -= 0.08 * (w.SurfaceTemperatureCelsius - AmbientTempCelsius) * dt;
        }

        private static Quaternion NormalizeQuaternion(Quaternion q)
        {
            float lenSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (lenSq < 1e-8f)
                return Quaternion.identity;
            float inv = 1f / Mathf.Sqrt(lenSq);
            return new Quaternion(q.x * inv, q.y * inv, q.z * inv, q.w * inv);
        }
    }
}
