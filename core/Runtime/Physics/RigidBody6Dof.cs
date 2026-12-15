using Blacktop.Core.Collision;
using Blacktop.Core.Math;

namespace Blacktop.Core.Physics
{
    /// <summary>
    /// Pure C# 6-DOF rigid-body integrator owning chassis pose, velocity, inertia, aerodynamic forces, and barrier rebound (ARCH-01).
    /// </summary>
    public sealed class RigidBody6Dof
    {
        public const double GravityMps2 = 9.80665;
        public const double AirDensityKgPerM3 = 1.225;

        public double TotalMassKg { get; private set; }
        public Vec3 EffectiveLocalComOffset { get; private set; }
        public Vec3 LocalPrincipalInertia { get; private set; }

        public Vec3 Position;
        public Quat Orientation;
        public Vec3 LinearVelocity;
        public Vec3 AngularVelocity;

        public Vec3 PreviousLinearVelocity { get; private set; }
        public Vec3 LastLinearAccelerationWorld { get; private set; }
        public double LastCollisionImpulseNewtonSec { get; private set; }
        public Vec3 LastCollisionContactPointWorld { get; private set; }
        public Vec3 LastCollisionNormalWorld { get; private set; }

        private Vec3 _forceAccumulator;
        private Vec3 _torqueAccumulator;

        public RigidBody6Dof(in VehicleSpec spec, in VehicleSetup setup, in Vec3 initialPosition, in Quat initialOrientation)
        {
            RecalculateMassProperties(spec, setup);
            ResetPose(initialPosition, initialOrientation);
        }

        public void RecalculateMassProperties(in VehicleSpec spec, in VehicleSetup setup)
        {
            double baseMass = spec.BaseMassKg;
            double extraMass = System.Math.Max(0.0, setup.AdditionalMountedMassKg);
            TotalMassKg = baseMass + extraMass;

            EffectiveLocalComOffset =
                (spec.LocalCenterOfMassOffset * baseMass + setup.AdditionalMassLocalOffset * extraMass) / TotalMassKg;

            // Parallel-axis adjustment for mounted hardware/gadget mass
            Vec3 rExtra = setup.AdditionalMassLocalOffset - EffectiveLocalComOffset;
            double extraIxx = extraMass * (rExtra.Y * rExtra.Y + rExtra.Z * rExtra.Z);
            double extraIyy = extraMass * (rExtra.X * rExtra.X + rExtra.Z * rExtra.Z);
            double extraIzz = extraMass * (rExtra.X * rExtra.X + rExtra.Y * rExtra.Y);

            LocalPrincipalInertia = new Vec3(
                spec.PrincipalInertiaKgM2.X + extraIxx,
                spec.PrincipalInertiaKgM2.Y + extraIyy,
                spec.PrincipalInertiaKgM2.Z + extraIzz);
        }

        public void ResetPose(in Vec3 position, in Quat orientation)
        {
            Position = position;
            Orientation = orientation.Normalized();
            LinearVelocity = Vec3.Zero;
            AngularVelocity = Vec3.Zero;
            PreviousLinearVelocity = Vec3.Zero;
            LastLinearAccelerationWorld = Vec3.Zero;
            LastCollisionImpulseNewtonSec = 0.0;
            LastCollisionContactPointWorld = position;
            LastCollisionNormalWorld = Vec3.Up;
            _forceAccumulator = Vec3.Zero;
            _torqueAccumulator = Vec3.Zero;
        }

        public Vec3 WorldCenterOfMass => Position + Orientation.Rotate(EffectiveLocalComOffset);

        public Vec3 LocalToWorldPoint(in Vec3 localPoint) => Position + Orientation.Rotate(localPoint);

        public Vec3 GetPointVelocity(in Vec3 worldPoint)
        {
            Vec3 r = worldPoint - WorldCenterOfMass;
            return LinearVelocity + Vec3.Cross(AngularVelocity, r);
        }

