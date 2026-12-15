using System;
using System.Collections.Generic;
using Blacktop.Core.Collision;
using Blacktop.Core.Math;
using Blacktop.Core.Profiles;

namespace Blacktop.Core.Physics
{
    public readonly struct VehicleInputFrame
    {
        public readonly double Throttle;
        public readonly double Brake;
        public readonly double Steer; // -1 Left .. +1 Right
        public readonly double Handbrake;
        public readonly double ClutchDisengage; // 0 Engaged .. 1 Pressed
        public readonly int ManualShiftDelta; // -1 Down, 0 None, +1 Up
        public readonly bool AutoShiftAssist;
        public readonly bool NitrousPressed;
        public readonly bool RequestElectronicAssists;

        public VehicleInputFrame(
            double throttle = 0.0,
            double brake = 0.0,
            double steer = 0.0,
            double handbrake = 0.0,
            double clutchDisengage = 0.0,
            int manualShiftDelta = 0,
            bool autoShiftAssist = true,
            bool nitrousPressed = false,
            bool requestElectronicAssists = true)
        {
            Throttle = MathUtil.Clamp01(throttle);
            Brake = MathUtil.Clamp01(brake);
            Steer = MathUtil.Clamp(steer, -1.0, 1.0);
            Handbrake = MathUtil.Clamp01(handbrake);
            ClutchDisengage = MathUtil.Clamp01(clutchDisengage);
            ManualShiftDelta = System.Math.Sign(manualShiftDelta);
            AutoShiftAssist = autoShiftAssist;
            NitrousPressed = nitrousPressed;
            RequestElectronicAssists = requestElectronicAssists;
        }
    }

    public readonly struct VehiclePhysicalState
    {
        public readonly long Tick;
        public readonly double ElapsedSeconds;
        public readonly double CumulativeDistanceMeters;
        public readonly Vec3 Position;
        public readonly Quat Orientation;
        public readonly Vec3 LinearVelocity;
        public readonly Vec3 AngularVelocity;
        public readonly double SpeedMetersPerSecond;
        public readonly double SpeedKph;
        public readonly double ForwardSpeedMps;
        public readonly double LateralSpeedMps;
        public readonly double LongitudinalG;
        public readonly double LateralG;
        public readonly double YawRateDegPerSec;
        public readonly PowertrainState Powertrain;
        public readonly WheelDynamicState FrontLeft;
        public readonly WheelDynamicState FrontRight;
        public readonly WheelDynamicState RearLeft;
        public readonly WheelDynamicState RearRight;
        public readonly double CumulativeStructuralDamageNormalized;
        public readonly double MaxTireSlipIntensity;
        public readonly double FrontTireSlipIntensity;
        public readonly double RearTireSlipIntensity;
        public readonly double LastCollisionImpulseNewtonSec;
        public readonly bool IsAirborne;
        public readonly VehicleDamageSnapshot Damage;

        public VehiclePhysicalState(
            long tick,
            double elapsedSeconds,
            double cumulativeDistanceMeters,
            in Vec3 position,
            in Quat orientation,
            in Vec3 linearVelocity,
            in Vec3 angularVelocity,
            double speedMps,
            double forwardSpeedMps,
            double lateralSpeedMps,
            double longitudinalG,
            double lateralG,
            double yawRateDegPerSec,
            in PowertrainState powertrain,
            in WheelDynamicState fl,
            in WheelDynamicState fr,
            in WheelDynamicState rl,
            in WheelDynamicState rr,
            double cumulativeStructuralDamageNormalized,
            double frontTireSlipIntensity,
            double rearTireSlipIntensity,
            double lastCollisionImpulseNewtonSec = 0.0,
            VehicleDamageSnapshot damage = default)
        {
            Tick = tick;
            ElapsedSeconds = elapsedSeconds;
            CumulativeDistanceMeters = cumulativeDistanceMeters;
            Position = position;
            Orientation = orientation;
            LinearVelocity = linearVelocity;
            AngularVelocity = angularVelocity;
            SpeedMetersPerSecond = speedMps;
            SpeedKph = speedMps * 3.6;
            ForwardSpeedMps = forwardSpeedMps;
            LateralSpeedMps = lateralSpeedMps;
            LongitudinalG = longitudinalG;
            LateralG = lateralG;
            YawRateDegPerSec = yawRateDegPerSec;
            Powertrain = powertrain;
            FrontLeft = fl;
            FrontRight = fr;
            RearLeft = rl;
            RearRight = rr;
            CumulativeStructuralDamageNormalized = cumulativeStructuralDamageNormalized;
            FrontTireSlipIntensity = frontTireSlipIntensity;
            RearTireSlipIntensity = rearTireSlipIntensity;
            MaxTireSlipIntensity = System.Math.Max(frontTireSlipIntensity, rearTireSlipIntensity);
            LastCollisionImpulseNewtonSec = lastCollisionImpulseNewtonSec;
            IsAirborne = !fl.IsGrounded && !fr.IsGrounded && !rl.IsGrounded && !rr.IsGrounded;
            Damage = damage;
        }

        public WheelDynamicState GetWheel(WheelIndex index)
        {
            switch (index)
            {
                case WheelIndex.FrontLeft: return FrontLeft;
                case WheelIndex.FrontRight: return FrontRight;
                case WheelIndex.RearLeft: return RearLeft;
                case WheelIndex.RearRight: return RearRight;
                default: return FrontLeft;
            }
        }
    }

