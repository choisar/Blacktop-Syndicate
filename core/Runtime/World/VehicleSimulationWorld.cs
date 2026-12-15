#nullable enable
using System;
using System.Collections.Generic;
using Blacktop.Core.Events;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;

namespace Blacktop.Core.World
{
    public sealed class WorldVehicleEntry
    {
        public string VehicleId { get; }
        public VehicleSimulation Simulation { get; }
        public ActorContext ActorContext { get; set; }
        public PreImpactKinematicsRecorder PreImpactRecorder { get; }
        public double FrontalDamageAttenuation { get; set; }

        public WorldVehicleEntry(
            string vehicleId,
            VehicleSimulation simulation,
            ActorContext actorContext,
            double frontalDamageAttenuation = 1.0)
        {
            if (string.IsNullOrWhiteSpace(vehicleId))
                throw new ArgumentException("VehicleId cannot be null or whitespace.", nameof(vehicleId));

            VehicleId = vehicleId;
            Simulation = simulation ?? throw new ArgumentNullException(nameof(simulation));
            ActorContext = actorContext;
            PreImpactRecorder = new PreImpactKinematicsRecorder();
            FrontalDamageAttenuation = MathUtil.Clamp(frontalDamageAttenuation, 0.1, 1.0);
        }
    }

    /// <summary>
    /// Pure C# multi-vehicle simulation world stepping multiple VehicleSimulation instances on a deterministic
    /// fixed timestep, resolving pairwise V2V collisions, and emitting unidirectional VehicleCollisionFact payloads (ARCH-01).
    /// Never judges fault/intent or mutates domain state directly.
    /// </summary>
    public sealed class VehicleSimulationWorld
    {
        private const double CollisionFactCooldownSeconds = 0.35;
        private const double CollisionFactMinImpulseNewtonSec = 800.0;
        private const double V2VRestitution = 0.22;

        private readonly List<WorldVehicleEntry> _vehicles = new List<WorldVehicleEntry>();
        private readonly Dictionary<string, double> _pairCooldownEndTime = new Dictionary<string, double>(StringComparer.Ordinal);
        private long _nextCollisionFactId;

        public IFactEventBus? FactBus { get; set; }
        public IReadOnlyList<WorldVehicleEntry> Vehicles => _vehicles;

        public VehicleSimulationWorld(IFactEventBus? factBus = null)
        {
            FactBus = factBus;
        }

        public WorldVehicleEntry AddVehicle(
            string vehicleId,
            VehicleSimulation simulation,
            ActorContext actorContext,
            double frontalDamageAttenuation = 1.0)
        {
            if (FindVehicle(vehicleId) != null)
                throw new InvalidOperationException($"Vehicle '{vehicleId}' is already registered in VehicleSimulationWorld.");

            WorldVehicleEntry entry = new WorldVehicleEntry(vehicleId, simulation, actorContext, frontalDamageAttenuation);
            _vehicles.Add(entry);
            return entry;
        }

