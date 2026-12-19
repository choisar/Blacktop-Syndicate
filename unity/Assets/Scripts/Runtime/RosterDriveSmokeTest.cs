using System.Collections;
using System.Globalization;
using System.IO;
using Blacktop.Core.Domain.GameFlow;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Physics;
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
        private const float SettleSeconds = 0.8f;
        private const float DriveSeconds = 4.0f;

        public VehicleSimulationBridge bridge;
        public GameSessionFlowController flowController;

        public static string FlagPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", FlagFileName));

        private void Start()
        {
            if (!Application.isEditor || bridge == null || !File.Exists(FlagPath))
                return;

            try { File.Delete(FlagPath); } catch (IOException) { }
            StartCoroutine(RunRoster());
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