    public readonly struct WheelVisualPose
    {
        public readonly Vec3 CenterWorld;
        public readonly Quat OrientationWorld;
        public readonly double CompressionMeters;

        public WheelVisualPose(in Vec3 centerWorld, in Quat orientationWorld, double compressionMeters)
        {
            CenterWorld = centerWorld;
            OrientationWorld = orientationWorld;
            CompressionMeters = compressionMeters;
        }
    }

    /// <summary>
    /// Immutable visual snapshot consumed by presentation engines (Unity 6 in MVP) for smooth frame interpolation (ARCH-01).
    /// </summary>
    public readonly struct VehicleVisualSnapshot
    {
        public readonly Vec3 ChassisPosition;
        public readonly Quat ChassisOrientation;
        public readonly WheelVisualPose FrontLeftWheel;
        public readonly WheelVisualPose FrontRightWheel;
        public readonly WheelVisualPose RearLeftWheel;
        public readonly WheelVisualPose RearRightWheel;

        public VehicleVisualSnapshot(
            in Vec3 chassisPosition,
            in Quat chassisOrientation,
            in WheelVisualPose fl,
            in WheelVisualPose fr,
            in WheelVisualPose rl,
            in WheelVisualPose rr)
        {
            ChassisPosition = chassisPosition;
            ChassisOrientation = chassisOrientation;
            FrontLeftWheel = fl;
            FrontRightWheel = fr;
            RearLeftWheel = rl;
            RearRightWheel = rr;
        }

        public static VehicleVisualSnapshot Interpolate(in VehicleVisualSnapshot prev, in VehicleVisualSnapshot curr, double alpha)
        {
            double t = MathUtil.Clamp01(alpha);
            return new VehicleVisualSnapshot(
                Vec3.Lerp(prev.ChassisPosition, curr.ChassisPosition, t),
                Quat.Slerp(prev.ChassisOrientation, curr.ChassisOrientation, t),
                InterpolateWheel(prev.FrontLeftWheel, curr.FrontLeftWheel, t),
                InterpolateWheel(prev.FrontRightWheel, curr.FrontRightWheel, t),
                InterpolateWheel(prev.RearLeftWheel, curr.RearLeftWheel, t),
                InterpolateWheel(prev.RearRightWheel, curr.RearRightWheel, t));
        }

        private static WheelVisualPose InterpolateWheel(in WheelVisualPose a, in WheelVisualPose b, double t) =>
            new WheelVisualPose(
                Vec3.Lerp(a.CenterWorld, b.CenterWorld, t),
                Quat.Slerp(a.OrientationWorld, b.OrientationWorld, t),
                MathUtil.Lerp(a.CompressionMeters, b.CompressionMeters, t));
    }

