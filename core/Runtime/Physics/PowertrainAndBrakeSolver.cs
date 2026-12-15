using Blacktop.Core.Math;
using Blacktop.Core.Profiles;

namespace Blacktop.Core.Physics
{
    public struct PowertrainState
    {
        public double EngineRpm;
        public int CurrentGear; // -1 = Reverse, 0 = Neutral, 1..N = Forward gears
        public double ShiftTimerSeconds;
        public double ClutchEngagement; // 0 = disengaged, 1 = fully locked
        public double CoolantTemperatureCelsius;
        public double NitrousRemainingSeconds;
        public bool IsNitrousActive;
        public double CurrentEngineTorqueNm;
        public double EngineLoadNormalized;
        public bool IsRevLimiterActive;
        public int LastShiftDirection; // -1 downshift, 0 none, +1 upshift
        public int ShiftEventCounter;

        public static PowertrainState CreateInitial(in VehicleSpec spec) =>
            new PowertrainState
            {
                EngineRpm = spec.IdleRpm,
                CurrentGear = 1,
                ShiftTimerSeconds = 0.0,
                ClutchEngagement = 1.0,
                CoolantTemperatureCelsius = 82.0,
                NitrousRemainingSeconds = spec.NitrousCapacitySeconds,
                IsNitrousActive = false,
                CurrentEngineTorqueNm = 0.0
            };
    }

    /// <summary>
    /// Solves engine torque curve, clutch coupling, gearbox, RWD limited-slip differential (LSD),
    /// causal Nitrous boost + coolant thermal load, brake bias/thermal fade, and optional ABS/TCS assists.
    /// [Prototype / Non-Final — PHYS-MODEL DEFERRED]
    /// </summary>
    public static class PowertrainAndBrakeSolver
    {
        private const double ShiftCutDurationSec = 0.095;
        private const double AmbientTempC = 25.0;
        private const double ThermostatTargetC = 88.0;

