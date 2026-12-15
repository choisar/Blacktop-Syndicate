#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Insurance;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Domain.Race;
using Blacktop.Core.Events;
using Blacktop.Core.Math;

namespace Blacktop.Core.Persistence
{
    public sealed class PersistedVehicleCondition
    {
        public string VehicleId { get; }
        public double CumulativeStructuralDamageNormalized { get; }
        public double FlWear { get; }
        public double FrWear { get; }
        public double RlWear { get; }
        public double RrWear { get; }

        public PersistedVehicleCondition(
            string vehicleId,
            double cumulativeStructuralDamageNormalized,
            double flWear,
            double frWear,
            double rlWear,
            double rrWear)
        {
            VehicleId = vehicleId ?? string.Empty;
            CumulativeStructuralDamageNormalized = MathUtil.Clamp01(cumulativeStructuralDamageNormalized);
            FlWear = MathUtil.Clamp01(flWear);
            FrWear = MathUtil.Clamp01(frWear);
            RlWear = MathUtil.Clamp01(rlWear);
            RrWear = MathUtil.Clamp01(rrWear);
        }
    }

    public sealed class GaragePersistenceSnapshot
    {
        public PlayerGarageState Garage { get; }
        public StreetNotorietyState Notoriety { get; }
        public InsuranceRiskState AccountRisk { get; }
        public RaceCompetitionState RaceState { get; }
        public IReadOnlyList<MechanicalWarningRecord> ActiveWarnings { get; }
        public IReadOnlyList<PersistedVehicleCondition> VehicleConditions { get; }

        public GaragePersistenceSnapshot(
            PlayerGarageState garage,
            StreetNotorietyState notoriety,
            InsuranceRiskState accountRisk,
            RaceCompetitionState raceState,
            IReadOnlyList<MechanicalWarningRecord>? activeWarnings = null,
            IReadOnlyList<PersistedVehicleCondition>? vehicleConditions = null)
        {
            Garage = garage ?? throw new ArgumentNullException(nameof(garage));
            Notoriety = notoriety ?? throw new ArgumentNullException(nameof(notoriety));
            AccountRisk = accountRisk ?? throw new ArgumentNullException(nameof(accountRisk));
            RaceState = raceState ?? throw new ArgumentNullException(nameof(raceState));
            ActiveWarnings = activeWarnings ?? Array.Empty<MechanicalWarningRecord>();
            VehicleConditions = vehicleConditions ?? Array.Empty<PersistedVehicleCondition>();
        }
    }