        public void AddForce(in Vec3 worldForce)
        {
            _forceAccumulator += worldForce;
        }

        public void AddTorque(in Vec3 worldTorque)
        {
            _torqueAccumulator += worldTorque;
        }

        public void AddForceAtWorldPoint(in Vec3 worldForce, in Vec3 worldPoint)
        {
            _forceAccumulator += worldForce;
            Vec3 r = worldPoint - WorldCenterOfMass;
            _torqueAccumulator += Vec3.Cross(r, worldForce);
        }

        public void ApplyGravityAndAerodynamics(in VehicleSpec spec, bool applyAeroDownforce = true)
        {
            // Gravity at center of mass
            AddForce(new Vec3(0.0, -TotalMassKg * GravityMps2, 0.0));

            double speedSq = LinearVelocity.LengthSquared;
            if (speedSq <= 1e-4)
                return;

            double speed = System.Math.Sqrt(speedSq);
            Vec3 velDir = LinearVelocity / speed;
            double dynamicPressure = 0.5 * AirDensityKgPerM3 * speedSq;

            // Aerodynamic drag opposing velocity
            Vec3 dragForce = -velDir * (dynamicPressure * spec.FrontalAreaTimesCd);
            AddForce(dragForce);

            if (!applyAeroDownforce)
                return;

            // Speed-dependent front & rear aerodynamic downforce acting along chassis -Up
            double forwardSpeed = System.Math.Max(0.0, Vec3.Dot(LinearVelocity, Orientation.Forward));
            double aeroPressureFwd = 0.5 * AirDensityKgPerM3 * forwardSpeed * forwardSpeed;
            Vec3 downDir = -Orientation.Up;
            double halfWb = spec.WheelbaseMeters * 0.5;

            Vec3 frontAeroPoint = LocalToWorldPoint(new Vec3(0.0, 0.0, halfWb));
            Vec3 rearAeroPoint = LocalToWorldPoint(new Vec3(0.0, 0.0, -halfWb));

            AddForceAtWorldPoint(downDir * (aeroPressureFwd * spec.FrontDownforceAreaTimesCl), frontAeroPoint);
            AddForceAtWorldPoint(downDir * (aeroPressureFwd * spec.RearDownforceAreaTimesCl), rearAeroPoint);
        }

        public void ApplyExternalImpulse(in Vec3 worldPoint, in Vec3 worldImpulseNewtonSec, in Vec3 penetrationPushWorld)
        {
            Position += penetrationPushWorld;

            Vec3 r = worldPoint - WorldCenterOfMass;
            LinearVelocity += worldImpulseNewtonSec / TotalMassKg;

            Vec3 localDeltaL = Orientation.InverseRotate(Vec3.Cross(r, worldImpulseNewtonSec));
            AngularVelocity += Orientation.Rotate(new Vec3(
                localDeltaL.X / LocalPrincipalInertia.X,
                localDeltaL.Y / LocalPrincipalInertia.Y,
                localDeltaL.Z / LocalPrincipalInertia.Z));

            LastCollisionImpulseNewtonSec = System.Math.Max(
                LastCollisionImpulseNewtonSec,
                worldImpulseNewtonSec.Length);
            LastCollisionContactPointWorld = worldPoint;
            LastCollisionNormalWorld = worldImpulseNewtonSec.LengthSquared > 1e-6
                ? worldImpulseNewtonSec.Normalized()
                : Vec3.Up;
        }

