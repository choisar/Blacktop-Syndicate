using System;
using System.Collections.Generic;
using Blacktop.Core.Events;

namespace Blacktop.Core.Domain.Garage
{
    public enum VehicleOperabilityStatus
    {
        Operable,
        DisabledTowed,
        Impounded
    }

    public enum PartOwnershipOrigin
    {
        Stock,
        PlayerAftermarket
    }

    public sealed class InstalledPartRecord
    {
        public string PartId { get; }
        public string DisplayName { get; }
        public PartOwnershipOrigin Origin { get; }
        public int SalvageValueCredits { get; }

        public InstalledPartRecord(
            string partId,
            string displayName,
            PartOwnershipOrigin origin,
            int salvageValueCredits)
        {
            if (string.IsNullOrWhiteSpace(partId))
                throw new ArgumentException("PartId must be non-empty.", nameof(partId));
            if (salvageValueCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(salvageValueCredits), "Salvage value cannot be negative.");

            PartId = partId;
            DisplayName = displayName ?? string.Empty;
            Origin = origin;
            SalvageValueCredits = salvageValueCredits;
        }
    }

    public sealed class OwnedVehicleRecord
    {
        public string VehicleId { get; }
        public string VehicleSpecId { get; }
        public VehicleOperabilityStatus Status { get; set; }
        public bool IsReliefGrant { get; }
        public int ResaleValueCredits { get; }
        public int ScrapValueCredits { get; }
        public int RepairCostCredits { get; set; }
        public List<InstalledPartRecord> InstalledParts { get; }

        public OwnedVehicleRecord(
            string vehicleId,
            string vehicleSpecId,
            VehicleOperabilityStatus status = VehicleOperabilityStatus.Operable,
            bool isReliefGrant = false,
            int resaleValueCredits = 0,
            int scrapValueCredits = 0,
            int repairCostCredits = 0,
            IEnumerable<InstalledPartRecord>? installedParts = null)
        {
            if (string.IsNullOrWhiteSpace(vehicleId))
                throw new ArgumentException("VehicleId must be non-empty.", nameof(vehicleId));
            if (string.IsNullOrWhiteSpace(vehicleSpecId))
                throw new ArgumentException("VehicleSpecId must be non-empty.", nameof(vehicleSpecId));
            if (resaleValueCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(resaleValueCredits), "Resale value cannot be negative.");
            if (scrapValueCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(scrapValueCredits), "Scrap value cannot be negative.");
            if (repairCostCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(repairCostCredits), "Repair cost cannot be negative.");

            VehicleId = vehicleId;
            VehicleSpecId = vehicleSpecId;
            Status = status;
            IsReliefGrant = isReliefGrant;
            // VEHICLE-01: ReliefGrant vehicles can never have non-zero resale or scrap value.
            ResaleValueCredits = isReliefGrant ? 0 : resaleValueCredits;
            ScrapValueCredits = isReliefGrant ? 0 : scrapValueCredits;
            RepairCostCredits = repairCostCredits;
            InstalledParts = new List<InstalledPartRecord>();

            if (installedParts != null)
            {
                foreach (InstalledPartRecord part in installedParts)
                {
                    if (part != null)
                        InstalledParts.Add(part);
                }
            }
        }
    }

    public sealed class PlayerGarageState
    {
        public string DriverId { get; }
        public int Credits { get; set; }
        public int HospitalRespawnCount { get; set; }
        public int ImpoundCount { get; set; }
        public int LowestTierPveClearCount { get; set; }
        public List<OwnedVehicleRecord> Vehicles { get; }

        /// <summary>Uninstalled aftermarket parts owned by the player (T3-4 parts shop / scrap recovery).</summary>
        public List<InstalledPartRecord> PartInventory { get; } = new List<InstalledPartRecord>();