        public bool RemoveVehicle(string vehicleId)
        {
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (string.Equals(_vehicles[i].VehicleId, vehicleId, StringComparison.Ordinal))
                {
                    _vehicles.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public WorldVehicleEntry? FindVehicle(string vehicleId)
        {
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (string.Equals(_vehicles[i].VehicleId, vehicleId, StringComparison.Ordinal))
                    return _vehicles[i];
            }
            return null;
        }

        public void StepAll(
            IReadOnlyDictionary<string, VehicleInputFrame> inputsByVehicleId,
            double fixedDt = VehicleSimulation.DefaultFixedDeltaTime)
        {
            if (inputsByVehicleId == null)
                throw new ArgumentNullException(nameof(inputsByVehicleId));
            if (fixedDt <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(fixedDt), "Fixed timestep must be positive.");

            for (int i = 0; i < _vehicles.Count; i++)
            {
                WorldVehicleEntry entry = _vehicles[i];
                VehicleInputFrame input = inputsByVehicleId.TryGetValue(entry.VehicleId, out VehicleInputFrame found)
                    ? found
                    : new VehicleInputFrame();

                VehiclePhysicalState state = entry.Simulation.Step(in input, fixedDt);
                entry.PreImpactRecorder.Record(in state, in input);
            }

            ResolveAllVehicleCollisions();
        }

        public void ResolveAllVehicleCollisions()
        {
            for (int i = 0; i < _vehicles.Count; i++)
            {
                for (int j = i + 1; j < _vehicles.Count; j++)
                {
                    ResolvePairCollision(_vehicles[i], _vehicles[j]);
                }
            }
        }

        public bool ResolvePairCollision(WorldVehicleEntry a, WorldVehicleEntry b)
        {
            VehiclePhysicalState sa = a.Simulation.CurrentState;
            VehiclePhysicalState sb = b.Simulation.CurrentState;

            Vec3 delta = sb.Position - sa.Position;
            double verticalGap = System.Math.Abs(delta.Y);
            double maxVert = a.Simulation.Spec.ChassisHalfExtents.Y + b.Simulation.Spec.ChassisHalfExtents.Y + 0.4;
            if (verticalGap > maxVert)
                return false;

            // Approximate plan-view bounding radius from ChassisHalfExtents (safe & deterministic across arbitrary yaw)
            double radiusA = ComputePlanBoundingRadius(a.Simulation.Spec.ChassisHalfExtents);
            double radiusB = ComputePlanBoundingRadius(b.Simulation.Spec.ChassisHalfExtents);
            double minDist = radiusA + radiusB;

            Vec3 flatDelta = new Vec3(delta.X, 0.0, delta.Z);
            double distSq = flatDelta.LengthSquared;
            if (distSq >= minDist * minDist)
                return false;

            double dist = System.Math.Sqrt(distSq);
            Vec3 normalAtoB = dist > MathUtil.Epsilon
                ? flatDelta / dist
                : sa.Orientation.Forward;

            double penetration = minDist - dist;
            double invMassA = 1.0 / System.Math.Max(1.0, a.Simulation.TotalMassKg);
            double invMassB = 1.0 / System.Math.Max(1.0, b.Simulation.TotalMassKg);
            double invMassSum = invMassA + invMassB;

            Vec3 pushA = -normalAtoB * (penetration * (invMassA / invMassSum));
            Vec3 pushB = normalAtoB * (penetration * (invMassB / invMassSum));
            Vec3 contactPoint = sa.Position + normalAtoB * radiusA;

            Vec3 relVel = sb.LinearVelocity - sa.LinearVelocity;
            double closingSpeed = Vec3.Dot(relVel, normalAtoB);

            double impulseMag = 0.0;
            Vec3 impulseOnB = Vec3.Zero;
            Vec3 impulseOnA = Vec3.Zero;

            if (closingSpeed < 0.0)
            {
                impulseMag = -(1.0 + V2VRestitution) * closingSpeed / invMassSum;
                impulseOnB = normalAtoB * impulseMag;
                impulseOnA = -impulseOnB;
            }

            double dmgScaleA = Vec3.Dot(sa.Orientation.Forward, normalAtoB) > 0.35 ? a.FrontalDamageAttenuation : 1.0;
            double dmgScaleB = Vec3.Dot(sb.Orientation.Forward, -normalAtoB) > 0.35 ? b.FrontalDamageAttenuation : 1.0;

            a.Simulation.ApplyExternalCollisionImpulse(in contactPoint, in impulseOnA, in pushA, dmgScaleA);
            b.Simulation.ApplyExternalCollisionImpulse(in contactPoint, in impulseOnB, in pushB, dmgScaleB);

            if (FactBus != null && impulseMag > CollisionFactMinImpulseNewtonSec)
            {
                string pairKey = string.CompareOrdinal(a.VehicleId, b.VehicleId) <= 0
                    ? $"{a.VehicleId}|{b.VehicleId}"
                    : $"{b.VehicleId}|{a.VehicleId}";

                double now = System.Math.Max(sa.ElapsedSeconds, sb.ElapsedSeconds);
                if (!_pairCooldownEndTime.TryGetValue(pairKey, out double cooldownUntil) || now >= cooldownUntil)
                {
                    _pairCooldownEndTime[pairKey] = now + CollisionFactCooldownSeconds;

                    double approachA = Vec3.Dot(sa.LinearVelocity, normalAtoB);
                    double approachB = Vec3.Dot(sb.LinearVelocity, -normalAtoB);
                    bool aIsSource = approachA >= approachB;

                    WorldVehicleEntry source = aIsSource ? a : b;
                    WorldVehicleEntry target = aIsSource ? b : a;
                    VehiclePhysicalState sSrc = source.Simulation.CurrentState;
                    VehiclePhysicalState sTgt = target.Simulation.CurrentState;
                    double relSpeed = (sSrc.LinearVelocity - sTgt.LinearVelocity).Length;

                    PreImpactKinematicsSummary preImpact = source.PreImpactRecorder.BuildSummary(
                        sTgt.Position,
                        sTgt.LinearVelocity,
                        relSpeed);

                    FactBus.Publish(new VehicleCollisionFact(
                        eventId: $"v2v_col_{++_nextCollisionFactId:D6}",
                        tick: sSrc.Tick,
                        elapsedSeconds: sSrc.ElapsedSeconds,
                        sourceActor: source.ActorContext,
                        targetActor: target.ActorContext,
                        sourceVehicleId: source.VehicleId,
                        targetVehicleId: target.VehicleId,
                        impactImpulseNewtonSec: impulseMag,
                        relativeSpeedMps: relSpeed,
                        preImpactKinematics: preImpact));
                }
            }

            return true;
        }

        private static double ComputePlanBoundingRadius(in Vec3 halfExtents) =>
            System.Math.Min(halfExtents.X * 0.75 + halfExtents.Z * 0.42, 2.35);
    }
}
