using Blacktop.Core.Collision;
using Blacktop.Core.Math;
using Blacktop.Core.Profiles;

namespace Blacktop.Core.Physics
{
    public struct WheelDynamicState
    {
        public bool IsGrounded;
        public double CompressionMeters;
        public double PreviousCompressionMeters;
        public double CompressionVelocityMps;
        public double NormalLoadNewton;
        public double AngularVelocityRadPerSec;
        public double RotationAngleRadians;
        public double SteerAngleRadians;
        public double LongitudinalSlipRatio;
        public double LateralSlipAngleRadians;
        public double LongitudinalForceNewton;
        public double LateralForceNewton;
        public double SurfaceTemperatureCelsius;
        public double CoreTemperatureCelsius;
        public double WearNormalized; // 0.0 = fresh, 1.0 = worn out
        public double BrakeTemperatureCelsius;
        public Vec3 ContactPointWorld;
        public Vec3 ContactNormalWorld;
        public Vec3 WheelCenterWorld;
        public double SurfaceFrictionScale;
        public double TireSlipIntensityNormalized; // 0..1 presentation metric (screech/smoke)

        public static WheelDynamicState CreateInitial(double ambientTempC = 28.0) =>
            new WheelDynamicState
            {
                IsGrounded = false,
                SurfaceTemperatureCelsius = ambientTempC,
                CoreTemperatureCelsius = ambientTempC,
                WearNormalized = 0.0,
                BrakeTemperatureCelsius = ambientTempC,
                ContactNormalWorld = Vec3.Up,
                SurfaceFrictionScale = 1.0
            };
    }