    /// <summary>
    /// Engine-agnostic Fixed-Timestep single-vehicle causal physics simulation (ARCH-01 / PHYS-01).
    /// </summary>
    public sealed class VehicleSimulation
    {
        public const double DefaultFixedDeltaTime = 1.0 / 120.0;

        private readonly VehicleSpec _spec;
        private readonly VehicleSetup _setup;
        private readonly IWorldCollisionQuery _world;
        private readonly RigidBody6Dof _rigidBody;
        private readonly WheelDynamicState[] _wheels;
        private readonly List<IExternalForceSource> _externalForces = new List<IExternalForceSource>();
        private readonly double[] _driveTorqueScratch = new double[4];
        private readonly double[] _brakeTorqueScratch = new double[4];
        private readonly double[] _effectiveWheelInertiaScratch = new double[4];
        private readonly VehicleDamageModel _damageModel = new VehicleDamageModel();

        private PowertrainState _powertrain;
        private PhysicsProfile _activeProfile;
        private SessionCapabilityFlags _sessionCapabilities;
        private ArcadeHandlingTimers _arcadeTimers;
        private long _tick;
        private double _elapsedSeconds;
        private double _cumulativeDistanceMeters;
        private double _cumulativeDamageNormalized;

        public VehicleSpec Spec => _spec;
        public VehicleSetup Setup => _setup;
        public PhysicsProfile ActiveProfile => _activeProfile;
        public SessionCapabilityFlags SessionCapabilities => _sessionCapabilities;
        public VehicleInputFrame LastInput { get; private set; }
        public VehiclePhysicalState CurrentState { get; private set; }
        public VehicleVisualSnapshot CurrentVisualSnapshot { get; private set; }
        public VehicleDamageSnapshot DamageSnapshot => CurrentState.Damage;
        public double TotalMassKg => _rigidBody.TotalMassKg;

        /// <summary>
        /// Engine drive torque routed to <paramref name="wheel"/> on the most recent powertrain step (T3-3 FWD/RWD/AWD).
        /// External backends (Unity PhysX) can read all four wheels instead of the rear-only total.
        /// </summary>
        public double GetLastDriveTorqueNm(WheelIndex wheel) => _driveTorqueScratch[(int)wheel];
        public Vec3 WorldCenterOfMass => _rigidBody.WorldCenterOfMass;

        public VehicleSimulation(
            VehicleSpec spec,
            VehicleSetup setup,
            PhysicsProfile initialProfile,
            SessionCapabilityFlags sessionCapabilities,
            IWorldCollisionQuery worldCollisionQuery,
            Vec3 initialPosition,
            Quat initialOrientation)
        {
            _spec = spec ?? throw new ArgumentNullException(nameof(spec));
            _setup = (setup ?? throw new ArgumentNullException(nameof(setup))).Clone();
            _activeProfile = initialProfile ?? throw new ArgumentNullException(nameof(initialProfile));
            _sessionCapabilities = sessionCapabilities;
            _world = worldCollisionQuery ?? throw new ArgumentNullException(nameof(worldCollisionQuery));

            _rigidBody = new RigidBody6Dof(_spec, _setup, initialPosition, initialOrientation);
            _wheels = new[]
            {
                WheelDynamicState.CreateInitial(),
                WheelDynamicState.CreateInitial(),
                WheelDynamicState.CreateInitial(),
                WheelDynamicState.CreateInitial()
            };
            _powertrain = PowertrainState.CreateInitial(_spec);

            RefreshStateAndVisualSnapshot();
        }

        /// <summary>
        /// Hot-swaps the active PhysicsProfile while preserving vehicle velocity, wheel spin, RPM, and physical continuity (PHYS-01).
        /// </summary>
        public void SwitchPhysicsProfile(PhysicsProfile newProfile, SessionCapabilityFlags? updatedCapabilities = null)
        {
            _activeProfile = newProfile ?? throw new ArgumentNullException(nameof(newProfile));
            if (updatedCapabilities.HasValue)
                _sessionCapabilities = updatedCapabilities.Value;
        }

