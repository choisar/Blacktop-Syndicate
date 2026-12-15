using System.Collections.Generic;
using System.Linq;
using Blacktop.Core.Collision;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Math;
using Blacktop.Core.Physics;
using Blacktop.Core.Profiles;
using Xunit;

namespace Blacktop.Core.Tests
{
    /// <summary>R01 / T3-3: four-vehicle roster, FWD/RWD/AWD torque routing, per-vehicle insurance economics.</summary>
    public sealed class VehicleRosterAndDrivetrainTests
    {
        private static VehicleSimulation CreateSim(VehicleSpec spec) =>
            new VehicleSimulation(
                spec,
                PrototypeVehicleCatalog.CreateBaselineSetup(),
                PhysicsProfilePresets.CreatePrototypeCompetitive(),
                SessionCapabilityFlags.OpenWorldAndHeistDirection,
                new AnalyticWorldCollisionQuery(0.0, 1.0),
                new Vec3(0.0, 0.62, 0.0),
                Quat.Identity);

        private static VehiclePhysicalState RunLaunch(VehicleSpec spec, int ticks, out VehicleSimulation sim)
        {
            sim = CreateSim(spec);
            VehicleInputFrame settle = new VehicleInputFrame(brake: 1.0);
            for (int i = 0; i < 120; i++)
                sim.Step(settle);
            VehicleInputFrame launch = new VehicleInputFrame(throttle: 1.0, requestElectronicAssists: false);
            for (int i = 0; i < ticks; i++)
                sim.Step(launch);
            return sim.CurrentState;
        }

        private static (double Front, double Rear) AxleDriveTorque(VehicleSimulation sim) =>
            (sim.GetLastDriveTorqueNm(WheelIndex.FrontLeft) + sim.GetLastDriveTorqueNm(WheelIndex.FrontRight),
             sim.GetLastDriveTorqueNm(WheelIndex.RearLeft) + sim.GetLastDriveTorqueNm(WheelIndex.RearRight));

        [Fact]
        public void Roster_HasFourUniqueVehiclesCoveringAllDrivetrains()
        {
            IReadOnlyList<VehicleRosterEntry> all = VehicleRosterCatalog.All;
            Assert.Equal(4, all.Count);
            Assert.Equal(4, all.Select(e => e.SpecId).Distinct().Count());
            Assert.Contains(all, e => e.Drivetrain == DrivetrainLayout.FrontWheelDrive);
            Assert.Contains(all, e => e.Drivetrain == DrivetrainLayout.RearWheelDrive);
            Assert.Contains(all, e => e.Drivetrain == DrivetrainLayout.AllWheelDrive);

            foreach (VehicleRosterEntry entry in all)
            {
                VehicleSpec spec = entry.CreateSpec();
                Assert.Equal(entry.SpecId, spec.VehicleId);
                Assert.Equal(entry.Drivetrain, spec.Drivetrain);
            }

            Assert.NotNull(VehicleRosterCatalog.Find("proto_coupe_rwd_30t"));
            Assert.Null(VehicleRosterCatalog.Find("nope"));
        }

        [Fact]
        public void LegacySpec_DefaultsToRearWheelDriveWithZeroFrontShare()
        {
            VehicleSpec spec = PrototypeVehicleCatalog.CreateEarly2000sTurboCoupeSpec();
            Assert.Equal(DrivetrainLayout.RearWheelDrive, spec.Drivetrain);
            Assert.Equal(0.0, spec.FrontTorqueShare);
            Assert.False(spec.IsFrontAxleDriven);
        }

        [Fact]
        public void FrontWheelDrive_PutsTractionOnFrontAxleOnly()
        {
            VehiclePhysicalState s = RunLaunch(PrototypeVehicleCatalog.CreateCompactFwdEntryCoupeSpec(), 90, out VehicleSimulation sim);
            (double front, double rear) = AxleDriveTorque(sim);
            Assert.True(front > 100.0, $"FWD front drive torque {front:F0} Nm");
            Assert.Equal(0.0, rear);
            Assert.True(s.ForwardSpeedMps > 2.0);
        }

        [Fact]
        public void RearWheelDrive_PutsTractionOnRearAxleOnly()
        {
            RunLaunch(PrototypeVehicleCatalog.CreateTrackGtRwdSpec(), 90, out VehicleSimulation sim);
            (double front, double rear) = AxleDriveTorque(sim);
            Assert.True(rear > 100.0, $"RWD rear drive torque {rear:F0} Nm");
            Assert.Equal(0.0, front);
        }

