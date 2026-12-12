using System;
using Blacktop.Core.Math;

namespace Blacktop.Core.Physics
{
    public enum WheelIndex
    {
        FrontLeft = 0,
        FrontRight = 1,
        RearLeft = 2,
        RearRight = 3
    }

    /// <summary>
    /// Base physical vehicle specification (mass, dimensions, aero, torque curve, nitrous hardware).
    /// [Prototype / Non-Final — exact production vehicle equations remain DEFERRED under PHYS-MODEL]
    /// </summary>
    public sealed class VehicleSpec
    {
        public string VehicleId { get; }
        public string DisplayName { get; }
        public double BaseMassKg { get; }
        public Vec3 ChassisHalfExtents { get; }
        public Vec3 LocalCenterOfMassOffset { get; }
        public Vec3 PrincipalInertiaKgM2 { get; }
        public double WheelbaseMeters { get; }
        public double FrontTrackWidthMeters { get; }
        public double RearTrackWidthMeters { get; }
        public double WheelMountHeightLocalY { get; }
        public double WheelRadiusMeters { get; }
        public double WheelRotationalInertiaKgM2 { get; }
        public double MaxSteerAngleDegrees { get; }

        // Aerodynamics
        public double FrontalAreaTimesCd { get; }
        public double FrontDownforceAreaTimesCl { get; }
        public double RearDownforceAreaTimesCl { get; }

        // Engine & Nitrous
        public double IdleRpm { get; }
        public double RedlineRpm { get; }
        public double EngineInertiaKgM2 { get; }
        public double EngineFrictionTorqueNmPerKRpm { get; }
        public double[] TorqueCurveRpmPoints { get; }
        public double[] TorqueCurveNmValues { get; }
        public double NitrousBonusTorqueNm { get; }
        public double NitrousCapacitySeconds { get; }
        public double NitrousThermalPowerScale { get; }

        // Brakes & Tires baseline
        public double MaxTotalBrakeTorqueNm { get; }
        public double HandbrakeRearTorqueNm { get; }
        public double BaseTireFrictionMu { get; }
        public double TireLoadSensitivity { get; }
        public double NominalCornerLoadNewton { get; }

        public VehicleSpec(
            string vehicleId,
            string displayName,
            double baseMassKg,
            Vec3 chassisHalfExtents,
            Vec3 localCenterOfMassOffset,
            Vec3 principalInertiaKgM2,
            double wheelbaseMeters,
            double frontTrackWidthMeters,
            double rearTrackWidthMeters,
            double wheelMountHeightLocalY,
            double wheelRadiusMeters,
            double wheelRotationalInertiaKgM2,
            double maxSteerAngleDegrees,
            double frontalAreaTimesCd,
            double frontDownforceAreaTimesCl,
            double rearDownforceAreaTimesCl,
            double idleRpm,
            double redlineRpm,
            double engineInertiaKgM2,
            double engineFrictionTorqueNmPerKRpm,
            double[] torqueCurveRpmPoints,
            double[] torqueCurveNmValues,
            double nitrousBonusTorqueNm,
            double nitrousCapacitySeconds,
            double nitrousThermalPowerScale,
            double maxTotalBrakeTorqueNm,
            double handbrakeRearTorqueNm,
            double baseTireFrictionMu,
            double tireLoadSensitivity,
            double nominalCornerLoadNewton)
        {
            if (torqueCurveRpmPoints == null || torqueCurveNmValues == null ||
                torqueCurveRpmPoints.Length < 2 || torqueCurveRpmPoints.Length != torqueCurveNmValues.Length)
            {
                throw new ArgumentException("Torque curve arrays must have matching lengths >= 2.");
            }

            VehicleId = vehicleId;
            DisplayName = displayName;
            BaseMassKg = baseMassKg;
            ChassisHalfExtents = chassisHalfExtents;
            LocalCenterOfMassOffset = localCenterOfMassOffset;
            PrincipalInertiaKgM2 = principalInertiaKgM2;
            WheelbaseMeters = wheelbaseMeters;
            FrontTrackWidthMeters = frontTrackWidthMeters;
            RearTrackWidthMeters = rearTrackWidthMeters;
            WheelMountHeightLocalY = wheelMountHeightLocalY;
            WheelRadiusMeters = wheelRadiusMeters;
            WheelRotationalInertiaKgM2 = wheelRotationalInertiaKgM2;
            MaxSteerAngleDegrees = maxSteerAngleDegrees;
            FrontalAreaTimesCd = frontalAreaTimesCd;
            FrontDownforceAreaTimesCl = frontDownforceAreaTimesCl;
            RearDownforceAreaTimesCl = rearDownforceAreaTimesCl;
            IdleRpm = idleRpm;
            RedlineRpm = redlineRpm;
            EngineInertiaKgM2 = engineInertiaKgM2;
            EngineFrictionTorqueNmPerKRpm = engineFrictionTorqueNmPerKRpm;
            TorqueCurveRpmPoints = (double[])torqueCurveRpmPoints.Clone();
            TorqueCurveNmValues = (double[])torqueCurveNmValues.Clone();
            NitrousBonusTorqueNm = nitrousBonusTorqueNm;
            NitrousCapacitySeconds = nitrousCapacitySeconds;
            NitrousThermalPowerScale = nitrousThermalPowerScale;
            MaxTotalBrakeTorqueNm = maxTotalBrakeTorqueNm;
            HandbrakeRearTorqueNm = handbrakeRearTorqueNm;
            BaseTireFrictionMu = baseTireFrictionMu;
            TireLoadSensitivity = tireLoadSensitivity;
            NominalCornerLoadNewton = nominalCornerLoadNewton;
        }