        public void ApplyUpdatedSetup(VehicleSetup newSetup)
        {
            if (newSetup == null) throw new ArgumentNullException(nameof(newSetup));
            _setup.FrontSpringRateNPerM = newSetup.FrontSpringRateNPerM;
            _setup.RearSpringRateNPerM = newSetup.RearSpringRateNPerM;
            _setup.FrontDamperNSecPerM = newSetup.FrontDamperNSecPerM;
            _setup.RearDamperNSecPerM = newSetup.RearDamperNSecPerM;
            _setup.SuspensionRestLengthMeters = newSetup.SuspensionRestLengthMeters;
            _setup.SuspensionMaxTravelMeters = newSetup.SuspensionMaxTravelMeters;
            _setup.FrontAntiRollStiffnessNPerM = newSetup.FrontAntiRollStiffnessNPerM;
            _setup.RearAntiRollStiffnessNPerM = newSetup.RearAntiRollStiffnessNPerM;
            _setup.FrontCamberDegrees = newSetup.FrontCamberDegrees;
            _setup.RearCamberDegrees = newSetup.RearCamberDegrees;
            _setup.BrakeBiasFront = newSetup.BrakeBiasFront;
            _setup.FinalDriveRatio = newSetup.FinalDriveRatio;
            _setup.ReverseGearRatio = newSetup.ReverseGearRatio;
            _setup.ForwardGearRatios = (double[])newSetup.ForwardGearRatios.Clone();
            _setup.LsdLockingCoefficient = newSetup.LsdLockingCoefficient;
            _setup.AdditionalMountedMassKg = newSetup.AdditionalMountedMassKg;
            _setup.AdditionalMassLocalOffset = newSetup.AdditionalMassLocalOffset;

            _rigidBody.RecalculateMassProperties(_spec, _setup);
        }

        public void RegisterExternalForceSource(IExternalForceSource source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!_externalForces.Contains(source))
                _externalForces.Add(source);
        }

        public void UnregisterExternalForceSource(IExternalForceSource source) =>
            _externalForces.Remove(source);

        public void ResetVehicle(in Vec3 position, in Quat orientation)
        {
            _rigidBody.ResetPose(position, orientation);
            for (int i = 0; i < 4; i++)
                _wheels[i] = WheelDynamicState.CreateInitial();
            _powertrain = PowertrainState.CreateInitial(_spec);
            _arcadeTimers = default;
            _damageModel.Reset();
            _tick = 0;
            _elapsedSeconds = 0.0;
            _cumulativeDistanceMeters = 0.0;
            _cumulativeDamageNormalized = 0.0;
            RefreshStateAndVisualSnapshot();
        }

        public void ApplyExternalCollisionImpulse(
            in Vec3 worldPoint,
            in Vec3 worldImpulseNewtonSec,
            in Vec3 penetrationPushWorld,
            double damageMultiplier = 1.0)
        {
            _rigidBody.ApplyExternalImpulse(in worldPoint, in worldImpulseNewtonSec, in penetrationPushWorld);

            double impulseMag = worldImpulseNewtonSec.Length;
            if (impulseMag > 2200.0)
            {
                Vec3 localPoint = _rigidBody.Orientation.InverseRotate(worldPoint - _rigidBody.Position);
                Vec3 localNormal = _rigidBody.Orientation.InverseRotate(
                    worldImpulseNewtonSec.LengthSquared > 1e-6 ? worldImpulseNewtonSec.Normalized() : Vec3.Up);
                double scale = _activeProfile.CollisionDamageScale * MathUtil.Clamp01(damageMultiplier);
                _damageModel.ApplyImpact(in localPoint, in localNormal, impulseMag, scale, _spec.ChassisHalfExtents);
                _cumulativeDamageNormalized = System.Math.Max(_cumulativeDamageNormalized, _damageModel.OverallDamageNormalized);
            }

            RefreshStateAndVisualSnapshot();
        }