        public int OperableOwnedVehicleCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Vehicles.Count; i++)
                {
                    if (Vehicles[i].Status == VehicleOperabilityStatus.Operable)
                        count++;
                }
                return count;
            }
        }

        public PlayerGarageState(
            string driverId,
            int initialCredits = 0,
            IEnumerable<OwnedVehicleRecord>? initialVehicles = null)
        {
            if (string.IsNullOrWhiteSpace(driverId))
                throw new ArgumentException("DriverId must be non-empty.", nameof(driverId));
            if (initialCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(initialCredits), "Initial credits cannot be negative.");

            DriverId = driverId;
            Credits = initialCredits;
            Vehicles = new List<OwnedVehicleRecord>();

            if (initialVehicles != null)
            {
                foreach (OwnedVehicleRecord vehicle in initialVehicles)
                {
                    if (vehicle != null)
                        Vehicles.Add(vehicle);
                }
            }
        }

        public OwnedVehicleRecord? FindVehicle(string vehicleId)
        {
            if (string.IsNullOrWhiteSpace(vehicleId))
                return null;

            for (int i = 0; i < Vehicles.Count; i++)
            {
                if (string.Equals(Vehicles[i].VehicleId, vehicleId, StringComparison.Ordinal))
                    return Vehicles[i];
            }
            return null;
        }
    }

    /// <summary>
    /// Domain service handling vehicle destruction routing (POLICE-01 / VEHICLE-01),
    /// garage repair vs salvage/scrap, bankruptcy free stock loaner eligibility, and ReliefGrant awards.
    /// </summary>
    public sealed class GarageRecoveryAndReliefService
    {
        // [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
        public const string PrototypeReliefGrantSpecId = "proto_relief_compact_stock";

        // [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
        public const int PrototypeReliefGrantRepairCostCredits = 100;

        private readonly Dictionary<string, PlayerGarageState> _garagesByDriverId =
            new Dictionary<string, PlayerGarageState>(StringComparer.Ordinal);

        private readonly HashSet<IFactEventBus> _subscribedBuses = new HashSet<IFactEventBus>();

        private long _nextEventSequence;

        public void RegisterGarage(PlayerGarageState garage)
        {
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));

            _garagesByDriverId[garage.DriverId] = garage;
        }

        public void Subscribe(IFactEventBus bus)
        {
            if (bus == null)
                throw new ArgumentNullException(nameof(bus));

            if (_subscribedBuses.Add(bus))
                bus.Subscribe<VehicleDestroyedFact>(HandleVehicleDestroyed);
        }

        public void Subscribe(IFactEventBus bus, PlayerGarageState garage)
        {
            if (bus == null)
                throw new ArgumentNullException(nameof(bus));
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));

            RegisterGarage(garage);
            Subscribe(bus);
        }

        public void HandleVehicleDestroyed(VehicleDestroyedFact fact)
        {
            if (fact == null)
                throw new ArgumentNullException(nameof(fact));

            if (_garagesByDriverId.TryGetValue(fact.DriverId, out PlayerGarageState? garage))
                HandleVehicleDestroyed(garage, fact);
        }

        public bool HandleVehicleDestroyed(PlayerGarageState garage, VehicleDestroyedFact fact)
        {
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));
            if (fact == null)
                throw new ArgumentNullException(nameof(fact));

            if (!string.Equals(garage.DriverId, fact.DriverId, StringComparison.Ordinal))
                return false;

            OwnedVehicleRecord? vehicle = garage.FindVehicle(fact.VehicleId);
            if (vehicle == null || vehicle.Status != VehicleOperabilityStatus.Operable)
                return false;

            if (fact.WithinPoliceCaptureRange)
            {
                // POLICE-01 / VEHICLE-01: arrest & impound take priority over hospital respawn.
                vehicle.Status = VehicleOperabilityStatus.Impounded;
                garage.ImpoundCount++;
            }
            else
            {
                vehicle.Status = VehicleOperabilityStatus.DisabledTowed;
                garage.HospitalRespawnCount++;
            }

            return true;
        }

        public bool ReleaseImpoundedVehicle(
            PlayerGarageState garage,
            string vehicleId,
            int impoundReleaseFeeCredits,
            IFactEventBus bus,
            long tick,
            double elapsedSeconds)
        {
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));
            if (bus == null)
                throw new ArgumentNullException(nameof(bus));
            if (impoundReleaseFeeCredits < 0)
                throw new ArgumentOutOfRangeException(nameof(impoundReleaseFeeCredits), "Impound release fee cannot be negative.");

            OwnedVehicleRecord? vehicle = garage.FindVehicle(vehicleId);
            if (vehicle == null || vehicle.Status != VehicleOperabilityStatus.Impounded)
                return false;
            if (garage.Credits < impoundReleaseFeeCredits)
                return false;

            garage.Credits -= impoundReleaseFeeCredits;
            vehicle.Status = VehicleOperabilityStatus.DisabledTowed;

            bus.Publish(new VehicleRecoveredFact(
                eventId: NextEventId(),
                tick: tick,
                elapsedSeconds: elapsedSeconds,
                driverId: garage.DriverId,
                vehicleId: vehicle.VehicleId,
                recoveryOutcome: RecoveryOutcome.ImpoundReleased));

            return true;
        }

        public bool RepairVehicle(
            PlayerGarageState garage,
            string vehicleId,
            IFactEventBus bus,
            long tick,
            double elapsedSeconds)
        {
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));
            if (bus == null)
                throw new ArgumentNullException(nameof(bus));

            OwnedVehicleRecord? vehicle = garage.FindVehicle(vehicleId);
            if (vehicle == null || vehicle.Status != VehicleOperabilityStatus.DisabledTowed)
                return false;
            if (garage.Credits < vehicle.RepairCostCredits)
                return false;

            garage.Credits -= vehicle.RepairCostCredits;
            vehicle.Status = VehicleOperabilityStatus.Operable;

            bus.Publish(new VehicleRecoveredFact(
                eventId: NextEventId(),
                tick: tick,
                elapsedSeconds: elapsedSeconds,
                driverId: garage.DriverId,
                vehicleId: vehicle.VehicleId,
                recoveryOutcome: RecoveryOutcome.RepairedInGarage));

            return true;
        }

        public (bool Allowed, int PayoutCredits, IReadOnlyList<InstalledPartRecord> RecoveredAftermarketParts, string Reason)
            SalvageAndScrapVehicle(
                PlayerGarageState garage,
                string vehicleId,
                IFactEventBus bus,
                long tick,
                double elapsedSeconds)
        {
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));
            if (bus == null)
                throw new ArgumentNullException(nameof(bus));

            OwnedVehicleRecord? vehicle = garage.FindVehicle(vehicleId);
            if (vehicle == null)
                return (false, 0, Array.Empty<InstalledPartRecord>(), "Vehicle not found in garage.");

            if (vehicle.Status == VehicleOperabilityStatus.Impounded)
                return (false, 0, Array.Empty<InstalledPartRecord>(), "Impounded vehicle cannot be salvaged or scrapped before release.");

            List<InstalledPartRecord> recoveredAftermarket = new List<InstalledPartRecord>();
            int stockPartSalvageSum = 0;

            for (int i = 0; i < vehicle.InstalledParts.Count; i++)
            {
                InstalledPartRecord part = vehicle.InstalledParts[i];
                if (part.Origin == PartOwnershipOrigin.PlayerAftermarket)
                {
                    recoveredAftermarket.Add(part);
                }
                else if (!vehicle.IsReliefGrant)
                {
                    stockPartSalvageSum += part.SalvageValueCredits;
                }
            }

            // VEHICLE-01: ReliefGrant vehicle payout is strictly 0 and stock parts are never recoverable/transferable.
            int payoutCredits = vehicle.IsReliefGrant
                ? 0
                : vehicle.ScrapValueCredits + stockPartSalvageSum;

            vehicle.InstalledParts.Clear();
            garage.Vehicles.Remove(vehicle);
            garage.Credits += payoutCredits;

            bus.Publish(new VehicleRecoveredFact(
                eventId: NextEventId(),
                tick: tick,
                elapsedSeconds: elapsedSeconds,
                driverId: garage.DriverId,
                vehicleId: vehicle.VehicleId,
                recoveryOutcome: RecoveryOutcome.SalvagedAndScrapped));

            string reason = vehicle.IsReliefGrant
                ? "ReliefGrant vehicle scrapped with 0 credit payout; aftermarket parts recovered."
                : "Vehicle salvaged and scrapped.";

            return (true, payoutCredits, recoveredAftermarket, reason);
        }

        public bool TryTransferStockPart(OwnedVehicleRecord source, string partId)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (string.IsNullOrWhiteSpace(partId))
                return false;

            // VEHICLE-01: ReliefGrant stock parts cannot be stripped onto other vehicles.
            if (source.IsReliefGrant)
                return false;
            if (source.Status == VehicleOperabilityStatus.Impounded)
                return false;

            for (int i = 0; i < source.InstalledParts.Count; i++)
            {
                InstalledPartRecord part = source.InstalledParts[i];
                if (part.Origin == PartOwnershipOrigin.Stock &&
                    string.Equals(part.PartId, partId, StringComparison.Ordinal))
                {
                    source.InstalledParts.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        public bool TryTransferStockPart(OwnedVehicleRecord source, OwnedVehicleRecord destination, string partId)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));
            if (ReferenceEquals(source, destination) || destination.Status == VehicleOperabilityStatus.Impounded)
                return false;
            if (source.IsReliefGrant || source.Status == VehicleOperabilityStatus.Impounded || string.IsNullOrWhiteSpace(partId))
                return false;

            for (int i = 0; i < source.InstalledParts.Count; i++)
            {
                InstalledPartRecord part = source.InstalledParts[i];
                if (part.Origin == PartOwnershipOrigin.Stock &&
                    string.Equals(part.PartId, partId, StringComparison.Ordinal))
                {
                    source.InstalledParts.RemoveAt(i);
                    destination.InstalledParts.Add(part);
                    return true;
                }
            }

            return false;
        }

        public bool TryTransferAftermarketPart(OwnedVehicleRecord source, OwnedVehicleRecord destination, string partId)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));
            if (ReferenceEquals(source, destination) ||
                source.Status == VehicleOperabilityStatus.Impounded ||
                destination.Status == VehicleOperabilityStatus.Impounded ||
                string.IsNullOrWhiteSpace(partId))
            {
                return false;
            }

            for (int i = 0; i < source.InstalledParts.Count; i++)
            {
                InstalledPartRecord part = source.InstalledParts[i];
                if (part.Origin == PartOwnershipOrigin.PlayerAftermarket &&
                    string.Equals(part.PartId, partId, StringComparison.Ordinal))
                {
                    source.InstalledParts.RemoveAt(i);
                    destination.InstalledParts.Add(part);
                    return true;
                }
            }

            return false;
        }

        public bool CanEnterLowestTierPveWithFreeLoaner(PlayerGarageState garage)
        {
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));

            return garage.OperableOwnedVehicleCount == 0;
        }

        public OwnedVehicleRecord? RecordLowestTierPveClear(PlayerGarageState garage, string newVehicleId)
        {
            if (garage == null)
                throw new ArgumentNullException(nameof(garage));
            if (string.IsNullOrWhiteSpace(newVehicleId))
                throw new ArgumentException("New vehicle ID must be non-empty.", nameof(newVehicleId));

            garage.LowestTierPveClearCount++;

            // VEHICLE-01: ReliefGrant is awarded ONLY when the player has zero operable owned vehicles.
            if (garage.OperableOwnedVehicleCount > 0)
                return null;

            if (garage.FindVehicle(newVehicleId) != null)
                throw new InvalidOperationException($"Garage already contains vehicle '{newVehicleId}'.");

            OwnedVehicleRecord reliefVehicle = new OwnedVehicleRecord(
                vehicleId: newVehicleId,
                vehicleSpecId: PrototypeReliefGrantSpecId,
                status: VehicleOperabilityStatus.Operable,
                isReliefGrant: true,
                resaleValueCredits: 0,
                scrapValueCredits: 0,
                repairCostCredits: PrototypeReliefGrantRepairCostCredits,
                installedParts: new[]
                {
                    new InstalledPartRecord("relief_stock_engine", "Relief Stock 1.6L I4", PartOwnershipOrigin.Stock, 0),
                    new InstalledPartRecord("relief_stock_tires", "Relief Stock All-Season Tires", PartOwnershipOrigin.Stock, 0),
                    new InstalledPartRecord("relief_stock_suspension", "Relief Stock Struts", PartOwnershipOrigin.Stock, 0)
                });

            garage.Vehicles.Add(reliefVehicle);
            return reliefVehicle;
        }

        private string NextEventId() => $"veh_rec_{++_nextEventSequence:D6}";
    }
}