    /// <summary>
    /// Solves 4-corner raycast suspension (spring + damper + anti-roll bars) and causal combined-slip tire forces,
    /// load sensitivity, and thermal/wear dynamics parameterized solely by VehicleSpec, VehicleSetup, and PhysicsProfile.
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public static class SuspensionAndTireSolver
    {
        private const double AmbientTempCelsius = 25.0;
        private const double OptimalTireTempCelsius = 85.0;

        public static void StepSuspension(
            in VehicleSpec spec,
            in VehicleSetup setup,
            RigidBody6Dof rb,
            IWorldCollisionQuery world,
            WheelDynamicState[] wheels,
            double steerInputNormalized,
            double fixedDt,
            int detachedWheelsMask4 = 0,
            double steeringPullNormalized = 0.0,
            double steeringAuthority = 1.0)
        {
            Vec3 chassisDown = -rb.Orientation.Up;
            Vec3 chassisUp = rb.Orientation.Up;
            double maxCastDist = setup.SuspensionRestLengthMeters + spec.WheelRadiusMeters;
            double maxSteerRad = spec.MaxSteerAngleDegrees * MathUtil.Deg2Rad;

            double effectiveSteer = MathUtil.Clamp(steerInputNormalized * steeringAuthority + steeringPullNormalized, -1.0, 1.0);
            // Ackermann-like slight inside/outside steer geometry
            double baseSteer = effectiveSteer * maxSteerRad;
            wheels[0].SteerAngleRadians = baseSteer > 0.0 ? baseSteer * 0.94 : baseSteer * 1.06;
            wheels[1].SteerAngleRadians = baseSteer > 0.0 ? baseSteer * 1.06 : baseSteer * 0.94;
            wheels[2].SteerAngleRadians = 0.0;
            wheels[3].SteerAngleRadians = 0.0;

            double[] springDamperLoad = new double[4];

            for (int i = 0; i < 4; i++)
            {
                WheelIndex idx = (WheelIndex)i;
                bool isFront = i < 2;
                Vec3 mountWorld = rb.LocalToWorldPoint(spec.GetWheelMountLocalPosition(idx));
                Ray3 ray = new Ray3(mountWorld, chassisDown);

                wheels[i].PreviousCompressionMeters = wheels[i].CompressionMeters;

                if ((detachedWheelsMask4 & (1 << i)) != 0)
                {
                    wheels[i].IsGrounded = false;
                    wheels[i].CompressionMeters = 0.0;
                    wheels[i].CompressionVelocityMps = 0.0;
                    wheels[i].NormalLoadNewton = 0.0;
                    wheels[i].ContactPointWorld = mountWorld;
                    wheels[i].ContactNormalWorld = Vec3.Up;
                    wheels[i].WheelCenterWorld = mountWorld;
                    wheels[i].SurfaceFrictionScale = 1.0;
                    springDamperLoad[i] = 0.0;
                    continue;
                }

                if (world.Raycast(ray, maxCastDist, out WorldRaycastHit hit))
                {
                    double springLength = MathUtil.Clamp(
                        hit.Distance - spec.WheelRadiusMeters,
                        setup.SuspensionRestLengthMeters - setup.SuspensionMaxTravelMeters,
                        setup.SuspensionRestLengthMeters);

                    double compression = System.Math.Max(0.0, setup.SuspensionRestLengthMeters - springLength);
                    double compVel = (compression - wheels[i].PreviousCompressionMeters) / fixedDt;

                    double springK = isFront ? setup.FrontSpringRateNPerM : setup.RearSpringRateNPerM;
                    double damperC = isFront ? setup.FrontDamperNSecPerM : setup.RearDamperNSecPerM;
                    // Asymmetric bump/rebound damping (rebound slightly firmer to control heave/pitch oscillation)
                    double effectiveDamper = compVel >= 0.0 ? damperC : damperC * 1.25;

                    double rawForce = compression * springK + compVel * effectiveDamper;
                    double normalCos = System.Math.Max(0.25, Vec3.Dot(hit.Normal, chassisUp));

                    wheels[i].IsGrounded = true;
                    wheels[i].CompressionMeters = compression;
                    wheels[i].CompressionVelocityMps = compVel;
                    wheels[i].ContactPointWorld = hit.Point;
                    wheels[i].ContactNormalWorld = hit.Normal;
                    wheels[i].WheelCenterWorld = mountWorld + chassisDown * springLength;
                    wheels[i].SurfaceFrictionScale = hit.SurfaceFrictionScale;
                    springDamperLoad[i] = System.Math.Max(0.0, rawForce * normalCos);
                }
                else
                {
                    wheels[i].IsGrounded = false;
                    // Smooth spring relaxation in flight (adapted from ArcadeCarPhysics MIT)
                    wheels[i].CompressionMeters = System.Math.Max(0.0, wheels[i].PreviousCompressionMeters - 1.2 * fixedDt);
                    wheels[i].CompressionVelocityMps = (wheels[i].CompressionMeters - wheels[i].PreviousCompressionMeters) / fixedDt;
                    wheels[i].NormalLoadNewton = 0.0;
                    wheels[i].ContactPointWorld = mountWorld + chassisDown * maxCastDist;
                    wheels[i].ContactNormalWorld = Vec3.Up;
                    wheels[i].WheelCenterWorld = mountWorld + chassisDown * (setup.SuspensionRestLengthMeters - wheels[i].CompressionMeters);
                    wheels[i].SurfaceFrictionScale = 1.0;
                    springDamperLoad[i] = 0.0;
                }
            }

            // Front & Rear Anti-Roll Bars transfer normal load across each axle proportional to (leftComp - rightComp)
            ApplyAxleAntiRollAndCommitNormalLoads(
                leftIndex: 0,
                rightIndex: 1,
                arbStiffness: setup.FrontAntiRollStiffnessNPerM,
                springDamperLoad: springDamperLoad,
                wheels: wheels,
                rb: rb);

            ApplyAxleAntiRollAndCommitNormalLoads(
                leftIndex: 2,
                rightIndex: 3,
                arbStiffness: setup.RearAntiRollStiffnessNPerM,
                springDamperLoad: springDamperLoad,
                wheels: wheels,
                rb: rb);
        }

        private static void ApplyAxleAntiRollAndCommitNormalLoads(
            int leftIndex,
            int rightIndex,
            double arbStiffness,
            double[] springDamperLoad,
            WheelDynamicState[] wheels,
            RigidBody6Dof rb)
        {
            double arbTransfer = 0.0;
            if (wheels[leftIndex].IsGrounded || wheels[rightIndex].IsGrounded)
            {
                arbTransfer = (wheels[leftIndex].CompressionMeters - wheels[rightIndex].CompressionMeters) * arbStiffness;
            }

            double fzLeft = wheels[leftIndex].IsGrounded ? System.Math.Max(0.0, springDamperLoad[leftIndex] + arbTransfer) : 0.0;
            double fzRight = wheels[rightIndex].IsGrounded ? System.Math.Max(0.0, springDamperLoad[rightIndex] - arbTransfer) : 0.0;

            wheels[leftIndex].NormalLoadNewton = fzLeft;
            wheels[rightIndex].NormalLoadNewton = fzRight;

            if (fzLeft > 0.0)
                rb.AddForceAtWorldPoint(wheels[leftIndex].ContactNormalWorld * fzLeft, wheels[leftIndex].ContactPointWorld);
            if (fzRight > 0.0)
                rb.AddForceAtWorldPoint(wheels[rightIndex].ContactNormalWorld * fzRight, wheels[rightIndex].ContactPointWorld);
        }

        public static void StepTireForcesAndWheelSpin(
            in VehicleSpec spec,
            in VehicleSetup setup,
            in PhysicsProfile profile,
            RigidBody6Dof rb,
            WheelDynamicState[] wheels,
            double[] driveTorqueNm,
            double[] brakeTorqueNm,
            double[] effectiveWheelInertiaKgM2,
            double throttleInput,
            double brakeOrHandbrakeInput,
            double steerInputNormalized,
            double fixedDt,
            in ArcadeHandlingTimers arcadeTimers = default)
        {
            Vec3 chassisForward = rb.Orientation.Forward;

            for (int i = 0; i < 4; i++)
            {
                bool isFront = i < 2;
                double wheelInertia = System.Math.Max(spec.WheelRotationalInertiaKgM2, effectiveWheelInertiaKgM2[i]);
                ref WheelDynamicState w = ref wheels[i];

                if (!w.IsGrounded || w.NormalLoadNewton <= 1e-3)
                {
                    // Free-air wheel spin integration under drive & brake torque
                    double netFreeTorque = driveTorqueNm[i];
                    w.AngularVelocityRadPerSec += (netFreeTorque / wheelInertia) * fixedDt;
                    double brakeStep = (brakeTorqueNm[i] / wheelInertia) * fixedDt;
                    w.AngularVelocityRadPerSec = MathUtil.MoveTowards(w.AngularVelocityRadPerSec, 0.0, brakeStep);
                    w.RotationAngleRadians += w.AngularVelocityRadPerSec * fixedDt;
                    w.LongitudinalSlipRatio = 0.0;
                    w.LateralSlipAngleRadians = 0.0;
                    w.LongitudinalForceNewton = 0.0;
                    w.LateralForceNewton = 0.0;
                    w.TireSlipIntensityNormalized = 0.0;
                    CoolTireInAir(ref w, profile, fixedDt);
                    continue;
                }

                Vec3 normal = w.ContactNormalWorld;
                Vec3 fwdOnPlane = Vec3.ProjectOnPlane(chassisForward, normal).Normalized();
                if (fwdOnPlane.LengthSquared <= MathUtil.Epsilon)
                    fwdOnPlane = Vec3.Forward;
                Vec3 rightOnPlane = Vec3.Cross(normal, fwdOnPlane).Normalized();

                double cosS = System.Math.Cos(w.SteerAngleRadians);
                double sinS = System.Math.Sin(w.SteerAngleRadians);
                Vec3 wheelFwd = (fwdOnPlane * cosS + rightOnPlane * sinS).Normalized();
                Vec3 wheelRight = (rightOnPlane * cosS - fwdOnPlane * sinS).Normalized();

                Vec3 vContact = rb.GetPointVelocity(w.ContactPointWorld);
                double vLong = Vec3.Dot(vContact, wheelFwd);
                double vLat = Vec3.Dot(vContact, wheelRight);

                // Integrate drive torque onto wheel before computing slip reaction
                w.AngularVelocityRadPerSec += (driveTorqueNm[i] / wheelInertia) * fixedDt;

                double rimSpeed = w.AngularVelocityRadPerSec * spec.WheelRadiusMeters;
                double vDenomLong = System.Math.Max(System.Math.Abs(vLong), 1.6);
                double vDenomLat = System.Math.Max(System.Math.Abs(vLong), 2.0);

                double kappa = (rimSpeed - vLong) / vDenomLong;
                double alpha = System.Math.Atan2(-vLat, vDenomLat);

                w.LongitudinalSlipRatio = kappa;
                w.LateralSlipAngleRadians = alpha;

                // Load sensitivity: concave friction vs normal load Fz (causal ARB understeer/oversteer physics)
                double loadDeltaRatio = (w.NormalLoadNewton - spec.NominalCornerLoadNewton) / spec.NominalCornerLoadNewton;
                double loadMuFactor = MathUtil.Clamp(1.0 - spec.TireLoadSensitivity * loadDeltaRatio, 0.65, 1.18);

                // Camber lateral grip bonus near optimal negative camber
                double camberDeg = isFront ? setup.FrontCamberDegrees : setup.RearCamberDegrees;
                double camberFactor = 1.0 + MathUtil.Clamp((-camberDeg) * 0.012, -0.04, 0.035);

                // Thermal & wear grip modifiers
                double thermalGripFactor = EvaluateThermalGripFactor(w.SurfaceTemperatureCelsius, profile.EnableThermalSimulation);
                double wearGripFactor = profile.EnableWearSimulation
                    ? MathUtil.Clamp(1.0 - 0.32 * w.WearNormalized, 0.55, 1.0)
                    : 1.0;

                double baseMu = spec.BaseTireFrictionMu * w.SurfaceFrictionScale * loadMuFactor * thermalGripFactor * wearGripFactor;
                double maxLongForce = baseMu * profile.LongitudinalGripMultiplier * w.NormalLoadNewton;
                double maxLatForce = baseMu * camberFactor * profile.LateralGripMultiplier * w.NormalLoadNewton;

                // True kinematic combined-slip brush vector: wheelspin or lockup (|sx| >> 1) causally reduces lateral share (sy / sMag)
                const double peakKappa = 0.13;
                const double peakAlphaRad = 8.5 * MathUtil.Deg2Rad; // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                double retention = MathUtil.Clamp(profile.PostPeakGripRetention, 0.50, 0.98);

                double sx = kappa / peakKappa;
                double sy = alpha / peakAlphaRad;
                double sCombined = System.Math.Sqrt(sx * sx + sy * sy);

                double fx = 0.0;
                double fy = 0.0;
                if (sCombined > 1e-6)
                {
                    double curveMag = System.Math.Abs(EvaluateTireCurve(sCombined, dropOffFloor: retention));
                    fx = (sx / sCombined) * curveMag * maxLongForce;

                    double strictCombinedFy = (sy / sCombined) * curveMag * maxLatForce;
                    double pureLatFy = EvaluateTireCurve(sy, dropOffFloor: retention) * maxLatForce;
                    // Only retain lateral stability under positive drive wheelspin (handbrake negative lockup still swings rear freely!)
                    double spinLatRetention = (sx > 0.0) ? MathUtil.Clamp01(profile.WheelspinLateralRetention) : 0.0;
                    fy = MathUtil.Lerp(strictCombinedFy, pureLatFy, spinLatRetention);
                }

                // Blend with ArcadeCarPhysics (MIT) velocity-cancellation lateral friction & drift decay when enabled by profile
                if (profile.ArcadeLateralGripBlend > 0.0)
                {
                    double slipperyScale = ArcadeCarPhysicsPort.ComputeSlipperyLateralScale(in arcadeTimers, in profile, !isFront);
                    double arcadeFy = ArcadeCarPhysicsPort.ComputeArcadeLateralForceNewton(vLat, rb.TotalMassKg, maxLatForce, slipperyScale, fixedDt);
                    fy = MathUtil.Lerp(fy, arcadeFy, MathUtil.Clamp01(profile.ArcadeLateralGripBlend));
                    fy = MathUtil.Clamp(fy, -maxLatForce, maxLatForce);
                }

                // Low-speed static hold damping to prevent stationary creep when parked/braking
                double planarSpeed = System.Math.Sqrt(vLong * vLong + vLat * vLat);
                if (planarSpeed < 0.75 && throttleInput < 0.02)
                {
                    double holdBlend = 1.0 - (planarSpeed / 0.75);
                    double holdGain = brakeOrHandbrakeInput > 0.05 ? 4800.0 : 1400.0;
                    fx = MathUtil.Lerp(fx, MathUtil.Clamp(-vLong * holdGain, -maxLongForce, maxLongForce), holdBlend);
                    fy = MathUtil.Lerp(fy, MathUtil.Clamp(-vLat * holdGain, -maxLatForce, maxLatForce), holdBlend);
                }

                // Presentation-only slip intensity [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                {
                    double exLong = System.Math.Max(0.0, (System.Math.Abs(kappa) - 0.09) / 0.35);
                    double exLat = System.Math.Max(0.0, (System.Math.Abs(alpha) * MathUtil.Rad2Deg - 4.5) / 14.0);
                    double rawIntensity = 1.0 - (1.0 - MathUtil.Clamp01(exLong)) * (1.0 - MathUtil.Clamp01(exLat));
                    rawIntensity = System.Math.Max(rawIntensity, System.Math.Sqrt(exLong * exLong + exLat * exLat) * 0.85);
                    double speedGate = System.Math.Max(MathUtil.Clamp01(planarSpeed / 2.2), MathUtil.Clamp01(System.Math.Abs(rimSpeed) / 4.0));
                    w.TireSlipIntensityNormalized = MathUtil.Clamp01(rawIntensity * speedGate);
                }

                // Rolling resistance
                double rollingResistance = -MathUtil.Clamp(vLong, -1.0, 1.0) * (0.014 * w.NormalLoadNewton);

                w.LongitudinalForceNewton = fx + rollingResistance;
                w.LateralForceNewton = fy;

                Vec3 worldTireForce = wheelFwd * w.LongitudinalForceNewton + wheelRight * w.LateralForceNewton;
                rb.AddForceAtWorldPoint(worldTireForce, w.ContactPointWorld);

                // Reaction torque back onto wheel from ground traction (-fx * R) + friction brakes
                double roadReactionTorque = -fx * spec.WheelRadiusMeters;
                w.AngularVelocityRadPerSec += (roadReactionTorque / wheelInertia) * fixedDt;

                double brakeStepRad = (brakeTorqueNm[i] / wheelInertia) * fixedDt;
                w.AngularVelocityRadPerSec = MathUtil.MoveTowards(w.AngularVelocityRadPerSec, 0.0, brakeStepRad);

                // Prevent numerical high-frequency wheel speed overshoot past free-rolling speed when coasting
                if (System.Math.Abs(driveTorqueNm[i]) < 5.0 && brakeTorqueNm[i] < 5.0)
                {
                    double freeRollOmega = vLong / spec.WheelRadiusMeters;
                    w.AngularVelocityRadPerSec = MathUtil.Lerp(w.AngularVelocityRadPerSec, freeRollOmega, MathUtil.Clamp01(12.0 * fixedDt));
                }

                w.RotationAngleRadians += w.AngularVelocityRadPerSec * fixedDt;

                // Tire thermal & wear update from actual mechanical slip power (|Fx * vSlipLong| + |Fy * vLat|)
                double slipSpeedLong = System.Math.Abs(rimSpeed - vLong);
                double slipPowerWatts = System.Math.Abs(fx) * slipSpeedLong + System.Math.Abs(fy) * System.Math.Abs(vLat);
                UpdateTireThermalAndWear(ref w, profile, slipPowerWatts, System.Math.Abs(vLong), fixedDt);
            }

            // Oversteer-only yaw stability counter-moment controlled strictly by profile.YawStabilityAssistGain (0 in COMPETITIVE)
            if (profile.YawStabilityAssistGain > 0.0)
            {
                bool rearGrounded = wheels[2].IsGrounded || wheels[3].IsGrounded;
                Vec3 localVel = rb.Orientation.InverseRotate(rb.LinearVelocity);
                if (rearGrounded && localVel.Z > 4.0)
                {
                    double maxSteerRad = spec.MaxSteerAngleDegrees * MathUtil.Deg2Rad;
                    double neutralDesiredYawRate =
                        (localVel.Z / spec.WheelbaseMeters) * System.Math.Tan(steerInputNormalized * maxSteerRad * 0.65);
                    double actualYawRate = rb.Orientation.InverseRotate(rb.AngularVelocity).Y;

                    double overRotation = 0.0;
                    if (actualYawRate > 0.0 && actualYawRate > System.Math.Max(0.0, neutralDesiredYawRate))
                        overRotation = actualYawRate - System.Math.Max(0.0, neutralDesiredYawRate);
                    else if (actualYawRate < 0.0 && actualYawRate < System.Math.Min(0.0, neutralDesiredYawRate))
                        overRotation = actualYawRate - System.Math.Min(0.0, neutralDesiredYawRate);

                    double sideslipRad = System.Math.Atan2(localVel.X, localVel.Z);
                    double deadzoneRad = profile.YawStabilityDeadzoneDeg * MathUtil.Deg2Rad;
                    if (deadzoneRad > 0.0)
                        sideslipRad = System.Math.Sign(sideslipRad) * System.Math.Max(0.0, System.Math.Abs(sideslipRad) - deadzoneRad);
                    double stabilizingYawTorque =
                        profile.YawStabilityAssistGain * (sideslipRad * 1.45 - overRotation * 0.90);
                    stabilizingYawTorque = MathUtil.Clamp(stabilizingYawTorque, -16500.0, 16500.0);
                    rb.AddTorque(rb.Orientation.Up * stabilizingYawTorque);
                }
            }
        }