        public void RestorePersistedCondition(
            double cumulativeDamageNormalized,
            double flWear,
            double frWear,
            double rlWear,
            double rrWear)
        {
            _cumulativeDamageNormalized = MathUtil.Clamp01(cumulativeDamageNormalized);
            _damageModel.RestoreUniformDamage(_cumulativeDamageNormalized);
            _wheels[0].WearNormalized = MathUtil.Clamp01(flWear);
            _wheels[1].WearNormalized = MathUtil.Clamp01(frWear);
            _wheels[2].WearNormalized = MathUtil.Clamp01(rlWear);
            _wheels[3].WearNormalized = MathUtil.Clamp01(rrWear);
            RefreshStateAndVisualSnapshot();
        }

        /// <summary>Applies a tire puncture to one corner (spike strip, T3-5) and refreshes observable state.</summary>
        public void ApplyWheelPuncture(WheelIndex wheel, double severity)
        {
            _damageModel.ApplyWheelPuncture(wheel, severity);
            _cumulativeDamageNormalized = System.Math.Max(_cumulativeDamageNormalized, _damageModel.OverallDamageNormalized);
            RefreshStateAndVisualSnapshot();
        }

        public double GetWheelPunctureSeverity(WheelIndex wheel) => _damageModel.GetPunctureSeverity(wheel);

        public void InjectStructuralDamage(double deltaNormalized)
        {
            _cumulativeDamageNormalized = MathUtil.Clamp01(_cumulativeDamageNormalized + deltaNormalized);
            _damageModel.ApplyUniformDamage(deltaNormalized);
            RefreshStateAndVisualSnapshot();
        }

        /// <summary>
        /// Applies an external collision impact (e.g. from Unity PhysX OnCollisionEnter) directly to the pure C#
        /// zone/subsystem damage model without overwriting external rigid-body kinematics (ARCH-01).
        /// </summary>
        public void ApplyExternalImpactToDamageModel(
            in Vec3 localPoint,
            in Vec3 localNormal,
            double impulseNewtonSec,
            double damageMultiplier = 1.0)
        {
            if (impulseNewtonSec <= 2200.0)
                return;

            double scale = _activeProfile.CollisionDamageScale * MathUtil.Clamp01(damageMultiplier);
            _damageModel.ApplyImpact(in localPoint, in localNormal, impulseNewtonSec, scale, _spec.ChassisHalfExtents);
            _cumulativeDamageNormalized = System.Math.Max(_cumulativeDamageNormalized, _damageModel.OverallDamageNormalized);

            VehiclePhysicalState s = CurrentState;
            CurrentState = new VehiclePhysicalState(
                s.Tick,
                s.ElapsedSeconds,
                s.CumulativeDistanceMeters,
                s.Position,
                s.Orientation,
                s.LinearVelocity,
                s.AngularVelocity,
                s.SpeedMetersPerSecond,
                s.ForwardSpeedMps,
                s.LateralSpeedMps,
                s.LongitudinalG,
                s.LateralG,
                s.YawRateDegPerSec,
                s.Powertrain,
                s.FrontLeft,
                s.FrontRight,
                s.RearLeft,
                s.RearRight,
                _cumulativeDamageNormalized,
                s.FrontTireSlipIntensity,
                s.RearTireSlipIntensity,
                impulseNewtonSec,
                _damageModel.ToSnapshot());
        }