        public double EvaluateEnginePeakTorqueNm(double rpm)
        {
            if (rpm <= TorqueCurveRpmPoints[0])
                return TorqueCurveNmValues[0];

            int last = TorqueCurveRpmPoints.Length - 1;
            if (rpm >= TorqueCurveRpmPoints[last])
                return TorqueCurveNmValues[last];

            for (int i = 0; i < last; i++)
            {
                double r0 = TorqueCurveRpmPoints[i];
                double r1 = TorqueCurveRpmPoints[i + 1];
                if (rpm >= r0 && rpm <= r1)
                {
                    double t = (rpm - r0) / (r1 - r0);
                    return MathUtil.Lerp(TorqueCurveNmValues[i], TorqueCurveNmValues[i + 1], t);
                }
            }

            return TorqueCurveNmValues[last];
        }

        public Vec3 GetWheelMountLocalPosition(WheelIndex wheel)
        {
            double halfWb = WheelbaseMeters * 0.5;
            double frontHalfTrack = FrontTrackWidthMeters * 0.5;
            double rearHalfTrack = RearTrackWidthMeters * 0.5;

            switch (wheel)
            {
                case WheelIndex.FrontLeft:
                    return new Vec3(-frontHalfTrack, WheelMountHeightLocalY, halfWb);
                case WheelIndex.FrontRight:
                    return new Vec3(frontHalfTrack, WheelMountHeightLocalY, halfWb);
                case WheelIndex.RearLeft:
                    return new Vec3(-rearHalfTrack, WheelMountHeightLocalY, -halfWb);
                case WheelIndex.RearRight:
                    return new Vec3(rearHalfTrack, WheelMountHeightLocalY, -halfWb);
                default:
                    return Vec3.Zero;
            }
        }
    }

    /// <summary>
    /// Player-adjustable causal engineering setup (suspension, anti-roll bars, gearing, LSD, brake bias, extra mass).
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public sealed class VehicleSetup
    {
        public double FrontSpringRateNPerM { get; set; }
        public double RearSpringRateNPerM { get; set; }
        public double FrontDamperNSecPerM { get; set; }
        public double RearDamperNSecPerM { get; set; }
        public double SuspensionRestLengthMeters { get; set; }
        public double SuspensionMaxTravelMeters { get; set; }
        public double FrontAntiRollStiffnessNPerM { get; set; }
        public double RearAntiRollStiffnessNPerM { get; set; }
        public double FrontCamberDegrees { get; set; }
        public double RearCamberDegrees { get; set; }
        public double BrakeBiasFront { get; set; }
        public double FinalDriveRatio { get; set; }
        public double ReverseGearRatio { get; set; }
        public double[] ForwardGearRatios { get; set; }
        public double LsdLockingCoefficient { get; set; }
        public double AdditionalMountedMassKg { get; set; }
        public Vec3 AdditionalMassLocalOffset { get; set; }

        public VehicleSetup(
            double frontSpringRateNPerM,
            double rearSpringRateNPerM,
            double frontDamperNSecPerM,
            double rearDamperNSecPerM,
            double suspensionRestLengthMeters,
            double suspensionMaxTravelMeters,
            double frontAntiRollStiffnessNPerM,
            double rearAntiRollStiffnessNPerM,
            double frontCamberDegrees,
            double rearCamberDegrees,
            double brakeBiasFront,
            double finalDriveRatio,
            double reverseGearRatio,
            double[] forwardGearRatios,
            double lsdLockingCoefficient,
            double additionalMountedMassKg = 0.0,
            Vec3 additionalMassLocalOffset = default)
        {
            FrontSpringRateNPerM = frontSpringRateNPerM;
            RearSpringRateNPerM = rearSpringRateNPerM;
            FrontDamperNSecPerM = frontDamperNSecPerM;
            RearDamperNSecPerM = rearDamperNSecPerM;
            SuspensionRestLengthMeters = suspensionRestLengthMeters;
            SuspensionMaxTravelMeters = suspensionMaxTravelMeters;
            FrontAntiRollStiffnessNPerM = frontAntiRollStiffnessNPerM;
            RearAntiRollStiffnessNPerM = rearAntiRollStiffnessNPerM;
            FrontCamberDegrees = frontCamberDegrees;
            RearCamberDegrees = rearCamberDegrees;
            BrakeBiasFront = MathUtil.Clamp(brakeBiasFront, 0.30, 0.80);
            FinalDriveRatio = finalDriveRatio;
            ReverseGearRatio = reverseGearRatio;
            ForwardGearRatios = (double[])forwardGearRatios.Clone();
            LsdLockingCoefficient = MathUtil.Clamp01(lsdLockingCoefficient);
            AdditionalMountedMassKg = System.Math.Max(0.0, additionalMountedMassKg);
            AdditionalMassLocalOffset = additionalMassLocalOffset;
        }

        public VehicleSetup Clone() =>
            new VehicleSetup(
                FrontSpringRateNPerM,
                RearSpringRateNPerM,
                FrontDamperNSecPerM,
                RearDamperNSecPerM,
                SuspensionRestLengthMeters,
                SuspensionMaxTravelMeters,
                FrontAntiRollStiffnessNPerM,
                RearAntiRollStiffnessNPerM,
                FrontCamberDegrees,
                RearCamberDegrees,
                BrakeBiasFront,
                FinalDriveRatio,
                ReverseGearRatio,
                ForwardGearRatios,
                LsdLockingCoefficient,
                AdditionalMountedMassKg,
                AdditionalMassLocalOffset);
    }