        public void Integrate(in VehicleSpec spec, IWorldCollisionQuery world, double fixedDt)
        {
            LastCollisionImpulseNewtonSec = 0.0;
            PreviousLinearVelocity = LinearVelocity;

            Vec3 linearAcc = _forceAccumulator / TotalMassKg;
            LinearVelocity += linearAcc * fixedDt;

            // Integrate rotational equation in body principal frame: I * d(omega)/dt = tau - omega x (I * omega)
            Vec3 localTorque = Orientation.InverseRotate(_torqueAccumulator);
            Vec3 localOmega = Orientation.InverseRotate(AngularVelocity);
            Vec3 iOmega = new Vec3(
                LocalPrincipalInertia.X * localOmega.X,
                LocalPrincipalInertia.Y * localOmega.Y,
                LocalPrincipalInertia.Z * localOmega.Z);
            Vec3 gyro = Vec3.Cross(localOmega, iOmega);
            Vec3 netLocalTorque = localTorque - gyro;

            Vec3 localAlpha = new Vec3(
                netLocalTorque.X / LocalPrincipalInertia.X,
                netLocalTorque.Y / LocalPrincipalInertia.Y,
                netLocalTorque.Z / LocalPrincipalInertia.Z);

            localOmega += localAlpha * fixedDt;
            // Subtle aerodynamic/structural angular damping for numerical stability
            double angDamp = System.Math.Max(0.0, 1.0 - 0.15 * fixedDt);
            localOmega *= angDamp;

            AngularVelocity = Orientation.Rotate(localOmega);

            // Symplectic pose update
            Position += LinearVelocity * fixedDt;
            Orientation = Quat.IntegrateAngularVelocity(Orientation, AngularVelocity, fixedDt);

            // Static barrier / terrain chassis belly penetration resolution
            if (world.ResolveChassisPenetration(
                Position,
                Orientation,
                spec.ChassisHalfExtents,
                out Vec3 contactPoint,
                out Vec3 pushNormal,
                out double penetrationDepth))
            {
                Vec3 n = pushNormal.Normalized();
                Position += n * penetrationDepth;

                Vec3 vContact = GetPointVelocity(contactPoint);
                double vn = Vec3.Dot(vContact, n);
                if (vn < 0.0)
                {
                    const double restitution = 0.18;
                    const double wallFriction = 0.35;
                    Vec3 r = contactPoint - WorldCenterOfMass;
                    Vec3 rCrossN = Vec3.Cross(r, n);
                    Vec3 localRCrossN = Orientation.InverseRotate(rCrossN);
                    Vec3 invI_rCrossN = Orientation.Rotate(new Vec3(
                        localRCrossN.X / LocalPrincipalInertia.X,
                        localRCrossN.Y / LocalPrincipalInertia.Y,
                        localRCrossN.Z / LocalPrincipalInertia.Z));

                    double denom = (1.0 / TotalMassKg) + Vec3.Dot(n, Vec3.Cross(invI_rCrossN, r));
                    double jNormal = -(1.0 + restitution) * vn / System.Math.Max(denom, 1e-6);

                    Vec3 impulse = n * jNormal;
                    Vec3 vTangent = Vec3.ProjectOnPlane(vContact, n);
                    double vtLen = vTangent.Length;
                    if (vtLen > 1e-5)
                    {
                        double maxFrictionImpulse = wallFriction * jNormal;
                        double desiredStopImpulse = vtLen * TotalMassKg * 0.5;
                        impulse -= (vTangent / vtLen) * System.Math.Min(maxFrictionImpulse, desiredStopImpulse);
                    }

                    LinearVelocity += impulse / TotalMassKg;
                    Vec3 localDeltaL = Orientation.InverseRotate(Vec3.Cross(r, impulse));
                    AngularVelocity += Orientation.Rotate(new Vec3(
                        localDeltaL.X / LocalPrincipalInertia.X,
                        localDeltaL.Y / LocalPrincipalInertia.Y,
                        localDeltaL.Z / LocalPrincipalInertia.Z));

                    LastCollisionImpulseNewtonSec = jNormal;
                    LastCollisionContactPointWorld = contactPoint;
                    LastCollisionNormalWorld = n;
                }
            }

            LastLinearAccelerationWorld = (LinearVelocity - PreviousLinearVelocity) / fixedDt;
            _forceAccumulator = Vec3.Zero;
            _torqueAccumulator = Vec3.Zero;
        }
    }
}
