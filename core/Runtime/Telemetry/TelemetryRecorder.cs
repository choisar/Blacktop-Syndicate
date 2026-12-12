using System;
using System.Collections.Generic;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Telemetry
{
    /// <summary>
    /// Deterministic observable telemetry recorder sampling VehicleSimulation at fixed tick intervals (AI-01).
    /// </summary>
    public sealed class TelemetryRecorder
    {
        private readonly List<ObservableTelemetrySample> _samples;
        private readonly int _sampleIntervalTicks;
        private readonly int _maxRetainedSamples;
        private readonly double _fixedSimulationRateHz;

        private double _pendingPeakCollisionImpulse;
        private double _maxCollisionImpulse;
        private int _totalWallCollisionEvents;
        private double _lastWallEventTime = -10.0;

        public int SampleCount => _samples.Count;

        public TelemetryRecorder(
            double fixedSimulationRateHz = 120.0,
            int sampleIntervalTicks = 6,
            int maxRetainedSamples = 36000)
        {
            if (fixedSimulationRateHz <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(fixedSimulationRateHz));
            if (sampleIntervalTicks < 1)
                throw new ArgumentOutOfRangeException(nameof(sampleIntervalTicks));
            if (maxRetainedSamples < 16)
                throw new ArgumentOutOfRangeException(nameof(maxRetainedSamples));

            _fixedSimulationRateHz = fixedSimulationRateHz;
            _sampleIntervalTicks = sampleIntervalTicks;
            _maxRetainedSamples = maxRetainedSamples;
            _samples = new List<ObservableTelemetrySample>(1024);
        }

        public void Clear()
        {
            _samples.Clear();
            _pendingPeakCollisionImpulse = 0.0;
            _maxCollisionImpulse = 0.0;
            _totalWallCollisionEvents = 0;
            _lastWallEventTime = -10.0;
        }

        public void ObserveStep(VehicleSimulation simulation)
        {
            if (simulation == null)
                throw new ArgumentNullException(nameof(simulation));

            VehiclePhysicalState state = simulation.CurrentState;
            if (state.LastCollisionImpulseNewtonSec > _pendingPeakCollisionImpulse)
                _pendingPeakCollisionImpulse = state.LastCollisionImpulseNewtonSec;
            if (state.LastCollisionImpulseNewtonSec > _maxCollisionImpulse)
                _maxCollisionImpulse = state.LastCollisionImpulseNewtonSec;

            if (state.LastCollisionImpulseNewtonSec > 1000.0 &&
                (_totalWallCollisionEvents == 0 || state.ElapsedSeconds - _lastWallEventTime >= 0.35))
            {
                _totalWallCollisionEvents++;
                _lastWallEventTime = state.ElapsedSeconds;
            }

            if (state.Tick % _sampleIntervalTicks != 0)
                return;

            if (_samples.Count >= _maxRetainedSamples)
                _samples.RemoveAt(0);

            _samples.Add(new ObservableTelemetrySample(
                state,
                simulation.LastInput,
                simulation.ActiveProfile.ProfileId,
                _pendingPeakCollisionImpulse));
            _pendingPeakCollisionImpulse = 0.0;
        }

        public PlayerObservableTelemetryBundle BuildBundle(VehicleSimulation simulation) =>
            BuildBundle(simulation, new TelemetrySessionContext());

        public PlayerObservableTelemetryBundle BuildBundle(VehicleSimulation simulation, TelemetrySessionContext context)
        {
            if (simulation == null)
                throw new ArgumentNullException(nameof(simulation));

            ObservableSetupSnapshot setupSnapshot = new ObservableSetupSnapshot(simulation.Spec, simulation.Setup);
            ObservableSummaryMetrics summary = ComputeSummary(_samples);
            summary.WallCollisionEventCount = _totalWallCollisionEvents;
            summary.PeakCollisionImpulseNewtonSec = _maxCollisionImpulse;
            summary.FinalStructuralDamagePercent = simulation.CurrentState.CumulativeStructuralDamageNormalized * 100.0;
            List<ObservableTelemetrySample> copiedSamples = new List<ObservableTelemetrySample>(_samples);

            TelemetrySessionContext ctx = context ?? new TelemetrySessionContext();
            string preset = string.IsNullOrWhiteSpace(ctx.VehiclePreset) ? simulation.Spec.VehicleId : ctx.VehiclePreset;

            return new PlayerObservableTelemetryBundle(
                vehicleId: simulation.Spec.VehicleId,
                vehicleDisplayName: simulation.Spec.DisplayName,
                finalPhysicsProfileId: simulation.ActiveProfile.ProfileId,
                fixedSimulationRateHz: _fixedSimulationRateHz,
                sampleIntervalTicks: _sampleIntervalTicks,
                totalElapsedSeconds: simulation.CurrentState.ElapsedSeconds,
                totalDistanceMeters: simulation.CurrentState.CumulativeDistanceMeters,
                setup: setupSnapshot,
                summary: summary,
                samples: copiedSamples,
                sessionId: ctx.SessionId,
                runId: ctx.RunId,
                mode: ctx.Mode,
                vehiclePreset: preset);
        }

        private static ObservableSummaryMetrics ComputeSummary(List<ObservableTelemetrySample> samples)
        {
            ObservableSummaryMetrics m = new ObservableSummaryMetrics();
            for (int i = 0; i < samples.Count; i++)
            {
                ObservableTelemetrySample s = samples[i];
                if (s.SpeedKph > m.PeakSpeedKph) m.PeakSpeedKph = s.SpeedKph;
                if (s.LongitudinalG > m.PeakAccelerationG) m.PeakAccelerationG = s.LongitudinalG;
                if (-s.LongitudinalG > m.PeakBrakingDecelerationG) m.PeakBrakingDecelerationG = -s.LongitudinalG;

                double absLatG = System.Math.Abs(s.LateralG);
                if (absLatG > m.PeakAbsLateralG) m.PeakAbsLateralG = absLatG;
                if (s.EngineRpm > m.PeakEngineRpm) m.PeakEngineRpm = s.EngineRpm;
                if (s.CoolantTempCelsius > m.PeakCoolantTempCelsius) m.PeakCoolantTempCelsius = s.CoolantTempCelsius;

                InspectWheel(s.FrontLeft, ref m);
                InspectWheel(s.FrontRight, ref m);
                InspectWheel(s.RearLeft, ref m);
                InspectWheel(s.RearRight, ref m);

                if (s.RearLeft.LongitudinalSlipRatio > 0.22 || s.RearRight.LongitudinalSlipRatio > 0.22)
                    m.RearWheelspinSampleCount++;

                if (s.BrakeInput > 0.2 && (s.FrontLeft.LongitudinalSlipRatio < -0.22 || s.FrontRight.LongitudinalSlipRatio < -0.22))
                    m.FrontBrakeLockSampleCount++;

                if (s.BrakeInput > 0.2 && (s.RearLeft.LongitudinalSlipRatio < -0.22 || s.RearRight.LongitudinalSlipRatio < -0.22))
                    m.RearBrakeLockSampleCount++;

                if (s.Gear > m.MaxGearReached) m.MaxGearReached = s.Gear;
                double absYaw = System.Math.Abs(s.YawRateDegPerSec);
                if (absYaw > m.PeakAbsYawRateDegPerSec) m.PeakAbsYawRateDegPerSec = absYaw;
                if (s.MaxTireSlipIntensity > m.PeakTireSlipIntensity) m.PeakTireSlipIntensity = s.MaxTireSlipIntensity;
                if (s.MaxTireSlipIntensity >= 0.45) m.HighSlipSampleCount++;
                if (s.Airborne) m.AirborneSampleCount++;
            }

            if (samples.Count > 1)
                m.GearShiftCount = samples[samples.Count - 1].ShiftEventCounter - samples[0].ShiftEventCounter;

            return m;
        }

        private static void InspectWheel(in ObservableWheelSample w, ref ObservableSummaryMetrics m)
        {
            if (w.SurfaceTempCelsius > m.PeakTireSurfaceTempCelsius)
                m.PeakTireSurfaceTempCelsius = w.SurfaceTempCelsius;
            if (w.BrakeTempCelsius > m.PeakBrakeTempCelsius)
                m.PeakBrakeTempCelsius = w.BrakeTempCelsius;
            if (w.WearPercent > m.MaxTireWearPercent)
                m.MaxTireWearPercent = w.WearPercent;
        }
    }
}