        /// <summary>
        /// Steps the pure C# PowertrainAndBrakeSolver using wheel speeds/slips from an external rigid-body backend
        /// (e.g. Unity PhysX), returning causal rear axle drive torque and front/rear axle brake torques.
        /// </summary>
        public PowertrainState StepExternalPowertrain(
            in VehicleInputFrame input,
            in Vec3 worldVelocity,
            in Quat worldOrientation,
            in WheelDynamicState[] externalWheels,
            double fixedDt,
            out double totalRearDriveTorqueNm,
            out double frontAxleBrakeTorqueNm,
            out double rearAxleBrakeTorqueNm)
        {
            if (externalWheels == null || externalWheels.Length < 4)
                throw new ArgumentException("External wheels array must have length 4.", nameof(externalWheels));

            for (int i = 0; i < 4; i++)
                _wheels[i] = externalWheels[i];

            _rigidBody.LinearVelocity = worldVelocity;
            _rigidBody.Orientation = worldOrientation;

            VehicleDamageSnapshot dmg = _damageModel.ToSnapshot();
            VehicleInputFrame effectiveInput = dmg.IsWrecked
                ? new VehicleInputFrame(
                    throttle: 0.0,
                    brake: System.Math.Max(input.Brake, 0.35),
                    steer: 0.0,
                    handbrake: input.Handbrake,
                    clutchDisengage: 1.0,
                    manualShiftDelta: 0,
                    autoShiftAssist: input.AutoShiftAssist,
                    nitrousPressed: false,
                    requestElectronicAssists: false)
                : input;

            PowertrainAndBrakeSolver.StepPowertrainAndBrakes(
                _spec,
                _setup,
                _activeProfile,
                _sessionCapabilities,
                effectiveInput,
                _rigidBody,
                ref _powertrain,
                _wheels,
                _driveTorqueScratch,
                _brakeTorqueScratch,
                _effectiveWheelInertiaScratch,
                fixedDt,
                dmg.EngineTorqueMultiplier,
                dmg.CoolingDamage);

            totalRearDriveTorqueNm = _driveTorqueScratch[2] + _driveTorqueScratch[3];
            frontAxleBrakeTorqueNm = _brakeTorqueScratch[0] + _brakeTorqueScratch[1];
            rearAxleBrakeTorqueNm = _brakeTorqueScratch[2] + _brakeTorqueScratch[3];
            return _powertrain;
        }

        /// <summary>
        /// Synchronizes observable state and visual snapshots from an external rigid-body physics backend
        /// (e.g. Unity PhysX) so telemetry, audio, diagnostics, and domain services stay seamlessly unified.
        /// </summary>
        public void SyncFromExternalPhysicsBackend(
            in VehiclePhysicalState externalState,
            in VehicleVisualSnapshot externalVisualSnapshot,
            in VehicleInputFrame lastInput,
            in PowertrainState updatedPowertrain)
        {
            _rigidBody.Position = externalState.Position;
            _rigidBody.Orientation = externalState.Orientation;
            _rigidBody.LinearVelocity = externalState.LinearVelocity;
            _rigidBody.AngularVelocity = externalState.AngularVelocity;

            _wheels[0] = externalState.FrontLeft;
            _wheels[1] = externalState.FrontRight;
            _wheels[2] = externalState.RearLeft;
            _wheels[3] = externalState.RearRight;

            _powertrain = updatedPowertrain;
            _tick = externalState.Tick;
            _elapsedSeconds = externalState.ElapsedSeconds;
            _cumulativeDistanceMeters = externalState.CumulativeDistanceMeters;
            _cumulativeDamageNormalized = System.Math.Max(_cumulativeDamageNormalized, externalState.CumulativeStructuralDamageNormalized);

            LastInput = lastInput;
            CurrentState = new VehiclePhysicalState(
                externalState.Tick,
                externalState.ElapsedSeconds,
                externalState.CumulativeDistanceMeters,
                externalState.Position,
                externalState.Orientation,
                externalState.LinearVelocity,
                externalState.AngularVelocity,
                externalState.SpeedMetersPerSecond,
                externalState.ForwardSpeedMps,
                externalState.LateralSpeedMps,
                externalState.LongitudinalG,
                externalState.LateralG,
                externalState.YawRateDegPerSec,
                updatedPowertrain,
                externalState.FrontLeft,
                externalState.FrontRight,
                externalState.RearLeft,
                externalState.RearRight,
                _cumulativeDamageNormalized,
                externalState.FrontTireSlipIntensity,
                externalState.RearTireSlipIntensity,
                externalState.LastCollisionImpulseNewtonSec,
                _damageModel.ToSnapshot());
            CurrentVisualSnapshot = externalVisualSnapshot;
        }

