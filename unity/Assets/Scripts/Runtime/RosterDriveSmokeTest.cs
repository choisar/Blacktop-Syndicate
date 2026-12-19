using System.Collections;
using System.Globalization;
using System.IO;
using Blacktop.Core.Domain.GameFlow;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Race;
using Blacktop.Core.Physics;
using Blacktop.Unity.Adapters;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// U-01 Play Mode check for the four roster vehicles. Editor-only and opt-in: it runs only when the file
    /// <c>unity/Temp/blacktop_roster_smoke.flag</c> exists when Play Mode starts (the flag is deleted on start so it
    /// runs once). Each vehicle is respawned at the track spawn, driven at full throttle for a few seconds, and one
    /// <c>[U-01 RosterSmoke]</c> console line reports speed reached plus peak front/rear drive torque, so FWD/AWD
    /// front-axle torque reaching PhysX can be confirmed from the console / Unity CLI without a human driver.
    /// </summary>
    public sealed class RosterDriveSmokeTest : MonoBehaviour
    {
        public const string FlagFileName = "blacktop_roster_smoke.flag";
        public const string PartsFlagFileName = "blacktop_parts_smoke.flag";
        public const string DiagFlagFileName = "blacktop_diag_smoke.flag";
        public const string WorldFlagFileName = "blacktop_world_smoke.flag";
        public const string TrafficFlagFileName = "blacktop_traffic_smoke.flag";
        private const float SettleSeconds = 0.8f;
        private const float DriveSeconds = 4.0f;

        public VehicleSimulationBridge bridge;
        public GameSessionFlowController flowController;
        public Phase2DomainSessionController domainController;
        public Phase2HudOverlay hudOverlay;
        public WorldZoneRuntime zoneRuntime;
        public VehicleGadgetController gadgetController;
        public Phase2WorldEntitiesController worldEntities;

        public static string FlagPath => TempPath(FlagFileName);
        public static string PartsFlagPath => TempPath(PartsFlagFileName);
        public static string DiagFlagPath => TempPath(DiagFlagFileName);
        public static string WorldFlagPath => TempPath(WorldFlagFileName);
        public static string TrafficFlagPath => TempPath(TrafficFlagFileName);

        private static string TempPath(string file) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", file));

        private void Start()
        {
            if (!Application.isEditor || bridge == null)
                return;

            bool roster = ConsumeFlag(FlagPath);
            bool parts = ConsumeFlag(PartsFlagPath) && domainController != null;
            bool diag = ConsumeFlag(DiagFlagPath) && domainController != null && hudOverlay != null;
            bool world = ConsumeFlag(WorldFlagPath) && zoneRuntime != null && flowController != null;
            bool traffic = File.Exists(TrafficFlagPath);
            if (roster || parts || diag || world || traffic)
                StartCoroutine(RunAll(roster, parts, diag, world));
        }

        private static bool ConsumeFlag(string path)
        {
            if (!File.Exists(path))
                return false;
            try { File.Delete(path); } catch (IOException) { }
            return true;
        }

        private IEnumerator RunAll(bool roster, bool parts, bool diag, bool world)
        {
            if (world)
                yield return RunWorldZones();
            if (ConsumeFlag(TrafficFlagPath) && worldEntities != null && domainController != null && flowController != null)
                yield return RunCivilianTraffic();
            if (!roster && !parts && !diag)
                yield break;
            if (roster)
                yield return RunRoster();
            if (parts)
                yield return RunPartsLoop();
            if (diag)
                yield return RunDiagnosticTiers();
        }

        /// <summary>
        /// U-04 check: teleport through the four districts (zone ids, COMPETITIVE only on the circuit, port gravel grip
        /// 0.82), drive out of the ring's north exit into the urban grid, then start the three existing modes on the
        /// new map. Logs <c>[U-04 WorldSmoke]</c> lines.
        /// </summary>
        private IEnumerator RunWorldZones()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            int pass = 0, total = 0;
            void Check(string name, bool ok, string detail)
            {
                total++;
                if (ok) pass++;
                Debug.Log($"[U-04 WorldSmoke] {(ok ? "PASS" : "FAIL")} {name}: {detail}");
            }

            yield return new WaitForSeconds(0.5f);
            if (flowController.CurrentPhase == GameFlowPhase.GarageHub)
                flowController.EnterFreeRoam();
            bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride { Active = true, Brake = 1f });

            (string Zone, Vector3 Pos, string Profile)[] stops =
            {
                ("zone_urban", new Vector3(0f, 0.9f, 440f), "STREET_ACTION"),
                ("zone_circuit", new Vector3(-210f, 0.9f, 0f), "COMPETITIVE"),
                ("zone_highway", new Vector3(640f, 0.9f, 0f), "STREET_ACTION"),
                ("zone_port", new Vector3(0f, 0.9f, -440f), "STREET_ACTION"),
            };
            for (int i = 0; i < stops.Length; i++)
            {
                bridge.PhysxVehicle.TeleportAndReset(stops[i].Pos, Quaternion.identity);
                yield return new WaitForSeconds(1.2f);
                VehicleSimulation sim = bridge.Simulation;
                string detail = string.Format(inv, "zone={0} profile={1} nitrous={2} grip={3:F2}",
                    zoneRuntime.CurrentZoneId, sim.ActiveProfile.ProfileId, sim.SessionCapabilities.AllowNitrous,
                    sim.CurrentState.FrontLeft.SurfaceFrictionScale);
                bool ok = zoneRuntime.CurrentZoneId == stops[i].Zone && sim.ActiveProfile.ProfileId == stops[i].Profile;
                if (stops[i].Zone == "zone_port")
                    ok &= System.Math.Abs(sim.CurrentState.FrontLeft.SurfaceFrictionScale - 0.82) < 1e-3;
                Check("teleport " + stops[i].Zone, ok, detail);
            }

            // Drive out of the north exit: start on the ring (circuit, COMPETITIVE) heading +Z at x = 0.
            bridge.PhysxVehicle.TeleportAndReset(new Vector3(0f, 0.9f, 200f), Quaternion.identity);
            yield return new WaitForSeconds(1.0f);
            int switchesBefore = zoneRuntime.ProfileSwitchCount;
            bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride { Active = true, Throttle = 1f });
            yield return new WaitForSeconds(7f);
            VehicleSimulation drove = bridge.Simulation;
            Check("drive ring -> urban through north exit",
                zoneRuntime.CurrentZoneId == "zone_urban" && drove.ActiveProfile.ProfileId == "STREET_ACTION"
                    && zoneRuntime.ProfileSwitchCount > switchesBefore,
                string.Format(inv, "pos=({0:F0},{1:F0}) zone={2} profile={3} note='{4}'",
                    drove.CurrentState.Position.X, drove.CurrentState.Position.Z, zoneRuntime.CurrentZoneId,
                    drove.ActiveProfile.ProfileId, zoneRuntime.LastTransitionNote));
            bridge.ClearExternalDriverOverride();

            // Existing modes still start on the new map (spawn / ring untouched).
            PlayableGameMode[] modes = { PlayableGameMode.IllegalStreetRace, PlayableGameMode.ArmoredConvoyHeist, PlayableGameMode.OfficialCircuitRace };
            for (int m = 0; m < modes.Length; m++)
            {
                flowController.ReturnToGarage();
                yield return null;
                bridge.Simulation.RestorePersistedCondition(0.0, 0.0, 0.0, 0.0, 0.0);
                bool[] savedGadgets = null;
                if (modes[m] == PlayableGameMode.OfficialCircuitRace && gadgetController != null)
                {
                    // Official scrutineering requires zero mounted gadgets (existing RACE-01 rule): strip them for this check.
                    savedGadgets = new[] { gadgetController.equipHarpoon, gadgetController.equipWinch, gadgetController.equipRammingBumper,
                        gadgetController.equipEmpEmitter, gadgetController.equipSmokeDispenser };
                    gadgetController.equipHarpoon = gadgetController.equipWinch = gadgetController.equipRammingBumper =
                        gadgetController.equipEmpEmitter = gadgetController.equipSmokeDispenser = false;
                    gadgetController.RefreshLoadoutComposition();
                }
                bool started = flowController.StartGameMode(modes[m]);
                yield return new WaitForSeconds(4.5f);
                bool running = flowController.CurrentPhase == GameFlowPhase.ActiveRun && flowController.ActiveMode == modes[m];
                Check("mode " + modes[m], started && running,
                    $"started={started} phase={flowController.CurrentPhase} mode={flowController.ActiveMode} profile={bridge.Simulation.ActiveProfile.ProfileId}");
                if (savedGadgets != null)
                {
                    flowController.ReturnToGarage();
                    gadgetController.equipHarpoon = savedGadgets[0];
                    gadgetController.equipWinch = savedGadgets[1];
                    gadgetController.equipRammingBumper = savedGadgets[2];
                    gadgetController.equipEmpEmitter = savedGadgets[3];
                    gadgetController.equipSmokeDispenser = savedGadgets[4];
                    gadgetController.RefreshLoadoutComposition();
                }
            }

            flowController.ReturnToGarage();
            yield return new WaitForSeconds(1.0f);
            Camera cam = Camera.main;
            Debug.Log(string.Format(inv,
                "[U-04 WorldSmoke] end state: phase={0} mode={1} car=({2:F1},{3:F1},{4:F1}) cam={5} hudTab={6}",
                flowController.CurrentPhase, flowController.ActiveMode,
                bridge.Simulation.CurrentState.Position.X, bridge.Simulation.CurrentState.Position.Y, bridge.Simulation.CurrentState.Position.Z,
                cam != null ? string.Format(inv, "({0:F1},{1:F1},{2:F1}) enabled={3}", cam.transform.position.x, cam.transform.position.y, cam.transform.position.z, cam.enabled) : "none",
                hudOverlay != null ? hudOverlay.ActiveTab.ToString() : "n/a"));
            Debug.Log($"[U-04 WorldSmoke] done: {pass}/{total} PASS");
        }

        /// <summary>
        /// U-05 check: Free Roam spawns the civilian pool, repeated deliberate rams on civilians keep the insurance risk
        /// score unchanged while resetting the clean-driving distance, far-away civilians are recycled around the player,
        /// and leaving Free Roam removes the pool. Logs <c>[U-05 TrafficSmoke]</c> lines.
        /// </summary>
        private IEnumerator RunCivilianTraffic()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            int pass = 0, total = 0;
            void Check(string name, bool ok, string detail)
            {
                total++;
                if (ok) pass++;
                Debug.Log($"[U-05 TrafficSmoke] {(ok ? "PASS" : "FAIL")} {name}: {detail}");
            }

            flowController.ReturnToGarage();
            yield return null;
            flowController.EnterFreeRoam();
            bridge.PhysxVehicle.TeleportAndReset(new Vector3(0f, 0.9f, 300f), Quaternion.identity);
            bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride { Active = true, Brake = 1f });
            yield return new WaitForSeconds(3f);
            Check("pool spawned in Free Roam", worldEntities.ActiveCivilianCount == Phase2WorldEntitiesController.DefaultCivilianCount,
                $"count={worldEntities.ActiveCivilianCount}");

            double riskBefore = domainController.AccountRisk.InsuranceRiskScore;
            int hitsBefore = domainController.LiveCivilianCollisionCount;
            double cleanBeforeLastRam = 0.0;
            for (int attempt = 0; attempt < 14 && domainController.LiveCivilianCollisionCount - hitsBefore < 5; attempt++)
            {
                Vector3 me = bridge.Simulation.CurrentState.Position.ToUnity();
                if (!worldEntities.TryGetNearestCivilian(me, out Vector3 civPos, out Vector3 civFwd, out _))
                    break;
                Vector3 flatFwd = new Vector3(civFwd.x, 0f, civFwd.z).normalized;
                if (flatFwd.sqrMagnitude < 1e-4f) flatFwd = Vector3.forward;
                Vector3 start = civPos + flatFwd * 14f + Vector3.up * 0.6f; // in front of it, facing it (head-on ram)
                bridge.PhysxVehicle.TeleportAndReset(start, Quaternion.LookRotation(-flatFwd, Vector3.up));
                bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride { Active = true, Brake = 1f });
                yield return new WaitForSeconds(0.4f);
                cleanBeforeLastRam = domainController.AccountRisk.CleanDrivingDistanceMeters;
                bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride { Active = true, Throttle = 1f });
                yield return new WaitForSeconds(1.6f);
            }
            bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride { Active = true, Brake = 1f });
            int hits = domainController.LiveCivilianCollisionCount - hitsBefore;
            double riskAfter = domainController.AccountRisk.InsuranceRiskScore;
            Check("rammed civilians several times", hits >= 3, $"liveCivilianHits={hits}");
            Check("insurance risk unchanged by civilian hits", System.Math.Abs(riskAfter - riskBefore) < 1e-9,
                string.Format(inv, "risk {0:F1} -> {1:F1} ({2})", riskBefore, riskAfter, domainController.AccountRisk.RiskTier));
            Check("clean distance reset after hit", domainController.AccountRisk.CleanDrivingDistanceMeters < 60.0,
                string.Format(inv, "clean distance now {0:F1} m (was {1:F1} m before last ram)",
                    domainController.AccountRisk.CleanDrivingDistanceMeters, cleanBeforeLastRam));

            int recyclesBefore = worldEntities.CivilianRecycleCount;
            Vector3 far = new Vector3(960f, 0.9f, 0f);
            bridge.PhysxVehicle.TeleportAndReset(far, Quaternion.LookRotation(Vector3.left, Vector3.up));
            yield return new WaitForSeconds(2.5f);
            float maxDist = worldEntities.MaxCivilianDistanceFrom(far);
            Check("civilians recycle around the player", worldEntities.CivilianRecycleCount > recyclesBefore && maxDist <= 262f,
                string.Format(inv, "recycled={0} maxDistance={1:F0} m", worldEntities.CivilianRecycleCount - recyclesBefore, maxDist));

            bridge.ClearExternalDriverOverride();
            flowController.ReturnToGarage();
            yield return null;
            Check("pool removed outside Free Roam", worldEntities.ActiveCivilianCount == 0, $"count={worldEntities.ActiveCivilianCount}");
            bridge.ResetToSpawn();
            Debug.Log($"[U-05 TrafficSmoke] done: {pass}/{total} PASS");
        }

        /// <summary>U-03 check: free diagnosis costs 0, comparison report costs credits (refused when short), paid AI is disabled and bills 0.</summary>
        private IEnumerator RunDiagnosticTiers()
        {
            var garage = domainController.PlayerGarage;
            int savedCredits = garage.Credits;
            int pass = 0, total = 0;

            void Check(string name, bool ok, string detail)
            {
                total++;
                if (ok) pass++;
                Debug.Log($"[U-03 DiagSmoke] {(ok ? "PASS" : "FAIL")} {name}: {detail}");
            }

            garage.Credits = 2000;
            yield return DriveSample(3f, _ => { });
            hudOverlay.SaveBaselineStint();
            yield return DriveSample(3f, _ => { });

            var free = hudOverlay.RunLiveDiagnosis();
            Check("free NPC diagnosis costs 0", free != null && garage.Credits == 2000,
                $"findings={(free != null ? free.Findings.Count : -1)}, credits={garage.Credits}");

            int cost = hudOverlay.ComparisonReportCostCredits;
            var report = hudOverlay.CompareWithBaseline();
            Check("comparison report charges credits", report != null && garage.Credits == 2000 - cost,
                $"cost={cost}, credits={garage.Credits}, deltas={(report != null ? report.Deltas.Count : -1)}");

            garage.Credits = cost - 1;
            var refused = hudOverlay.CompareWithBaseline();
            Check("comparison refused when short", refused == null && garage.Credits == cost - 1,
                $"credits={garage.Credits}, status='{hudOverlay.DiagnosticTierStatus}'");

            var paid = hudOverlay.RequestPaidAiAdvice("why am I slow?");
            Check("paid AI disabled, bills 0, no credits", paid != null
                    && paid.Availability == Blacktop.Core.Diagnostics.PaidAdvisorAvailability.DisabledBillingDeferred
                    && paid.BilledUnits == 0 && garage.Credits == cost - 1,
                paid != null ? $"{paid.Availability}, billed={paid.BilledUnits}" : "null");

            garage.Credits = savedCredits;
            if (flowController != null) flowController.ReturnToGarage();
            Debug.Log($"[U-03 DiagSmoke] done: {pass}/{total} PASS");
        }

        /// <summary>
        /// U-02 check: buy + install Stage 2 turbo on the owned RS-30T (Garage Hub), confirm the live spec torque and
        /// scrutineering tier change, confirm the gadget rack fails scrutineering, drive 10 s with and without the turbo,
        /// then remove everything and restore credits. Logs <c>[U-02 PartsSmoke]</c> lines.
        /// </summary>
        private IEnumerator RunPartsLoop()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            yield return new WaitForSeconds(0.3f);

            if (!bridge.IsOwnedLoadoutActive)
                bridge.SwitchVehicleSpec(VehicleSimulationBridge.DefaultRosterSpecId, respawnAtSpawnPoint: true);

            var garage = domainController.PlayerGarage;
            int savedCredits = garage.Credits;
            garage.Credits = 50000;
            int pass = 0, total = 0;

            void Check(string name, bool ok, string detail)
            {
                total++;
                if (ok) pass++;
                Debug.Log($"[U-02 PartsSmoke] {(ok ? "PASS" : "FAIL")} {name}: {detail}");
            }

            double stockPeak = MaxTorque(bridge.Simulation.Spec);
            double stockSpeed = 0.0;
            yield return DriveSample(10f, v => stockSpeed = v);

            if (flowController != null) flowController.ReturnToGarage();
            yield return null;

            var buy = domainController.PurchasePart("am_turbo_stage2");
            var install = domainController.InstallPart("am_turbo_stage2");
            double tunedPeak = MaxTorque(bridge.Simulation.Spec);
            Check("buy+install stage2", buy == PartsShopResult.Ok && install == PartsShopResult.Ok, $"{buy}/{install}");
            Check("live spec torque x1.25", System.Math.Abs(tunedPeak / stockPeak - 1.25) < 1e-6,
                string.Format(inv, "{0:F0} -> {1:F0} Nm", stockPeak, tunedPeak));
            Check("loadout tier 3", domainController.ActiveLoadoutSummary.HighestPartTier == 3, $"tier={domainController.ActiveLoadoutSummary.HighestPartTier}");

            double tunedSpeed = 0.0;
            yield return DriveSample(10f, v => tunedSpeed = v);
            Check("stage2 faster over 10 s", tunedSpeed > stockSpeed + 0.5,
                string.Format(inv, "stock {0:F1} km/h vs tuned {1:F1} km/h", stockSpeed, tunedSpeed));

            if (flowController != null) flowController.ReturnToGarage();
            yield return null;
            domainController.PurchasePart("am_gadget_rack");
            domainController.InstallPart("am_gadget_rack");
            ScrutineeringResult sr = domainController.RunOfficialScrutineeringCheck();
            bool rackReason = sr != null && !sr.Passed && string.Join("|", sr.FailureReasons).Contains("gadget rack");
            Check("gadget rack fails scrutineering", rackReason, sr != null ? string.Join(" | ", sr.FailureReasons) : "null");

            domainController.UninstallPart("am_gadget_rack");
            domainController.UninstallPart("am_turbo_stage2");
            double restoredPeak = MaxTorque(bridge.Simulation.Spec);
            Check("remove restores stock torque", System.Math.Abs(restoredPeak - stockPeak) < 1e-6,
                string.Format(inv, "{0:F0} Nm", restoredPeak));

            // Leave the bought parts in inventory but restore the starting credits so the session is unchanged.
            garage.Credits = savedCredits;
            Debug.Log($"[U-02 PartsSmoke] done: {pass}/{total} PASS");
        }

        private IEnumerator DriveSample(float seconds, System.Action<double> report)
        {
            if (flowController != null && flowController.CurrentPhase == GameFlowPhase.GarageHub)
                flowController.EnterFreeRoam();
            bridge.ResetToSpawn();
            bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride { Active = true });
            yield return new WaitForSeconds(SettleSeconds);
            bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride { Active = true, Throttle = 1f });
            yield return new WaitForSeconds(seconds);
            report(bridge.Simulation.CurrentState.SpeedKph);
            bridge.ClearExternalDriverOverride();
        }

        private static double MaxTorque(VehicleSpec spec)
        {
            double m = 0.0;
            for (int i = 0; i < spec.TorqueCurveNmValues.Length; i++)
                if (spec.TorqueCurveNmValues[i] > m) m = spec.TorqueCurveNmValues[i];
            return m;
        }

        private IEnumerator RunRoster()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            yield return new WaitForSeconds(0.5f);

            // The flow starts in the Garage Hub, which holds the brakes every frame; drive in Free Roam instead.
            if (flowController != null && flowController.CurrentPhase == GameFlowPhase.GarageHub)
                flowController.EnterFreeRoam();
            yield return null;

            var roster = VehicleRosterCatalog.All;
            int passed = 0;
            for (int r = 0; r < roster.Count; r++)
            {
                VehicleRosterEntry entry = roster[r];
                if (!bridge.SwitchVehicleSpec(entry.SpecId, respawnAtSpawnPoint: true))
                {
                    Debug.LogWarning($"[U-01 RosterSmoke] {entry.SpecId}: switch failed");
                    continue;
                }

                bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride { Active = true });
                yield return new WaitForSeconds(SettleSeconds);

                bridge.SetExternalDriverOverride(new VehicleSimulationBridge.ExternalDriverOverride { Active = true, Throttle = 1f });
                double peakFront = 0.0, peakRear = 0.0;
                float t = 0f;
                while (t < DriveSeconds)
                {
                    yield return new WaitForFixedUpdate();
                    t += Time.fixedDeltaTime;
                    VehicleSimulation sim = bridge.Simulation;
                    double front = System.Math.Abs(sim.GetLastDriveTorqueNm(WheelIndex.FrontLeft)) + System.Math.Abs(sim.GetLastDriveTorqueNm(WheelIndex.FrontRight));
                    double rear = System.Math.Abs(sim.GetLastDriveTorqueNm(WheelIndex.RearLeft)) + System.Math.Abs(sim.GetLastDriveTorqueNm(WheelIndex.RearRight));
                    if (front > peakFront) peakFront = front;
                    if (rear > peakRear) peakRear = rear;
                }

                VehicleSimulation done = bridge.Simulation;
                DrivetrainLayout layout = done.Spec.Drivetrain;
                bool torqueOk = layout == DrivetrainLayout.RearWheelDrive ? peakRear > 1.0 && peakFront < 1e-6
                    : layout == DrivetrainLayout.FrontWheelDrive ? peakFront > 1.0 && peakRear < 1e-6
                    : peakFront > 1.0 && peakRear > 1.0;
                bool moved = done.CurrentState.SpeedKph > 10.0;
                if (torqueOk && moved)
                    passed++;

                Debug.Log(string.Format(inv,
                    "[U-01 RosterSmoke] {0} [{1}] {2} speed={3:F1} km/h after {4:F1}s, peakDriveTorque front={5:F0} Nm rear={6:F0} Nm, gear={7}",
                    entry.SpecId, layout, (torqueOk && moved) ? "PASS" : "FAIL",
                    done.CurrentState.SpeedKph, DriveSeconds, peakFront, peakRear, done.CurrentState.Powertrain.CurrentGear));
            }

            bridge.ClearExternalDriverOverride();
            bridge.SwitchVehicleSpec(VehicleSimulationBridge.DefaultRosterSpecId, respawnAtSpawnPoint: true);
            Debug.Log($"[U-01 RosterSmoke] done: {passed}/{roster.Count} PASS");
        }
    }
}