    /// <summary>
    /// Zero-dependency pure C# JSON serializer/deserializer for Garage, Notoriety, Insurance,
    /// Race competition, active pre-departure warnings, and per-vehicle physical condition (RACE-01 / VEHICLE-01 / INS-02).
    /// </summary>
    public static class GaragePersistenceSerializer
    {
        public static string Serialize(GaragePersistenceSnapshot snapshot)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));

            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder(2048);
            sb.Append("{\n");

            sb.Append("  \"garage\": {\n");
            AppendJsonProp(sb, "driverId", snapshot.Garage.DriverId, 4, true);
            AppendJsonProp(sb, "credits", snapshot.Garage.Credits, 4, true);
            AppendJsonProp(sb, "hospitalRespawnCount", snapshot.Garage.HospitalRespawnCount, 4, true);
            AppendJsonProp(sb, "impoundCount", snapshot.Garage.ImpoundCount, 4, true);
            AppendJsonProp(sb, "lowestTierPveClearCount", snapshot.Garage.LowestTierPveClearCount, 4, true);
            sb.Append("    \"vehicles\": [\n");
            for (int i = 0; i < snapshot.Garage.Vehicles.Count; i++)
            {
                OwnedVehicleRecord v = snapshot.Garage.Vehicles[i];
                sb.Append("      {\n");
                AppendJsonProp(sb, "vehicleId", v.VehicleId, 8, true);
                AppendJsonProp(sb, "vehicleSpecId", v.VehicleSpecId, 8, true);
                AppendJsonProp(sb, "status", v.Status.ToString(), 8, true);
                AppendJsonProp(sb, "isReliefGrant", v.IsReliefGrant, 8, true);
                AppendJsonProp(sb, "resaleValueCredits", v.ResaleValueCredits, 8, true);
                AppendJsonProp(sb, "scrapValueCredits", v.ScrapValueCredits, 8, true);
                AppendJsonProp(sb, "repairCostCredits", v.RepairCostCredits, 8, true);
                sb.Append("        \"installedParts\": [\n");
                for (int p = 0; p < v.InstalledParts.Count; p++)
                {
                    InstalledPartRecord part = v.InstalledParts[p];
                    sb.Append("          {\n");
                    AppendJsonProp(sb, "partId", part.PartId, 12, true);
                    AppendJsonProp(sb, "displayName", part.DisplayName, 12, true);
                    AppendJsonProp(sb, "origin", part.Origin.ToString(), 12, true);
                    AppendJsonProp(sb, "salvageValueCredits", part.SalvageValueCredits, 12, false);
                    sb.Append(p + 1 < v.InstalledParts.Count ? "          },\n" : "          }\n");
                }
                sb.Append("        ]\n");
                sb.Append(i + 1 < snapshot.Garage.Vehicles.Count ? "      },\n" : "      }\n");
            }
            sb.Append("    ],\n");
            sb.Append("    \"partInventory\": [\n");
            for (int p = 0; p < snapshot.Garage.PartInventory.Count; p++)
            {
                InstalledPartRecord part = snapshot.Garage.PartInventory[p];
                sb.Append("      {\n");
                AppendJsonProp(sb, "partId", part.PartId, 8, true);
                AppendJsonProp(sb, "displayName", part.DisplayName, 8, true);
                AppendJsonProp(sb, "origin", part.Origin.ToString(), 8, true);
                AppendJsonProp(sb, "salvageValueCredits", part.SalvageValueCredits, 8, false);
                sb.Append(p + 1 < snapshot.Garage.PartInventory.Count ? "      },\n" : "      }\n");
            }
            sb.Append("    ]\n");
            sb.Append("  },\n");

            sb.Append("  \"notoriety\": {\n");
            AppendJsonProp(sb, "driverId", snapshot.Notoriety.DriverId, 4, true);
            AppendJsonProp(sb, "streetNotoriety", snapshot.Notoriety.StreetNotoriety, 4, true, inv);
            AppendJsonProp(sb, "totalEscapes", snapshot.Notoriety.TotalEscapes, 4, true);
            AppendJsonProp(sb, "totalArrests", snapshot.Notoriety.TotalArrests, 4, true);
            AppendJsonProp(sb, "totalLegalFinesCredits", snapshot.Notoriety.TotalLegalFinesCredits, 4, true);
            AppendJsonProp(sb, "totalImpoundFeesCredits", snapshot.Notoriety.TotalImpoundFeesCredits, 4, false);
            sb.Append("  },\n");

            sb.Append("  \"accountRisk\": {\n");
            AppendJsonProp(sb, "accountId", snapshot.AccountRisk.AccountId, 4, true);
            AppendJsonProp(sb, "insuranceRiskScore", snapshot.AccountRisk.InsuranceRiskScore, 4, true, inv);
            AppendJsonProp(sb, "cleanDrivingDistanceMeters", snapshot.AccountRisk.CleanDrivingDistanceMeters, 4, true, inv);
            AppendJsonProp(sb, "riskCycleCount", snapshot.AccountRisk.RiskCycleCount, 4, false);
            sb.Append("  },\n");

            sb.Append("  \"raceState\": {\n");
            AppendJsonProp(sb, "driverId", snapshot.RaceState.DriverId, 4, true);
            AppendJsonProp(sb, "officialRacesCompleted", snapshot.RaceState.OfficialRacesCompleted, 4, true);
            AppendJsonProp(sb, "officialPodiums", snapshot.RaceState.OfficialPodiums, 4, true);
            AppendJsonProp(sb, "illegalRacesCompleted", snapshot.RaceState.IllegalRacesCompleted, 4, true);
            AppendJsonProp(sb, "illegalWins", snapshot.RaceState.IllegalWins, 4, true);
            AppendJsonProp(sb, "prototypeSafetyRating", snapshot.RaceState.PrototypeSafetyRating, 4, true, inv);
            // T4-10 (record only, RACE-RANK DEFERRED): raw finish history so results survive save/load. No ranking is derived.
            sb.Append("    \"history\": [\n");
            for (int i = 0; i < snapshot.RaceState.History.Count; i++)
            {
                RaceFinishRecord r = snapshot.RaceState.History[i];
                sb.Append("      {\n");
                AppendJsonProp(sb, "raceId", r.RaceId, 8, true);
                AppendJsonProp(sb, "driverId", r.DriverId, 8, true);
                AppendJsonProp(sb, "vehicleId", r.VehicleId, 8, true);
                AppendJsonProp(sb, "position", r.Position, 8, true);
                AppendJsonProp(sb, "elapsedSeconds", r.ElapsedSeconds, 8, true, inv);
                AppendJsonProp(sb, "isOfficial", r.IsOfficial, 8, true);
                AppendJsonProp(sb, "placementLocked", r.PlacementLocked, 8, true);
                AppendJsonProp(sb, "pursuitContinuesPostFinish", r.PursuitContinuesPostFinish, 8, false);
                sb.Append(i + 1 < snapshot.RaceState.History.Count ? "      },\n" : "      }\n");
            }
            sb.Append("    ]\n");
            sb.Append("  },\n");

            sb.Append("  \"activeWarnings\": [\n");
            for (int i = 0; i < snapshot.ActiveWarnings.Count; i++)
            {
                MechanicalWarningRecord w = snapshot.ActiveWarnings[i];
                sb.Append("    {\n");
                AppendJsonProp(sb, "warningId", w.WarningId, 6, true);
                AppendJsonProp(sb, "vehicleId", w.VehicleId, 6, true);
                AppendJsonProp(sb, "subsystem", w.Subsystem.ToString(), 6, true);
                AppendJsonProp(sb, "failureMode", w.FailureMode, 6, true);
                AppendJsonProp(sb, "issuedInGarageBeforeDeparture", w.IssuedInGarageBeforeDeparture, 6, true);
                AppendJsonProp(sb, "elapsedSeconds", w.ElapsedSeconds, 6, false, inv);
                sb.Append(i + 1 < snapshot.ActiveWarnings.Count ? "    },\n" : "    }\n");
            }
            sb.Append("  ],\n");

            sb.Append("  \"vehicleConditions\": [\n");
            for (int i = 0; i < snapshot.VehicleConditions.Count; i++)
            {
                PersistedVehicleCondition c = snapshot.VehicleConditions[i];
                sb.Append("    {\n");
                AppendJsonProp(sb, "vehicleId", c.VehicleId, 6, true);
                AppendJsonProp(sb, "cumulativeStructuralDamageNormalized", c.CumulativeStructuralDamageNormalized, 6, true, inv);
                AppendJsonProp(sb, "flWear", c.FlWear, 6, true, inv);
                AppendJsonProp(sb, "frWear", c.FrWear, 6, true, inv);
                AppendJsonProp(sb, "rlWear", c.RlWear, 6, true, inv);
                AppendJsonProp(sb, "rrWear", c.RrWear, 6, false, inv);
                sb.Append(i + 1 < snapshot.VehicleConditions.Count ? "    },\n" : "    }\n");
            }
            sb.Append("  ]\n");

            sb.Append("}\n");
            return sb.ToString();
        }

        public static GaragePersistenceSnapshot Deserialize(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("JSON cannot be null or whitespace.", nameof(json));

            Dictionary<string, object?> root = (Dictionary<string, object?>)(MiniJsonParser.Parse(json)
                ?? throw new FormatException("Root JSON must be an object."));

            Dictionary<string, object?> garageObj = GetObj(root, "garage");
            List<object?> vehiclesArr = GetArr(garageObj, "vehicles");
            List<OwnedVehicleRecord> vehicles = new List<OwnedVehicleRecord>(vehiclesArr.Count);
            for (int i = 0; i < vehiclesArr.Count; i++)
            {
                Dictionary<string, object?> vo = AsObj(vehiclesArr[i]);
                List<object?> partsArr = GetArr(vo, "installedParts");
                List<InstalledPartRecord> parts = new List<InstalledPartRecord>(partsArr.Count);
                for (int p = 0; p < partsArr.Count; p++)
                {
                    Dictionary<string, object?> po = AsObj(partsArr[p]);
                    parts.Add(new InstalledPartRecord(
                        partId: GetStr(po, "partId"),
                        displayName: GetStr(po, "displayName"),
                        origin: (PartOwnershipOrigin)Enum.Parse(typeof(PartOwnershipOrigin), GetStr(po, "origin")),
                        salvageValueCredits: GetInt(po, "salvageValueCredits")));
                }

                vehicles.Add(new OwnedVehicleRecord(
                    vehicleId: GetStr(vo, "vehicleId"),
                    vehicleSpecId: GetStr(vo, "vehicleSpecId"),
                    status: (VehicleOperabilityStatus)Enum.Parse(typeof(VehicleOperabilityStatus), GetStr(vo, "status")),
                    isReliefGrant: GetBool(vo, "isReliefGrant"),
                    resaleValueCredits: GetInt(vo, "resaleValueCredits"),
                    scrapValueCredits: GetInt(vo, "scrapValueCredits"),
                    repairCostCredits: GetInt(vo, "repairCostCredits"),
                    installedParts: parts));
            }

            PlayerGarageState garage = new PlayerGarageState(
                driverId: GetStr(garageObj, "driverId"),
                initialCredits: GetInt(garageObj, "credits"),
                initialVehicles: vehicles);
            garage.HospitalRespawnCount = GetInt(garageObj, "hospitalRespawnCount");
            garage.ImpoundCount = GetInt(garageObj, "impoundCount");
            garage.LowestTierPveClearCount = GetInt(garageObj, "lowestTierPveClearCount");

            // T3-4: optional; pre-Phase-3 saves have no "partInventory" and load with an empty inventory.
            List<object?> inventoryArr = GetArr(garageObj, "partInventory");
            for (int p = 0; p < inventoryArr.Count; p++)
            {
                Dictionary<string, object?> po = AsObj(inventoryArr[p]);
                garage.PartInventory.Add(new InstalledPartRecord(
                    partId: GetStr(po, "partId"),
                    displayName: GetStr(po, "displayName"),
                    origin: (PartOwnershipOrigin)Enum.Parse(typeof(PartOwnershipOrigin), GetStr(po, "origin")),
                    salvageValueCredits: GetInt(po, "salvageValueCredits")));
            }

            Dictionary<string, object?> notoObj = GetObj(root, "notoriety");
            StreetNotorietyState notoriety = new StreetNotorietyState(
                driverId: GetStr(notoObj, "driverId"),
                initialStreetNotoriety: GetDouble(notoObj, "streetNotoriety"),
                totalEscapes: GetInt(notoObj, "totalEscapes"),
                totalArrests: GetInt(notoObj, "totalArrests"),
                totalLegalFinesCredits: GetInt(notoObj, "totalLegalFinesCredits"),
                totalImpoundFeesCredits: GetInt(notoObj, "totalImpoundFeesCredits"));

            Dictionary<string, object?> riskObj = GetObj(root, "accountRisk");
            InsuranceRiskState risk = new InsuranceRiskState(
                accountId: GetStr(riskObj, "accountId"),
                initialRiskScore: GetDouble(riskObj, "insuranceRiskScore"),
                cleanDrivingDistanceMeters: GetDouble(riskObj, "cleanDrivingDistanceMeters"),
                riskCycleCount: GetInt(riskObj, "riskCycleCount"));

            Dictionary<string, object?> raceObj = GetObj(root, "raceState");
            RaceCompetitionState raceState = new RaceCompetitionState(
                driverId: GetStr(raceObj, "driverId"),
                officialRacesCompleted: GetInt(raceObj, "officialRacesCompleted"),
                officialPodiums: GetInt(raceObj, "officialPodiums"),
                illegalRacesCompleted: GetInt(raceObj, "illegalRacesCompleted"),
                illegalWins: GetInt(raceObj, "illegalWins"),
                prototypeSafetyRating: GetDouble(raceObj, "prototypeSafetyRating"),
                initialHistory: ReadRaceHistory(GetArr(raceObj, "history")));

            List<object?> warnArr = GetArr(root, "activeWarnings");
            List<MechanicalWarningRecord> warnings = new List<MechanicalWarningRecord>(warnArr.Count);
            for (int i = 0; i < warnArr.Count; i++)
            {
                Dictionary<string, object?> wo = AsObj(warnArr[i]);
                warnings.Add(new MechanicalWarningRecord(
                    warningId: GetStr(wo, "warningId"),
                    vehicleId: GetStr(wo, "vehicleId"),
                    subsystem: (MechanicalSubsystem)Enum.Parse(typeof(MechanicalSubsystem), GetStr(wo, "subsystem")),
                    failureMode: GetStr(wo, "failureMode"),
                    issuedInGarageBeforeDeparture: GetBool(wo, "issuedInGarageBeforeDeparture"),
                    elapsedSeconds: GetDouble(wo, "elapsedSeconds")));
            }

            List<object?> condArr = GetArr(root, "vehicleConditions");
            List<PersistedVehicleCondition> conditions = new List<PersistedVehicleCondition>(condArr.Count);
            for (int i = 0; i < condArr.Count; i++)
            {
                Dictionary<string, object?> co = AsObj(condArr[i]);
                conditions.Add(new PersistedVehicleCondition(
                    vehicleId: GetStr(co, "vehicleId"),
                    cumulativeStructuralDamageNormalized: GetDouble(co, "cumulativeStructuralDamageNormalized"),
                    flWear: GetDouble(co, "flWear"),
                    frWear: GetDouble(co, "frWear"),
                    rlWear: GetDouble(co, "rlWear"),
                    rrWear: GetDouble(co, "rrWear")));
            }

            return new GaragePersistenceSnapshot(garage, notoriety, risk, raceState, warnings, conditions);
        }

        private static List<RaceFinishRecord> ReadRaceHistory(List<object?> arr)
        {
            // Pre-T4-10 saves have no "history" array and load with an empty history.
            List<RaceFinishRecord> history = new List<RaceFinishRecord>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                Dictionary<string, object?> ro = AsObj(arr[i]);
                history.Add(new RaceFinishRecord(
                    raceId: GetStr(ro, "raceId"),
                    driverId: GetStr(ro, "driverId"),
                    vehicleId: GetStr(ro, "vehicleId"),
                    position: GetInt(ro, "position"),
                    elapsedSeconds: GetDouble(ro, "elapsedSeconds"),
                    isOfficial: GetBool(ro, "isOfficial"),
                    placementLocked: GetBool(ro, "placementLocked"),
                    pursuitContinuesPostFinish: GetBool(ro, "pursuitContinuesPostFinish")));
            }
            return history;
        }

        private static void AppendJsonProp(StringBuilder sb, string key, string value, int indent, bool comma)
        {
            sb.Append(' ', indent).Append('"').Append(Escape(key)).Append("\": \"").Append(Escape(value)).Append('"');
            sb.Append(comma ? ",\n" : "\n");
        }

        private static void AppendJsonProp(StringBuilder sb, string key, int value, int indent, bool comma)
        {
            sb.Append(' ', indent).Append('"').Append(Escape(key)).Append("\": ").Append(value.ToString(CultureInfo.InvariantCulture));
            sb.Append(comma ? ",\n" : "\n");
        }

        private static void AppendJsonProp(StringBuilder sb, string key, bool value, int indent, bool comma)
        {
            sb.Append(' ', indent).Append('"').Append(Escape(key)).Append("\": ").Append(value ? "true" : "false");
            sb.Append(comma ? ",\n" : "\n");
        }

        private static void AppendJsonProp(StringBuilder sb, string key, double value, int indent, bool comma, CultureInfo inv)
        {
            string num = (double.IsNaN(value) || double.IsInfinity(value)) ? "0" : value.ToString("G17", inv);
            sb.Append(' ', indent).Append('"').Append(Escape(key)).Append("\": ").Append(num);
            sb.Append(comma ? ",\n" : "\n");
        }

        private static string Escape(string s) =>
            (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");

        private static Dictionary<string, object?> AsObj(object? v) =>
            v as Dictionary<string, object?> ?? throw new FormatException("Expected JSON object.");

        private static Dictionary<string, object?> GetObj(Dictionary<string, object?> o, string key) =>
            AsObj(o.TryGetValue(key, out object? v) ? v : null);

        private static List<object?> GetArr(Dictionary<string, object?> o, string key) =>
            (o.TryGetValue(key, out object? v) ? v as List<object?> : null) ?? new List<object?>();

        private static string GetStr(Dictionary<string, object?> o, string key) =>
            o.TryGetValue(key, out object? v) ? Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty : string.Empty;

        private static int GetInt(Dictionary<string, object?> o, string key) =>
            o.TryGetValue(key, out object? v) && v != null ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : 0;

        private static double GetDouble(Dictionary<string, object?> o, string key) =>
            o.TryGetValue(key, out object? v) && v != null ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : 0.0;

        private static bool GetBool(Dictionary<string, object?> o, string key) =>
            o.TryGetValue(key, out object? v) && v != null && Convert.ToBoolean(v, CultureInfo.InvariantCulture);

        private sealed class MiniJsonParser
        {
            private readonly string _s;
            private int _pos;

            private MiniJsonParser(string s) => _s = s;

            public static object? Parse(string s)
            {
                MiniJsonParser p = new MiniJsonParser(s);
                p.SkipWs();
                return p.ReadValue();
            }

            private object? ReadValue()
            {
                SkipWs();
                if (_pos >= _s.Length)
                    throw new FormatException("Unexpected end of JSON.");
                char c = _s[_pos];
                if (c == '{') return ReadObject();
                if (c == '[') return ReadArray();
                if (c == '"') return ReadString();
                if (c == 't' || c == 'f') return ReadBool();
                if (c == 'n') { _pos += 4; return null; }
                return ReadNumber();
            }

            private Dictionary<string, object?> ReadObject()
            {
                _pos++; // {
                Dictionary<string, object?> dict = new Dictionary<string, object?>(StringComparer.Ordinal);
                SkipWs();
                if (_pos < _s.Length && _s[_pos] == '}') { _pos++; return dict; }
                while (_pos < _s.Length)
                {
                    SkipWs();
                    string key = ReadString();
                    SkipWs();
                    if (_pos >= _s.Length || _s[_pos] != ':') throw new FormatException("Expected ':' in JSON.");
                    _pos++;
                    dict[key] = ReadValue();
                    SkipWs();
                    if (_pos < _s.Length && _s[_pos] == ',') { _pos++; continue; }
                    if (_pos < _s.Length && _s[_pos] == '}') { _pos++; break; }
                    throw new FormatException("Expected ',' or '}' in JSON object.");
                }
                return dict;
            }

            private List<object?> ReadArray()
            {
                _pos++; // [
                List<object?> list = new List<object?>();
                SkipWs();
                if (_pos < _s.Length && _s[_pos] == ']') { _pos++; return list; }
                while (_pos < _s.Length)
                {
                    list.Add(ReadValue());
                    SkipWs();
                    if (_pos < _s.Length && _s[_pos] == ',') { _pos++; continue; }
                    if (_pos < _s.Length && _s[_pos] == ']') { _pos++; break; }
                    throw new FormatException("Expected ',' or ']' in JSON array.");
                }
                return list;
            }

            private string ReadString()
            {
                if (_s[_pos] != '"') throw new FormatException("Expected '\"' in JSON string.");
                _pos++;
                StringBuilder sb = new StringBuilder();
                while (_pos < _s.Length)
                {
                    char c = _s[_pos++];
                    if (c == '"') return sb.ToString();
                    if (c == '\\' && _pos < _s.Length)
                    {
                        char esc = _s[_pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            default: sb.Append(esc); break;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                throw new FormatException("Unterminated JSON string.");
            }

            private bool ReadBool()
            {
                if (_s.IndexOf("true", _pos, StringComparison.Ordinal) == _pos) { _pos += 4; return true; }
                if (_s.IndexOf("false", _pos, StringComparison.Ordinal) == _pos) { _pos += 5; return false; }
                throw new FormatException("Invalid boolean literal.");
            }

            private double ReadNumber()
            {
                int start = _pos;
                while (_pos < _s.Length)
                {
                    char c = _s[_pos];
                    if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E')
                        _pos++;
                    else
                        break;
                }
                return double.Parse(_s.Substring(start, _pos - start), CultureInfo.InvariantCulture);
            }

            private void SkipWs()
            {
                while (_pos < _s.Length && char.IsWhiteSpace(_s[_pos]))
                    _pos++;
            }
        }
    }
}