        public VehiclePhysicalState Step(in VehicleInputFrame input, double fixedDt = DefaultFixedDeltaTime)
        {
            if (fixedDt <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(fixedDt), "Fixed timestep must be positive.");

            LastInput = input;

            VehicleDamageSnapshot dmg = _damageModel.ToSnapshot();
            VehicleInputFrame effectiveInput = dmg.IsWrecked
                ? new VehicleInputFrame(
                    throttle: 0.0,
                    brake: System.Math.Max(input.Brake, 0.35),
                    steer: 0.0,
                    handbrake: input.Handbrake,
                    clutchDisengage: 1.0,
                    manualShiftDelta: 0,
                    autoShiftAssist: input.AutoShiftAssist,
                    nitrousPressed: false,
                    requestElectronicAssists: false)
                : input;

            // 1. Gravity & aerodynamic drag/downforce (disable chassis -Up downforce when fully airborne)
            bool allAirborneBeforeStep = !_wheels[0].IsGrounded && !_wheels[1].IsGrounded && !_wheels[2].IsGrounded && !_wheels[3].IsGrounded;
            _rigidBody.ApplyGravityAndAerodynamics(_spec, applyAeroDownforce: !allAirborneBeforeStep);

            // 2. 4-corner suspension raycasts, spring/damper & anti-roll bar normal loads Fz
            SuspensionAndTireSolver.StepSuspension(
                _spec,
                _setup,
                _rigidBody,
                _world,
                _wheels,
                effectiveInput.Steer,
                fixedDt,
                dmg.GetDetachedWheelsBitmask4(),
                dmg.SteeringPullNormalized,
                dmg.SteeringAuthorityMultiplier);

            // Tire deflation from punctures (T3-5 spike strips). No-op unless a puncture was applied.
            for (int i = 0; i < 4; i++)
            {
                double punctureGrip = _damageModel.GetPunctureGripMultiplier((WheelIndex)i);
                if (punctureGrip < 1.0)
                    _wheels[i].SurfaceFrictionScale *= punctureGrip;
            }

            // 3. Powertrain (engine torque curve, clutch, gearbox, LSD, Nitrous, coolant) & friction brakes
            PowertrainAndBrakeSolver.StepPowertrainAndBrakes(
                _spec,
                _setup,
                _activeProfile,
                _sessionCapabilities,
                effectiveInput,
                _rigidBody,
                ref _powertrain,
                _wheels,
                _driveTorqueScratch,
                _brakeTorqueScratch,
                _effectiveWheelInertiaScratch,
                fixedDt,
                dmg.EngineTorqueMultiplier,
                dmg.CoolingDamage);

            // 4. Combined-slip tire forces, load sensitivity, thermal/wear & profile stability parameters
            double brakeOrHandbrake = System.Math.Max(effectiveInput.Brake, effectiveInput.Handbrake);
            SuspensionAndTireSolver.StepTireForcesAndWheelSpin(
                _spec,
                _setup,
                _activeProfile,
                _rigidBody,
                _wheels,
                _driveTorqueScratch,
                _brakeTorqueScratch,
                _effectiveWheelInertiaScratch,
                effectiveInput.Throttle,
                brakeOrHandbrake,
                effectiveInput.Steer,
                fixedDt,
                in _arcadeTimers);

            // 4b. ArcadeCarPhysics (MIT) timers & in-flight roll/pitch leveling stabilization
            bool allAirborne = !_wheels[0].IsGrounded && !_wheels[1].IsGrounded && !_wheels[2].IsGrounded && !_wheels[3].IsGrounded;
            ArcadeCarPhysicsPort.UpdateTimers(ref _arcadeTimers, allAirborne, input.Handbrake > 0.1, in _activeProfile, fixedDt);
            if (allAirborne && _activeProfile.FlightStabilizationGain > 0.0)
                ArcadeCarPhysicsPort.ApplyInFlightStabilization(_rigidBody, in _activeProfile, fixedDt);

            // 5. Extensible external-force hook (harpoons/winches/tethers when enabled by active PhysicsProfile)
            if (_activeProfile.AllowExternalForceAttachments && _externalForces.Count > 0)
            {
                VehiclePhysicalState snapshotBeforeExternal = CurrentState;
                for (int i = 0; i < _externalForces.Count; i++)
                {
                    IExternalForceSource src = _externalForces[i];
                    if (src.IsActive && src.TryComputeForce(snapshotBeforeExternal, fixedDt, out PointForceCommand cmd))
                    {
                        _rigidBody.AddForceAtWorldPoint(cmd.WorldForceNewton, cmd.WorldApplicationPoint);
                    }
                }
            }

            // 6. Symplectic 6-DOF integration & static collision penetration rebound
            Vec3 prevPos = _rigidBody.Position;
            _rigidBody.Integrate(_spec, _world, fixedDt);

            if (_rigidBody.LastCollisionImpulseNewtonSec > 2200.0)
            {
                Vec3 localPoint = _rigidBody.Orientation.InverseRotate(_rigidBody.LastCollisionContactPointWorld - _rigidBody.Position);
                Vec3 localNormal = _rigidBody.Orientation.InverseRotate(_rigidBody.LastCollisionNormalWorld);
                _damageModel.ApplyImpact(
                    in localPoint,
                    in localNormal,
                    _rigidBody.LastCollisionImpulseNewtonSec,
                    _activeProfile.CollisionDamageScale,
                    _spec.ChassisHalfExtents);
                _cumulativeDamageNormalized = System.Math.Max(_cumulativeDamageNormalized, _damageModel.OverallDamageNormalized);
            }

            _tick++;
            _elapsedSeconds += fixedDt;
            _cumulativeDistanceMeters += (_rigidBody.Position - prevPos).Length;

            RefreshStateAndVisualSnapshot();
            return CurrentState;
        }