        private static double EvaluateTireCurve(double normalizedSlip, double dropOffFloor)
        {
            double absS = System.Math.Abs(normalizedSlip);
            double sign = normalizedSlip >= 0.0 ? 1.0 : -1.0;

            if (absS <= 1.0)
            {
                // Smooth cubic saturation reaching 1.0 at |s| = 1.0 with zero slope at peak
                double u = absS;
                return sign * (u * (2.0 - u));
            }

            // Gradual post-peak friction drop-off above peak slip
            double excess = absS - 1.0;
            double decay = dropOffFloor + (1.0 - dropOffFloor) / (1.0 + 0.55 * excess * excess);
            return sign * decay;
        }

        private static double EvaluateThermalGripFactor(double surfaceTempC, bool thermalEnabled)
        {
            if (!thermalEnabled)
                return 1.0;

            // Peak grip near 75~95 C; slightly reduced when cold (25 C -> ~0.93) or overheated (135 C -> ~0.84)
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
            double fixedDt)
        {
            if (profile.EnableThermalSimulation)
            {
                double heatingDegPerSec = (slipPowerWatts * 0.00055) * profile.ThermalAccumulationScale;
                double convectiveCooling = (0.045 + 0.006 * airSpeedMps) * (w.SurfaceTemperatureCelsius - AmbientTempCelsius);
                double coreExchange = 0.18 * (w.SurfaceTemperatureCelsius - w.CoreTemperatureCelsius);

                w.SurfaceTemperatureCelsius += (heatingDegPerSec - convectiveCooling - coreExchange) * fixedDt;
                w.CoreTemperatureCelsius += (coreExchange * 0.35 - 0.012 * (w.CoreTemperatureCelsius - AmbientTempCelsius)) * fixedDt;
                w.SurfaceTemperatureCelsius = MathUtil.Clamp(w.SurfaceTemperatureCelsius, AmbientTempCelsius, 180.0);
                w.CoreTemperatureCelsius = MathUtil.Clamp(w.CoreTemperatureCelsius, AmbientTempCelsius, 160.0);
            }

            if (profile.EnableWearSimulation && profile.WearRateScale > 0.0)
            {
                double overheatMultiplier = w.SurfaceTemperatureCelsius > 105.0
                    ? 1.0 + (w.SurfaceTemperatureCelsius - 105.0) * 0.03
                    : 1.0;
                double wearDelta = slipPowerWatts * 1.4e-8 * profile.WearRateScale * overheatMultiplier * fixedDt;
                w.WearNormalized = MathUtil.Clamp01(w.WearNormalized + wearDelta);
            }
        }

        private static void CoolTireInAir(ref WheelDynamicState w, in PhysicsProfile profile, double fixedDt)
        {
            if (!profile.EnableThermalSimulation)
                return;
            w.SurfaceTemperatureCelsius -= 0.08 * (w.SurfaceTemperatureCelsius - AmbientTempCelsius) * fixedDt;
        }
    }
}
