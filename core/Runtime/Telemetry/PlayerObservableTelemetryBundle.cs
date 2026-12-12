using System.Collections.Generic;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Telemetry
{
    public readonly struct ObservableWheelSample
    {
        public readonly bool Grounded;
        public readonly double NormalLoadNewton;
        public readonly double LongitudinalSlipRatio;
        public readonly double LateralSlipAngleDeg;
        public readonly double SurfaceTempCelsius;
        public readonly double WearPercent;
        public readonly double SuspensionCompressionMm;
        public readonly double BrakeTempCelsius;

        public ObservableWheelSample(in WheelDynamicState w)
        {
            Grounded = w.IsGrounded;
            NormalLoadNewton = w.NormalLoadNewton;
            LongitudinalSlipRatio = w.LongitudinalSlipRatio;
            LateralSlipAngleDeg = w.LateralSlipAngleRadians * MathUtil.Rad2Deg;
            SurfaceTempCelsius = w.SurfaceTemperatureCelsius;
            WearPercent = w.WearNormalized * 100.0;
            SuspensionCompressionMm = w.CompressionMeters * 1000.0;
            BrakeTempCelsius = w.BrakeTemperatureCelsius;
        }
    }

    public readonly struct ObservableTelemetrySample
    {
        public readonly long Tick;
        public readonly double TimeSeconds;
        public readonly string ActiveProfileId;
        public readonly double SpeedKph;
        public readonly double LongitudinalG;
        public readonly double LateralG;
        public readonly double YawRateDegPerSec;
        public readonly double PitchDeg;
        public readonly double RollDeg;
        public readonly double HeadingYawDeg;
        public readonly Vec3 PositionMeters;
        public readonly double EngineRpm;
        public readonly int Gear;
        public readonly double CoolantTempCelsius;
        public readonly double NitrousRemainingSeconds;
        public readonly bool NitrousActive;
        public readonly double ThrottleInput;
        public readonly double BrakeInput;
        public readonly double SteerInput;
        public readonly double HandbrakeInput;
        public readonly ObservableWheelSample FrontLeft;
        public readonly ObservableWheelSample FrontRight;
        public readonly ObservableWheelSample RearLeft;
        public readonly ObservableWheelSample RearRight;

        public ObservableTelemetrySample(
            in VehiclePhysicalState state,
            in VehicleInputFrame input,
            string activeProfileId)
        {
            Tick = state.Tick;
            TimeSeconds = state.ElapsedSeconds;
            ActiveProfileId = activeProfileId;
            SpeedKph = state.SpeedKph;
            LongitudinalG = state.LongitudinalG;
            LateralG = state.LateralG;
            YawRateDegPerSec = state.YawRateDegPerSec;
            PitchDeg = state.Orientation.PitchDegrees;
            RollDeg = state.Orientation.RollDegrees;
            HeadingYawDeg = state.Orientation.YawDegrees;
            PositionMeters = state.Position;
            EngineRpm = state.Powertrain.EngineRpm;
            Gear = state.Powertrain.CurrentGear;
            CoolantTempCelsius = state.Powertrain.CoolantTemperatureCelsius;
            NitrousRemainingSeconds = state.Powertrain.NitrousRemainingSeconds;
            NitrousActive = state.Powertrain.IsNitrousActive;
            ThrottleInput = input.Throttle;
            BrakeInput = input.Brake;
            SteerInput = input.Steer;
            HandbrakeInput = input.Handbrake;
            FrontLeft = new ObservableWheelSample(state.FrontLeft);
            FrontRight = new ObservableWheelSample(state.FrontRight);
            RearLeft = new ObservableWheelSample(state.RearLeft);
            RearRight = new ObservableWheelSample(state.RearRight);
        }
    }

    public sealed class ObservableSetupSnapshot
    {
        public double TotalCurbMassKg { get; }
        public double FrontSpringRateNPerM { get; }
        public double RearSpringRateNPerM { get; }
        public double FrontDamperNSecPerM { get; }
        public double RearDamperNSecPerM { get; }
        public double SuspensionRestLengthMm { get; }
        public double FrontAntiRollStiffnessNPerM { get; }
        public double RearAntiRollStiffnessNPerM { get; }
        public double FrontCamberDeg { get; }
        public double RearCamberDeg { get; }
        public double BrakeBiasFrontPercent { get; }
        public double FinalDriveRatio { get; }
        public double[] ForwardGearRatios { get; }
        public double LsdLockingPercent { get; }

        public ObservableSetupSnapshot(in VehicleSpec spec, in VehicleSetup setup)
        {
            TotalCurbMassKg = spec.BaseMassKg + setup.AdditionalMountedMassKg;
            FrontSpringRateNPerM = setup.FrontSpringRateNPerM;
            RearSpringRateNPerM = setup.RearSpringRateNPerM;
            FrontDamperNSecPerM = setup.FrontDamperNSecPerM;
            RearDamperNSecPerM = setup.RearDamperNSecPerM;
            SuspensionRestLengthMm = setup.SuspensionRestLengthMeters * 1000.0;
            FrontAntiRollStiffnessNPerM = setup.FrontAntiRollStiffnessNPerM;
            RearAntiRollStiffnessNPerM = setup.RearAntiRollStiffnessNPerM;
            FrontCamberDeg = setup.FrontCamberDegrees;
            RearCamberDeg = setup.RearCamberDegrees;
            BrakeBiasFrontPercent = setup.BrakeBiasFront * 100.0;
            FinalDriveRatio = setup.FinalDriveRatio;
            ForwardGearRatios = (double[])setup.ForwardGearRatios.Clone();
            LsdLockingPercent = setup.LsdLockingCoefficient * 100.0;
        }
    }

    public sealed class ObservableSummaryMetrics
    {
        public double PeakSpeedKph { get; set; }
        public double PeakAccelerationG { get; set; }
        public double PeakBrakingDecelerationG { get; set; }
        public double PeakAbsLateralG { get; set; }
        public double PeakEngineRpm { get; set; }
        public double PeakCoolantTempCelsius { get; set; }
        public double PeakTireSurfaceTempCelsius { get; set; }
        public double PeakBrakeTempCelsius { get; set; }
        public double MaxTireWearPercent { get; set; }
        public int RearWheelspinSampleCount { get; set; }
        public int FrontBrakeLockSampleCount { get; set; }
    }

    /// <summary>
    /// Player-observable telemetry and garage setup bundle exported identically to player tools, external AI, and paid in-game AI (AI-01).
    /// Excludes private physics-solver constants and magic multipliers.
    /// [Prototype / Non-Final Schema — finalized sensor list remains DEFERRED under PHYS-MODEL / AI-01]
    /// </summary>
    public sealed class PlayerObservableTelemetryBundle
    {
        public const string PrototypeSchemaVersion = "0.1.0-mvp1-prototype-deferred";

        public string SchemaVersion { get; }
        public string VehicleId { get; }
        public string VehicleDisplayName { get; }
        public string FinalPhysicsProfileId { get; }
        public double FixedSimulationRateHz { get; }
        public int SampleIntervalTicks { get; }
        public double TotalElapsedSeconds { get; }
        public double TotalDistanceMeters { get; }
        public ObservableSetupSnapshot Setup { get; }
        public ObservableSummaryMetrics Summary { get; }
        public IReadOnlyList<ObservableTelemetrySample> Samples { get; }

        public PlayerObservableTelemetryBundle(
            string vehicleId,
            string vehicleDisplayName,
            string finalPhysicsProfileId,
            double fixedSimulationRateHz,
            int sampleIntervalTicks,
            double totalElapsedSeconds,
            double totalDistanceMeters,
            ObservableSetupSnapshot setup,
            ObservableSummaryMetrics summary,
            IReadOnlyList<ObservableTelemetrySample> samples)
        {
            SchemaVersion = PrototypeSchemaVersion;
            VehicleId = vehicleId;
            VehicleDisplayName = vehicleDisplayName;
            FinalPhysicsProfileId = finalPhysicsProfileId;
            FixedSimulationRateHz = fixedSimulationRateHz;
            SampleIntervalTicks = sampleIntervalTicks;
            TotalElapsedSeconds = totalElapsedSeconds;
            TotalDistanceMeters = totalDistanceMeters;
            Setup = setup;
            Summary = summary;
            Samples = samples;
        }
    }
}
