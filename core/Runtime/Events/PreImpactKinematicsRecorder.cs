using System;
using System.Collections.Generic;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;

namespace Blacktop.Core.Events
{
    /// <summary>
    /// Immutable kinematic and driver-input sample retained in the pre-impact ring buffer (ARCH-01).
    /// </summary>
    public readonly struct PreImpactKinematicsSample
    {
        public readonly double ElapsedSeconds;
        public readonly double Throttle;
        public readonly double Brake;
        public readonly double Steer;
        public readonly double SpeedMps;
        public readonly Vec3 Position;
        public readonly Vec3 LinearVelocity;
        public readonly Vec3 Forward;
        public readonly Vec3 Right;

        public PreImpactKinematicsSample(
            double elapsedSeconds,
            double throttle,
            double brake,
            double steer,
            double speedMps,
            in Vec3 position,
            in Vec3 linearVelocity,
            in Vec3 forward,
            in Vec3 right)
        {
            ElapsedSeconds = elapsedSeconds;
            Throttle = throttle;
            Brake = brake;
            Steer = steer;
            SpeedMps = speedMps;
            Position = position;
            LinearVelocity = linearVelocity;
            Forward = forward;
            Right = right;
        }
    }

    /// <summary>
    /// Fixed-capacity pure C# ring buffer recording short-window vehicle inputs and kinematics
    /// prior to a collision so simulation can emit immutable Fact Events without judging fault or intent (ARCH-01).
    /// </summary>
    public sealed class PreImpactKinematicsRecorder
    {
        // [Prototype / Non-Final — ABUSE-DETECTION DEFERRED]
        public const double DefaultWindowSeconds = 1.5;

        // [Prototype / Non-Final — ABUSE-DETECTION DEFERRED]
        public const int DefaultBufferCapacity = 512;

        // [Prototype / Non-Final — ABUSE-DETECTION DEFERRED]
        private const double PrototypeSteerDeadzone = 0.02;

        // [Prototype / Non-Final — ABUSE-DETECTION DEFERRED]
        private const double PrototypeSteerAlignmentThreshold = 1e-4;

        private readonly PreImpactKinematicsSample[] _samples;
        private readonly double _windowSeconds;
        private readonly int _capacity;

        private int _head;
        private int _count;

        public double WindowSeconds => _windowSeconds;
        public int Capacity => _capacity;
        public int Count => _count;

        public PreImpactKinematicsRecorder(
            double windowSeconds = DefaultWindowSeconds,
            int capacity = DefaultBufferCapacity)
        {
            if (windowSeconds <= 0.0 || double.IsNaN(windowSeconds) || double.IsInfinity(windowSeconds))
                throw new ArgumentOutOfRangeException(nameof(windowSeconds), "Window duration must be positive and finite.");
            if (capacity < 2)
                throw new ArgumentOutOfRangeException(nameof(capacity), "Ring buffer capacity must be at least 2.");

            _windowSeconds = windowSeconds;
            _capacity = capacity;
            _samples = new PreImpactKinematicsSample[capacity];
        }

        public void Clear()
        {
            Array.Clear(_samples, 0, _samples.Length);
            _head = 0;
            _count = 0;
        }

        public void Record(in VehiclePhysicalState state, in VehicleInputFrame input)
        {
            if (_count > 0)
            {
                PreImpactKinematicsSample latest = GetSampleAt(_count - 1);
                if (state.ElapsedSeconds < latest.ElapsedSeconds - MathUtil.Epsilon)
                {
                    Clear();
                }
            }

            double cutoff = state.ElapsedSeconds - _windowSeconds - MathUtil.Epsilon;
            while (_count > 0 && _samples[_head].ElapsedSeconds < cutoff)
            {
                _head = (_head + 1) % _capacity;
                _count--;
            }

            PreImpactKinematicsSample sample = new PreImpactKinematicsSample(
                state.ElapsedSeconds,
                input.Throttle,
                input.Brake,
                input.Steer,
                state.SpeedMetersPerSecond,
                state.Position,
                state.LinearVelocity,
                state.Orientation.Forward,
                state.Orientation.Right);

            if (_count == _capacity)
            {
                _samples[_head] = sample;
                _head = (_head + 1) % _capacity;
            }
            else
            {
                int tail = (_head + _count) % _capacity;
                _samples[tail] = sample;
                _count++;
            }
        }

        public IReadOnlyList<PreImpactKinematicsSample> GetSamplesSnapshot()
        {
            if (_count == 0)
                return Array.Empty<PreImpactKinematicsSample>();

            PreImpactKinematicsSample[] snapshot = new PreImpactKinematicsSample[_count];
            for (int i = 0; i < _count; i++)
                snapshot[i] = GetSampleAt(i);
            return snapshot;
        }