        private void RefreshStateAndVisualSnapshot()
        {
            Vec3 localVel = _rigidBody.Orientation.InverseRotate(_rigidBody.LinearVelocity);
            Vec3 localAcc = _rigidBody.Orientation.InverseRotate(_rigidBody.LastLinearAccelerationWorld);
            Vec3 localOmega = _rigidBody.Orientation.InverseRotate(_rigidBody.AngularVelocity);

            double speedMps = _rigidBody.LinearVelocity.Length;
            double longG = localAcc.Z / RigidBody6Dof.GravityMps2;
            double latG = localAcc.X / RigidBody6Dof.GravityMps2;
            double yawDegPerSec = localOmega.Y * MathUtil.Rad2Deg;

            VehicleDamageSnapshot dmgSnap = _damageModel.ToSnapshot();
            CurrentState = new VehiclePhysicalState(
                _tick,
                _elapsedSeconds,
                _cumulativeDistanceMeters,
                _rigidBody.Position,
                _rigidBody.Orientation,
                _rigidBody.LinearVelocity,
                _rigidBody.AngularVelocity,
                speedMps,
                localVel.Z,
                localVel.X,
                longG,
                latG,
                yawDegPerSec,
                _powertrain,
                _wheels[0],
                _wheels[1],
                _wheels[2],
                _wheels[3],
                _cumulativeDamageNormalized,
                System.Math.Max(_wheels[0].TireSlipIntensityNormalized, _wheels[1].TireSlipIntensityNormalized),
                System.Math.Max(_wheels[2].TireSlipIntensityNormalized, _wheels[3].TireSlipIntensityNormalized),
                _rigidBody.LastCollisionImpulseNewtonSec,
                dmgSnap);

            CurrentVisualSnapshot = new VehicleVisualSnapshot(
                _rigidBody.Position,
                _rigidBody.Orientation,
                BuildWheelVisualPose(0),
                BuildWheelVisualPose(1),
                BuildWheelVisualPose(2),
                BuildWheelVisualPose(3));
        }

        private WheelVisualPose BuildWheelVisualPose(int index)
        {
            ref WheelDynamicState w = ref _wheels[index];
            Quat steerRot = Quat.FromAxisAngle(Vec3.Up, w.SteerAngleRadians);
            Quat spinRot = Quat.FromAxisAngle(Vec3.Right, w.RotationAngleRadians);
            Quat worldWheelRot = _rigidBody.Orientation * steerRot * spinRot;
            Vec3 center = w.WheelCenterWorld.LengthSquared > 0.0
                ? w.WheelCenterWorld
                : _rigidBody.LocalToWorldPoint(_spec.GetWheelMountLocalPosition((WheelIndex)index) + new Vec3(0.0, -_setup.SuspensionRestLengthMeters, 0.0));
            return new WheelVisualPose(center, worldWheelRot, w.CompressionMeters);
        }
    }
}