        public static void StepPowertrainAndBrakes(
            in VehicleSpec spec,
            in VehicleSetup setup,
            in PhysicsProfile profile,
            in SessionCapabilityFlags sessionCapabilities,
            in VehicleInputFrame input,
            RigidBody6Dof rb,
            ref PowertrainState pt,
            WheelDynamicState[] wheels,
            double[] outDriveTorqueNm,
            double[] outBrakeTorqueNm,
            double[] outEffectiveWheelInertiaKgM2,
            double fixedDt,
            double engineTorqueScale = 1.0,
            double coolingDamageNormalized = 0.0)
        {
            outDriveTorqueNm[0] = 0.0;
            outDriveTorqueNm[1] = 0.0;
            outDriveTorqueNm[2] = 0.0;
            outDriveTorqueNm[3] = 0.0;

            outEffectiveWheelInertiaKgM2[0] = spec.WheelRotationalInertiaKgM2;
            outEffectiveWheelInertiaKgM2[1] = spec.WheelRotationalInertiaKgM2;
            outEffectiveWheelInertiaKgM2[2] = spec.WheelRotationalInertiaKgM2;
            outEffectiveWheelInertiaKgM2[3] = spec.WheelRotationalInertiaKgM2;

            HandleGearboxShifting(spec, setup, input, rb, ref pt, fixedDt);

            double gearRatio = GetTotalGearRatio(setup, pt.CurrentGear);
            double absGearRatio = System.Math.Abs(gearRatio);
            double throttle = MathUtil.Clamp01(input.Throttle);
            double brake = MathUtil.Clamp01(input.Brake);
            double handbrake = MathUtil.Clamp01(input.Handbrake);

            // Optional Traction Control (TCS) only when both profile allows electronic assists and driver enables them
            if (profile.AllowElectronicAssists && input.RequestElectronicAssists && pt.CurrentGear > 0)
            {
                double maxRearSlip = spec.IsRearAxleDriven
                    ? System.Math.Max(wheels[2].LongitudinalSlipRatio, wheels[3].LongitudinalSlipRatio)
                    : 0.0;
                if (spec.IsFrontAxleDriven)
                    maxRearSlip = System.Math.Max(maxRearSlip, System.Math.Max(wheels[0].LongitudinalSlipRatio, wheels[1].LongitudinalSlipRatio));
                if (maxRearSlip > 0.18)
                {
                    double cut = MathUtil.Clamp01((maxRearSlip - 0.18) * 3.5);
                    throttle *= (1.0 - 0.70 * cut);
                }
            }

            // Soft rev-limiter cut near redline
            double effectiveThrottle = pt.ShiftTimerSeconds > 0.0 ? 0.0 : throttle;
            if (pt.EngineRpm >= spec.RedlineRpm)
                effectiveThrottle = 0.0;

            // Nitrous activation (causal powertrain boost governed by SessionCapabilityFlags.AllowNitrous)
            bool canFireNitrous =
                sessionCapabilities.AllowNitrous &&
                input.NitrousPressed &&
                pt.NitrousRemainingSeconds > 0.0 &&
                pt.CurrentGear > 0 &&
                effectiveThrottle > 0.65 &&
                pt.EngineRpm > 2200.0 &&
                pt.EngineRpm < spec.RedlineRpm - 80.0;

            pt.IsNitrousActive = canFireNitrous;
            if (canFireNitrous)
                pt.NitrousRemainingSeconds = System.Math.Max(0.0, pt.NitrousRemainingSeconds - fixedDt);

            double basePeakTorque = spec.EvaluateEnginePeakTorqueNm(pt.EngineRpm);
            double pumpingFrictionTorque = spec.EngineFrictionTorqueNmPerKRpm * (pt.EngineRpm / 1000.0);
            double combustionTorque = (basePeakTorque * effectiveThrottle + (canFireNitrous ? spec.NitrousBonusTorqueNm : 0.0))
                * MathUtil.Clamp01(engineTorqueScale);

            // Overheating coolant power derate above 118 C
            if (profile.EnableThermalSimulation && pt.CoolantTemperatureCelsius > 118.0)
            {
                double derate = MathUtil.Clamp(1.0 - (pt.CoolantTemperatureCelsius - 118.0) * 0.025, 0.55, 1.0);
                combustionTorque *= derate;
            }

            double netEngineTorque = combustionTorque - pumpingFrictionTorque * (1.0 - 0.6 * effectiveThrottle);
            pt.CurrentEngineTorqueNm = netEngineTorque;
            pt.EngineLoadNormalized = MathUtil.Clamp01(effectiveThrottle * (0.35 + 0.65 * (basePeakTorque / 500.0)));
            pt.IsRevLimiterActive = pt.EngineRpm >= spec.RedlineRpm && throttle > 0.05;

            // Progressive launch clutch modulation: slips near ~2,800 rpm at launch and locks smoothly once rolling
            // Driven-wheel average speed (RWD keeps the original rear-only expression bit-for-bit).
            double rearAvgWheelOmega = 0.5 * (wheels[2].AngularVelocityRadPerSec + wheels[3].AngularVelocityRadPerSec);
            if (spec.Drivetrain != DrivetrainLayout.RearWheelDrive)
            {
                double frontAvgWheelOmega = 0.5 * (wheels[0].AngularVelocityRadPerSec + wheels[1].AngularVelocityRadPerSec);
                rearAvgWheelOmega = MathUtil.Lerp(rearAvgWheelOmega, frontAvgWheelOmega, spec.FrontTorqueShare);
            }
            double coupledWheelEngineRpm = System.Math.Abs(rearAvgWheelOmega * gearRatio) * (60.0 / (2.0 * System.Math.PI));
            const double launchTargetRpm = 2850.0;

            if (pt.CurrentGear == 0 || pt.ShiftTimerSeconds > 0.0)
            {
                pt.ClutchEngagement = 0.0;
            }
            else
            {
                double manualClutchEngage = 1.0 - MathUtil.Clamp01(input.ClutchDisengage);
                double speedLockRatio = MathUtil.Clamp01((coupledWheelEngineRpm - spec.IdleRpm) / (launchTargetRpm - spec.IdleRpm));
                double launchSlipEngage = effectiveThrottle > 0.05
                    ? MathUtil.Lerp(0.42, 1.0, speedLockRatio)
                    : speedLockRatio;
                pt.ClutchEngagement = manualClutchEngage * launchSlipEngage;
            }

            if (absGearRatio < 1e-4 || pt.ClutchEngagement <= 1e-3)
            {
                // Free-revving engine
                double engineOmega = pt.EngineRpm * (2.0 * System.Math.PI / 60.0);
                engineOmega += (netEngineTorque / spec.EngineInertiaKgM2) * fixedDt;
                pt.EngineRpm = MathUtil.Clamp(engineOmega * (60.0 / (2.0 * System.Math.PI)), spec.IdleRpm, spec.RedlineRpm + 250.0);
            }
            else
            {
                // Reflected engine rotational inertia on each RWD wheel: I_eff = I_wheel + 0.5 * clutch * I_engine * G^2
                double reflectedPerRearWheel = 0.5 * pt.ClutchEngagement * spec.EngineInertiaKgM2 * absGearRatio * absGearRatio;
                if (spec.Drivetrain == DrivetrainLayout.RearWheelDrive)
                {
                    outEffectiveWheelInertiaKgM2[2] = spec.WheelRotationalInertiaKgM2 + reflectedPerRearWheel;
                    outEffectiveWheelInertiaKgM2[3] = spec.WheelRotationalInertiaKgM2 + reflectedPerRearWheel;
                }
                else
                {
                    double frontShare = spec.FrontTorqueShare;
                    outEffectiveWheelInertiaKgM2[0] = spec.WheelRotationalInertiaKgM2 + reflectedPerRearWheel * frontShare;
                    outEffectiveWheelInertiaKgM2[1] = spec.WheelRotationalInertiaKgM2 + reflectedPerRearWheel * frontShare;
                    outEffectiveWheelInertiaKgM2[2] = spec.WheelRotationalInertiaKgM2 + reflectedPerRearWheel * (1.0 - frontShare);
                    outEffectiveWheelInertiaKgM2[3] = spec.WheelRotationalInertiaKgM2 + reflectedPerRearWheel * (1.0 - frontShare);
                }

                double launchFloorRpm = MathUtil.Lerp(spec.IdleRpm, launchTargetRpm, effectiveThrottle * (1.0 - pt.ClutchEngagement * 0.65));
                double signedCoupledRpm = rearAvgWheelOmega * gearRatio * (60.0 / (2.0 * System.Math.PI));
                double targetRpm = System.Math.Max(launchFloorRpm, signedCoupledRpm);
                pt.EngineRpm = MathUtil.Lerp(pt.EngineRpm, targetRpm, MathUtil.Clamp01((8.0 + 22.0 * pt.ClutchEngagement) * fixedDt));
                pt.EngineRpm = MathUtil.Clamp(pt.EngineRpm, spec.IdleRpm, spec.RedlineRpm + 250.0);

                if (pt.EngineRpm <= spec.IdleRpm + 50.0 && effectiveThrottle < 0.05 && brake > 0.1)
                    netEngineTorque = System.Math.Max(0.0, netEngineTorque);

                // Slipping launch clutch still transmits full engine torque to the input shaft (excess power dissipates as clutch slip heat)
                double torqueTransferFactor = effectiveThrottle > 0.05
                    ? System.Math.Max(pt.ClutchEngagement, 0.88 * (1.0 - MathUtil.Clamp01(input.ClutchDisengage)))
                    : pt.ClutchEngagement;
                double totalAxleTorque = netEngineTorque * gearRatio * 0.92 * torqueTransferFactor;

                if (spec.Drivetrain == DrivetrainLayout.RearWheelDrive)
                {
                    // 1.5-way Limited-Slip Differential (LSD) opposing RearLeft vs RearRight wheel-speed difference
                    double omegaDiff = wheels[2].AngularVelocityRadPerSec - wheels[3].AngularVelocityRadPerSec;
                    double lsdMaxBiasTorque = System.Math.Abs(totalAxleTorque) * setup.LsdLockingCoefficient + 120.0 * setup.LsdLockingCoefficient;
                    double lsdTransfer = MathUtil.Clamp(omegaDiff * 85.0 * setup.LsdLockingCoefficient, -lsdMaxBiasTorque, lsdMaxBiasTorque);

                    outDriveTorqueNm[2] = 0.5 * totalAxleTorque - lsdTransfer;
                    outDriveTorqueNm[3] = 0.5 * totalAxleTorque + lsdTransfer;
                }
                else
                {
                    // FWD / AWD: static center split, then the same LSD model applied per driven axle.
                    // [Prototype / Non-Final — PHYS-MODEL DEFERRED]
                    double frontAxleTorque = totalAxleTorque * spec.FrontTorqueShare;
                    double rearAxleTorque = totalAxleTorque - frontAxleTorque;
                    DistributeAxleTorqueWithLsd(setup, frontAxleTorque, wheels[0], wheels[1], out outDriveTorqueNm[0], out outDriveTorqueNm[1]);
                    DistributeAxleTorqueWithLsd(setup, rearAxleTorque, wheels[2], wheels[3], out outDriveTorqueNm[2], out outDriveTorqueNm[3]);
                }
            }

            // Coolant thermal update (heat rises with RPM, throttle, and Nitrous; cools with forward airflow)
            if (profile.EnableThermalSimulation)
            {
                double forwardAirSpeed = System.Math.Max(0.0, Vec3.Dot(rb.LinearVelocity, rb.Orientation.Forward));
                double rpmRatio = pt.EngineRpm / spec.RedlineRpm;
                double heatLoad = (0.32 + 1.45 * effectiveThrottle * rpmRatio * rpmRatio)
                    * (canFireNitrous ? spec.NitrousThermalPowerScale : 1.0)
                    * profile.ThermalAccumulationScale
                    * (1.0 + MathUtil.Clamp01(coolingDamageNormalized) * 1.2);

                double radiatorCooling = (pt.CoolantTemperatureCelsius > ThermostatTargetC)
                    ? (0.045 + 0.0042 * forwardAirSpeed) * (pt.CoolantTemperatureCelsius - ThermostatTargetC)
                    : 0.005 * (pt.CoolantTemperatureCelsius - AmbientTempC);

                pt.CoolantTemperatureCelsius += (heatLoad - radiatorCooling) * fixedDt;
                pt.CoolantTemperatureCelsius = MathUtil.Clamp(pt.CoolantTemperatureCelsius, AmbientTempC, 145.0);
            }

            // Friction brakes (front/rear brake bias, brake thermal fade, optional ABS, rear handbrake)
            double frontAxleBrake = spec.MaxTotalBrakeTorqueNm * setup.BrakeBiasFront * brake;
            double rearAxleBrake = spec.MaxTotalBrakeTorqueNm * (1.0 - setup.BrakeBiasFront) * brake;

            outBrakeTorqueNm[0] = 0.5 * frontAxleBrake;
            outBrakeTorqueNm[1] = 0.5 * frontAxleBrake;
            outBrakeTorqueNm[2] = 0.5 * rearAxleBrake + 0.5 * spec.HandbrakeRearTorqueNm * handbrake;
            outBrakeTorqueNm[3] = 0.5 * rearAxleBrake + 0.5 * spec.HandbrakeRearTorqueNm * handbrake;

            double airSpeedAbs = rb.LinearVelocity.Length;
            for (int i = 0; i < 4; i++)
            {
                bool allowWheelAbs = profile.AllowElectronicAssists && input.RequestElectronicAssists && !(i >= 2 && handbrake > 0.1);
                if (allowWheelAbs && wheels[i].IsGrounded && wheels[i].LongitudinalSlipRatio < -0.15)
                {
                    double absRelease = MathUtil.Clamp01((-wheels[i].LongitudinalSlipRatio - 0.15) * 5.0);
                    outBrakeTorqueNm[i] *= (1.0 - 0.80 * absRelease);
                }

                if (profile.EnableThermalSimulation)
                {
                    if (wheels[i].BrakeTemperatureCelsius > 520.0)
                    {
                        double fade = MathUtil.Clamp(1.0 - (wheels[i].BrakeTemperatureCelsius - 520.0) * 0.0015, 0.45, 1.0);
                        outBrakeTorqueNm[i] *= fade;
                    }

                    double brakePower = outBrakeTorqueNm[i] * System.Math.Abs(wheels[i].AngularVelocityRadPerSec);
                    double brakeHeating = brakePower * 0.00042 * profile.ThermalAccumulationScale;
                    double brakeCooling = (0.035 + 0.0055 * airSpeedAbs) * (wheels[i].BrakeTemperatureCelsius - AmbientTempC);
                    wheels[i].BrakeTemperatureCelsius = MathUtil.Clamp(
                        wheels[i].BrakeTemperatureCelsius + (brakeHeating - brakeCooling) * fixedDt,
                        AmbientTempC,
                        900.0);
                }
            }
        }