        /// <summary>
        /// Summarizes buffered kinematics relative to a collision target without judging intent or mutating domain state (ARCH-01).
        /// </summary>
        public PreImpactKinematicsSummary BuildSummary(
            Vec3 targetPosition,
            Vec3 targetVelocity,
            double relativeImpactSpeedMps)
        {
            double sanitizedRelativeSpeed = double.IsNaN(relativeImpactSpeedMps) || double.IsInfinity(relativeImpactSpeedMps)
                ? 0.0
                : System.Math.Max(0.0, relativeImpactSpeedMps);

            if (_count == 0)
            {
                return new PreImpactKinematicsSummary(
                    windowSeconds: 0.0,
                    averageThrottle: 0.0,
                    averageBrake: 0.0,
                    averageSteer: 0.0,
                    approachSpeedMps: 0.0,
                    relativeImpactSpeedMps: sanitizedRelativeSpeed,
                    steeredTowardTarget: false);
            }

            PreImpactKinematicsSample oldest = GetSampleAt(0);
            PreImpactKinematicsSample newest = GetSampleAt(_count - 1);
            double observedWindowSeconds = System.Math.Max(0.0, newest.ElapsedSeconds - oldest.ElapsedSeconds);

            double throttleSum = 0.0;
            double brakeSum = 0.0;
            double steerSum = 0.0;

            double closingSpeedSum = 0.0;
            int closingSpeedCount = 0;

            double weightedSteerAlignmentSum = 0.0;
            double signedSteerTowardSum = 0.0;
            int steerEvaluationCount = 0;

            for (int i = 0; i < _count; i++)
            {
                PreImpactKinematicsSample sample = GetSampleAt(i);
                throttleSum += sample.Throttle;
                brakeSum += sample.Brake;
                steerSum += sample.Steer;

                Vec3 sampleVelocity = ResolveSampleVelocity(i, in sample);
                Vec3 toTarget = targetPosition - sample.Position;
                if (toTarget.LengthSquared > 1e-8)
                {
                    Vec3 directionToTarget = toTarget.Normalized();
                    double closingSpeed = Vec3.Dot(sampleVelocity - targetVelocity, directionToTarget);
                    closingSpeedSum += closingSpeed;
                    closingSpeedCount++;
                }

                Vec3 horizontalToTarget = new Vec3(
                    targetPosition.X - sample.Position.X,
                    0.0,
                    targetPosition.Z - sample.Position.Z);

                if (horizontalToTarget.LengthSquared > 1e-4)
                {
                    Vec3 horizontalRight = new Vec3(sample.Right.X, 0.0, sample.Right.Z);
                    horizontalRight = horizontalRight.LengthSquared > MathUtil.Epsilon
                        ? horizontalRight.Normalized()
                        : Vec3.Right;

                    double lateralAlignmentSin = Vec3.Dot(horizontalToTarget.Normalized(), horizontalRight);
                    if (System.Math.Abs(lateralAlignmentSin) > 1e-4)
                    {
                        weightedSteerAlignmentSum += sample.Steer * lateralAlignmentSin;
                        signedSteerTowardSum += sample.Steer * System.Math.Sign(lateralAlignmentSin);
                        steerEvaluationCount++;
                    }
                }
            }

            double invCount = 1.0 / _count;
            double averageThrottle = throttleSum * invCount;
            double averageBrake = brakeSum * invCount;
            double averageSteer = steerSum * invCount;

            double approachSpeedMps;
            if (closingSpeedCount > 0)
            {
                approachSpeedMps = System.Math.Max(0.0, closingSpeedSum / closingSpeedCount);
            }
            else
            {
                Vec3 latestVelocity = ResolveSampleVelocity(_count - 1, in newest);
                Vec3 fallbackForward = newest.Forward.LengthSquared > MathUtil.Epsilon ? newest.Forward.Normalized() : Vec3.Forward;
                approachSpeedMps = System.Math.Max(0.0, Vec3.Dot(latestVelocity - targetVelocity, fallbackForward));
            }

            bool steeredTowardTarget = false;
            if (steerEvaluationCount > 0)
            {
                double meanWeightedAlignment = weightedSteerAlignmentSum / steerEvaluationCount;
                double meanSignedSteerToward = signedSteerTowardSum / steerEvaluationCount;
                steeredTowardTarget =
                    meanWeightedAlignment > PrototypeSteerAlignmentThreshold &&
                    meanSignedSteerToward >= PrototypeSteerDeadzone;
            }

            return new PreImpactKinematicsSummary(
                windowSeconds: observedWindowSeconds,
                averageThrottle: averageThrottle,
                averageBrake: averageBrake,
                averageSteer: averageSteer,
                approachSpeedMps: approachSpeedMps,
                relativeImpactSpeedMps: sanitizedRelativeSpeed,
                steeredTowardTarget: steeredTowardTarget);
        }

        private Vec3 ResolveSampleVelocity(int logicalIndex, in PreImpactKinematicsSample sample)
        {
            if (sample.LinearVelocity.LengthSquared > MathUtil.Epsilon)
                return sample.LinearVelocity;

            if (logicalIndex > 0)
            {
                PreImpactKinematicsSample prev = GetSampleAt(logicalIndex - 1);
                double dt = sample.ElapsedSeconds - prev.ElapsedSeconds;
                if (dt > MathUtil.Epsilon)
                {
                    Vec3 delta = sample.Position - prev.Position;
                    if (delta.LengthSquared > MathUtil.Epsilon)
                        return delta / dt;
                }
            }

            Vec3 forward = sample.Forward.LengthSquared > MathUtil.Epsilon ? sample.Forward.Normalized() : Vec3.Forward;
            return forward * sample.SpeedMps;
        }

        private PreImpactKinematicsSample GetSampleAt(int logicalIndex) =>
            _samples[(_head + logicalIndex) % _capacity];
    }
}