        [Fact]
        public void AllWheelDrive_DrivesBothAxles()
        {
            VehicleSpec spec = PrototypeVehicleCatalog.CreateHeavyAwdHeistSuvSpec();
            RunLaunch(spec, 90, out VehicleSimulation sim);
            (double front, double rear) = AxleDriveTorque(sim);
            Assert.True(front > 100.0, $"AWD front drive torque {front:F0} Nm");
            Assert.True(rear > 100.0, $"AWD rear drive torque {rear:F0} Nm");
            Assert.Equal(spec.FrontTorqueShare, front / (front + rear), 6);
        }

        [Fact]
        public void EveryRosterVehicle_AcceleratesDeterministically()
        {
            foreach (VehicleRosterEntry entry in VehicleRosterCatalog.All)
            {
                VehiclePhysicalState a = RunLaunch(entry.CreateSpec(), 360, out _);
                VehiclePhysicalState b = RunLaunch(entry.CreateSpec(), 360, out _);
                Assert.Equal(a.Position, b.Position);
                Assert.Equal(a.LinearVelocity, b.LinearVelocity);
                Assert.True(a.ForwardSpeedMps > 7.0, $"{entry.SpecId} reached only {a.ForwardSpeedMps:F2} m/s in 3 s");
                Assert.True(System.Math.Abs(a.Position.X) < 1.5, $"{entry.SpecId} drifted sideways {a.Position.X:F2} m on a straight launch");
            }
        }

        [Fact]
        public void PerVehicleQuote_ScalesWithBaseValue()
        {
            InsuranceDomainService insurance = new InsuranceDomainService();
            InsuranceRiskState risk = new InsuranceRiskState("acct", initialRiskScore: 10.0);
            VehicleRosterEntry budget = VehicleRosterCatalog.Find("proto_compact_fwd_16")!;
            VehicleRosterEntry exotic = VehicleRosterCatalog.Find("proto_track_gt_rwd_50")!;

            VehicleInsuranceQuote qBudget = insurance.ComputeVehicleQuote(risk, budget.BaseValueCredits, "v1");
            VehicleInsuranceQuote qExotic = insurance.ComputeVehicleQuote(risk, exotic.BaseValueCredits, "v2");

            Assert.True(qExotic.PremiumCredits > qBudget.PremiumCredits);
            Assert.True(qExotic.DeductibleCapCredits > qBudget.DeductibleCapCredits);
        }

        [Fact]
        public void BudgetVehicle_RecoversRiskFasterThanExoticOverSameCleanDistance()
        {
            InsuranceDomainService insurance = new InsuranceDomainService();
            InsuranceRiskState riskA = new InsuranceRiskState("a", initialRiskScore: 40.0);
            InsuranceRiskState riskB = new InsuranceRiskState("b", initialRiskScore: 40.0);

            OwnedVehicleRecord budgetCar = VehicleRosterCatalog.Find("proto_compact_fwd_16")!.CreateOwnedRecord("car_a");
            OwnedVehicleRecord exoticCar = VehicleRosterCatalog.Find("proto_track_gt_rwd_50")!.CreateOwnedRecord("car_b");

            double recA = insurance.ApplyCleanDrivingRecovery(riskA, 5000.0, VehicleRosterCatalog.ResolveRecoveryScale(budgetCar));
            double recB = insurance.ApplyCleanDrivingRecovery(riskB, 5000.0, VehicleRosterCatalog.ResolveRecoveryScale(exoticCar));

            Assert.True(recA > recB, $"budget {recA:F2} vs exotic {recB:F2}");
        }

        [Fact]
        public void ReliefGrantRecord_UsesBudgetRecoveryScaleAndStaysWorthless()
        {
            GarageRecoveryAndReliefService garageService = new GarageRecoveryAndReliefService();
            PlayerGarageState garage = new PlayerGarageState("drv");
            OwnedVehicleRecord? relief = garageService.RecordLowestTierPveClear(garage, "relief_1");
            Assert.NotNull(relief);
            Assert.Equal(VehicleRosterCatalog.All[0].PriceBandRecoveryScale, VehicleRosterCatalog.ResolveRecoveryScale(relief!));
            Assert.Equal(0, relief!.ResaleValueCredits);
            Assert.Equal(0, relief.ScrapValueCredits);
        }

        [Fact]
        public void PurchasedRecord_HasStockPartsAndNonReliefEconomics()
        {
            VehicleRosterEntry gt = VehicleRosterCatalog.Find("proto_track_gt_rwd_50")!;
            OwnedVehicleRecord rec = gt.CreateOwnedRecord("gt_1");
            Assert.False(rec.IsReliefGrant);
            Assert.Equal(gt.ScrapValueCredits, rec.ScrapValueCredits);
            Assert.All(rec.InstalledParts, p => Assert.Equal(PartOwnershipOrigin.Stock, p.Origin));
            Assert.Equal(3, rec.InstalledParts.Count);
        }
    }
}