    /// <summary>
    /// Prototype Phase 1 vehicle catalog (1 RWD turbo street/track coupe).
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public static class PrototypeVehicleCatalog
    {
        public static VehicleSpec CreateEarly2000sTurboCoupeSpec() =>
            new VehicleSpec(
                vehicleId: "proto_coupe_rwd_30t",
                displayName: "Blacktop RS-30T Prototype Coupe",
                baseMassKg: 1420.0,
                chassisHalfExtents: new Vec3(0.92, 0.56, 2.24),
                localCenterOfMassOffset: new Vec3(0.0, -0.08, 0.04),
                principalInertiaKgM2: new Vec3(2350.0, 2240.0, 600.0), // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                wheelbaseMeters: 2.66,
                frontTrackWidthMeters: 1.54,
                rearTrackWidthMeters: 1.56,
                wheelMountHeightLocalY: -0.10,
                wheelRadiusMeters: 0.335,
                wheelRotationalInertiaKgM2: 1.35,
                maxSteerAngleDegrees: 34.0, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                frontalAreaTimesCd: 0.68,
                frontDownforceAreaTimesCl: 0.32,
                rearDownforceAreaTimesCl: 0.44,
                idleRpm: 900.0,
                redlineRpm: 7400.0,
                engineInertiaKgM2: 0.24,
                engineFrictionTorqueNmPerKRpm: 11.5,
                torqueCurveRpmPoints: new[] { 900.0, 2000.0, 3200.0, 4600.0, 5800.0, 6800.0, 7400.0, 7800.0 },
                torqueCurveNmValues: new[] { 225.0, 325.0, 455.0, 510.0, 495.0, 450.0, 385.0, 130.0 }, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                nitrousBonusTorqueNm: 145.0,
                nitrousCapacitySeconds: 10.0,
                nitrousThermalPowerScale: 2.4,
                maxTotalBrakeTorqueNm: 6400.0, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                handbrakeRearTorqueNm: 3200.0, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                baseTireFrictionMu: 1.28, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                tireLoadSensitivity: 0.14,
                nominalCornerLoadNewton: 3500.0);

        public static VehicleSetup CreateBaselineSetup() =>
            new VehicleSetup(
                frontSpringRateNPerM: 36000.0,
                rearSpringRateNPerM: 34000.0,
                frontDamperNSecPerM: 4200.0,
                rearDamperNSecPerM: 4000.0,
                suspensionRestLengthMeters: 0.34,
                suspensionMaxTravelMeters: 0.20,
                frontAntiRollStiffnessNPerM: 14500.0, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                rearAntiRollStiffnessNPerM: 12500.0, // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                frontCamberDegrees: -1.8,
                rearCamberDegrees: -1.2,
                brakeBiasFront: 0.62,
                finalDriveRatio: 3.69,
                reverseGearRatio: -3.20,
                forwardGearRatios: new[] { 3.54, 2.19, 1.54, 1.19, 0.96, 0.79 },
                lsdLockingCoefficient: 0.45);
    }
}