        private static void HandleGearboxShifting(
            in VehicleSpec spec,
            in VehicleSetup setup,
            in VehicleInputFrame input,
            RigidBody6Dof rb,
            ref PowertrainState pt,
            double fixedDt)
        {
            if (pt.ShiftTimerSeconds > 0.0)
            {
                pt.ShiftTimerSeconds = System.Math.Max(0.0, pt.ShiftTimerSeconds - fixedDt);
                return;
            }

            int maxForwardGear = setup.ForwardGearRatios.Length;

            if (input.ManualShiftDelta != 0)
            {
                int desired = System.Math.Clamp(pt.CurrentGear + input.ManualShiftDelta, -1, maxForwardGear);
                if (desired != pt.CurrentGear)
                {
                    RegisterShift(ref pt, desired);
                    pt.ShiftTimerSeconds = ShiftCutDurationSec;
                }
                return;
            }

            if (!input.AutoShiftAssist)
                return;

            double fwdSpeed = Vec3.Dot(rb.LinearVelocity, rb.Orientation.Forward);
            if (pt.CurrentGear > 0)
            {
                double currentRatio = GetTotalGearRatio(setup, pt.CurrentGear);
                double redlineWheelOmega = (spec.RedlineRpm * 2.0 * System.Math.PI / 60.0) / System.Math.Max(currentRatio, 0.1);
                double gearTopRoadSpeedMps = redlineWheelOmega * spec.WheelRadiusMeters;

                // Validate road speed >= 86% of current gear top speed so wheelspin never false-shifts into 2nd gear and hunts
                if (pt.EngineRpm >= spec.RedlineRpm * 0.93 &&
                    fwdSpeed >= gearTopRoadSpeedMps * 0.86 &&
                    pt.CurrentGear < maxForwardGear)
                {
                    RegisterShift(ref pt, pt.CurrentGear + 1);
                    pt.ShiftTimerSeconds = ShiftCutDurationSec;
                }
                else if (pt.CurrentGear > 1)
                {
                    double lowerRatio = GetTotalGearRatio(setup, pt.CurrentGear - 1);
                    double rpmInLowerGear = (fwdSpeed / spec.WheelRadiusMeters) * lowerRatio * (60.0 / (2.0 * System.Math.PI));
                    // [Prototype / Non-Final — PHYS-MODEL DEFERRED] Sport downshift: aggressive under braking (0.62), hysteresis-safe on cruise (0.44)
                    double downshiftRpmFraction = input.Brake > 0.15 ? 0.62 : 0.44;
                    if (pt.EngineRpm <= spec.RedlineRpm * downshiftRpmFraction && rpmInLowerGear < spec.RedlineRpm * 0.84)
                    {
                        RegisterShift(ref pt, pt.CurrentGear - 1);
                        pt.ShiftTimerSeconds = ShiftCutDurationSec;
                    }
                }
            }
            else if (pt.CurrentGear == 0 && input.Throttle > 0.1 && fwdSpeed >= -0.5)
            {
                RegisterShift(ref pt, 1);
            }
        }

        private static void RegisterShift(ref PowertrainState pt, int newGear)
        {
            if (newGear == pt.CurrentGear)
                return;
            pt.LastShiftDirection = newGear > pt.CurrentGear ? 1 : -1;
            pt.ShiftEventCounter++;
            pt.CurrentGear = newGear;
        }

        private static void DistributeAxleTorqueWithLsd(
            in VehicleSetup setup,
            double axleTorque,
            in WheelDynamicState left,
            in WheelDynamicState right,
            out double leftTorqueNm,
            out double rightTorqueNm)
        {
            double omegaDiff = left.AngularVelocityRadPerSec - right.AngularVelocityRadPerSec;
            double lsdMaxBiasTorque = System.Math.Abs(axleTorque) * setup.LsdLockingCoefficient + 120.0 * setup.LsdLockingCoefficient;
            double lsdTransfer = MathUtil.Clamp(omegaDiff * 85.0 * setup.LsdLockingCoefficient, -lsdMaxBiasTorque, lsdMaxBiasTorque);
            if (System.Math.Abs(axleTorque) < 1e-9)
                lsdTransfer = 0.0;

            leftTorqueNm = 0.5 * axleTorque - lsdTransfer;
            rightTorqueNm = 0.5 * axleTorque + lsdTransfer;
        }

        private static double GetTotalGearRatio(in VehicleSetup setup, int gear)
        {
            if (gear == -1)
                return setup.ReverseGearRatio * setup.FinalDriveRatio;
            if (gear <= 0 || gear > setup.ForwardGearRatios.Length)
                return 0.0;
            return setup.ForwardGearRatios[gear - 1] * setup.FinalDriveRatio;
        }
    }
}
