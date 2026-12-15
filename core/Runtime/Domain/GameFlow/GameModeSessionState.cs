#nullable enable
using System;
using System.Collections.Generic;
using Blacktop.Core.Domain.Garage;
using Blacktop.Core.Domain.Heist;
using Blacktop.Core.Domain.Police;
using Blacktop.Core.Domain.Race;
using Blacktop.Core.Math;

namespace Blacktop.Core.Domain.GameFlow
{
    public enum PlayableGameMode
    {
        FreeRoam = 0,
        ArmoredConvoyHeist = 1,
        OfficialCircuitRace = 2,
        IllegalStreetRace = 3,
        PursuitEscape = 4,
        BankruptcyLoanerPve = 5
    }

    public enum GameFlowPhase
    {
        GarageHub = 0,
        Countdown = 1,
        ActiveRun = 2,
        ResultScreen = 3
    }

    public enum RunOutcomeKind
    {
        None = 0,
        Victory = 1,
        MissionSuccess = 2,
        Escaped = 3,
        Podium = 4,
        Finished = 5,
        Busted = 6,
        Wrecked = 7,
        TimeUp = 8,
        Aborted = 9
    }

    public sealed class GameRunResultSummary
    {
        public PlayableGameMode Mode { get; }
        public RunOutcomeKind Outcome { get; }
        public bool IsWin { get; }
        public string Headline { get; }
        public string Details { get; }
        public int CreditsDelta { get; }
        public double NotorietyDelta { get; }
        public int FinalPosition { get; }
        public int TotalRacers { get; }
        public double ElapsedSeconds { get; }
        public double FinalDamagePercent { get; }
        public bool VehicleImpounded { get; }
        public bool AwardedReliefGrant { get; }

        public GameRunResultSummary(
            PlayableGameMode mode,
            RunOutcomeKind outcome,
            bool isWin,
            string headline,
            string details,
            int creditsDelta,
            double notorietyDelta,
            int finalPosition,
            int totalRacers,
            double elapsedSeconds,
            double finalDamagePercent,
            bool vehicleImpounded,
            bool awardedReliefGrant)
        {
            Mode = mode;
            Outcome = outcome;
            IsWin = isWin;
            Headline = headline ?? string.Empty;
            Details = details ?? string.Empty;
            CreditsDelta = creditsDelta;
            NotorietyDelta = notorietyDelta;
            FinalPosition = finalPosition;
            TotalRacers = totalRacers;
            ElapsedSeconds = elapsedSeconds;
            FinalDamagePercent = finalDamagePercent;
            VehicleImpounded = vehicleImpounded;
            AwardedReliefGrant = awardedReliefGrant;
        }
    }

    /// <summary>
    /// Tracks angular checkpoint progression around the circular ring circuit for player &amp; AI rivals.
    /// [Prototype / Non-Final — WORLD-CONTENT / RACE-RANK DEFERRED]
    /// </summary>
    public sealed class CircuitLapTracker
    {
        private readonly int _checkpointCount;
        private readonly int _targetLaps;
        private readonly Dictionary<string, int> _completedLaps = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _nextCheckpoint = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _totalProgress = new Dictionary<string, double>(StringComparer.Ordinal);

        public int CheckpointCount => _checkpointCount;
        public int TargetLaps => _targetLaps;

        public CircuitLapTracker(int checkpointCount = 8, int targetLaps = 2)
        {
            _checkpointCount = System.Math.Max(2, checkpointCount);
            _targetLaps = System.Math.Max(1, targetLaps);
        }

        public void Reset(IEnumerable<string> racerIds)
        {
            _completedLaps.Clear();
            _nextCheckpoint.Clear();
            _totalProgress.Clear();

            if (racerIds == null)
                return;

            foreach (string id in racerIds)
            {
                if (string.IsNullOrWhiteSpace(id))
                    continue;
                _completedLaps[id] = 0;
                _nextCheckpoint[id] = 1; // checkpoint 0 is start/finish
                _totalProgress[id] = 0.0;
            }
        }

        public void UpdateRacer(string racerId, in Vec3 worldPos)
        {
            if (string.IsNullOrWhiteSpace(racerId))
                return;

            if (!_completedLaps.ContainsKey(racerId))
            {
                _completedLaps[racerId] = 0;
                _nextCheckpoint[racerId] = 1;
                _totalProgress[racerId] = 0.0;
            }

            // Clockwise from (-R, 0) heading +Z: theta = atan2(z, -x) in [0, 2pi)
            double angleRad = System.Math.Atan2(worldPos.Z, -worldPos.X);
            if (angleRad < 0.0)
                angleRad += 2.0 * System.Math.PI;

            double normalized = angleRad / (2.0 * System.Math.PI);
            double sectorSize = 1.0 / _checkpointCount;
            int expectedCp = _nextCheckpoint[racerId];
            double expectedCenter = expectedCp * sectorSize;

            double angularDist = System.Math.Abs(normalized - expectedCenter);
            if (angularDist > 0.5)
                angularDist = 1.0 - angularDist;

            if (angularDist <= sectorSize * 0.70)
            {
                int next = expectedCp + 1;
                if (next >= _checkpointCount)
                {
                    _completedLaps[racerId] += 1;
                    _nextCheckpoint[racerId] = 0;
                }
                else
                {
                    _nextCheckpoint[racerId] = next;
                }
            }

            int laps = _completedLaps[racerId];
            int cp = _nextCheckpoint[racerId];
            double cpProgress = cp == 0 ? 0.0 : normalized;
            _totalProgress[racerId] = laps + cpProgress;
        }

        public int GetCompletedLaps(string racerId) =>
            _completedLaps.TryGetValue(racerId, out int l) ? l : 0;

        public int GetNextCheckpointIndex(string racerId) =>
            _nextCheckpoint.TryGetValue(racerId, out int cp) ? cp : 0;

        public bool HasFinished(string racerId) =>
            GetCompletedLaps(racerId) >= _targetLaps;

        public int GetPosition(string targetRacerId)
        {
            if (!_totalProgress.TryGetValue(targetRacerId, out double myProg))
                return 1;

            int rank = 1;
            foreach (KeyValuePair<string, double> kvp in _totalProgress)
            {
                if (!string.Equals(kvp.Key, targetRacerId, StringComparison.Ordinal) && kvp.Value > myProg)
                    rank++;
            }
            return rank;
        }
    }

    /// <summary>
    /// Deterministic win/lose evaluator for playable Phase 2B mini-game modes.
    /// [Prototype / Non-Final — WORLD-CONTENT / RACE-RANK / POLICE-EDGE DEFERRED]
    /// </summary>
    public static class GameModeSessionEvaluator
    {
        // [Prototype / Non-Final — WORLD-CONTENT DEFERRED]
        public const double DefaultCountdownSeconds = 3.0;
        public const double DefaultHeistTimeLimitSeconds = 120.0;
        public const int DefaultPursuitEscapeRewardCredits = 1500;
        public const int DefaultOfficialFirstPlaceCredits = 2500;
        public const int DefaultOfficialSecondPlaceCredits = 1400;
        public const int DefaultOfficialThirdPlaceCredits = 800;
        public const int DefaultOfficialFinishCredits = 300;

        public static int ComputeRaceRewardCredits(int position)
        {
            switch (position)
            {
                case 1: return DefaultOfficialFirstPlaceCredits;
                case 2: return DefaultOfficialSecondPlaceCredits;
                case 3: return DefaultOfficialThirdPlaceCredits;
                default: return DefaultOfficialFinishCredits;
            }
        }

        public static GameRunResultSummary BuildPursuitOutcomeResult(
            PlayableGameMode mode,
            PursuitRuntimeOutcome pursuitOutcome,
            int totalRacers,
            double elapsedSeconds,
            double finalDamagePercent,
            int legalFineCredits = 600,
            int impoundFeeCredits = 400)
        {
            if (pursuitOutcome == PursuitRuntimeOutcome.Arrested)
            {
                return new GameRunResultSummary(
                    mode: mode,
                    outcome: RunOutcomeKind.Busted,
                    isWin: false,
                    HeadlineFor(RunOutcomeKind.Busted),
                    $"Arrested within police capture range. Fine {legalFineCredits} Cr + Impound {impoundFeeCredits} Cr.",
                    creditsDelta: -(legalFineCredits + impoundFeeCredits),
                    notorietyDelta: -PursuitEncounterService.DefaultArrestNotorietyLoss,
                    finalPosition: totalRacers,
                    totalRacers: totalRacers,
                    elapsedSeconds: elapsedSeconds,
                    finalDamagePercent: finalDamagePercent,
                    vehicleImpounded: true,
                    awardedReliefGrant: false);
            }

            return new GameRunResultSummary(
                mode: mode,
                outcome: RunOutcomeKind.Escaped,
                isWin: true,
                HeadlineFor(RunOutcomeKind.Escaped),
                $"Evaded police search! +{DefaultPursuitEscapeRewardCredits} Cr & +{PursuitEncounterService.DefaultEscapeNotorietyGain:F0} Street Notoriety.",
                creditsDelta: DefaultPursuitEscapeRewardCredits,
                notorietyDelta: PursuitEncounterService.DefaultEscapeNotorietyGain,
                finalPosition: 1,
                totalRacers: 1,
                elapsedSeconds: elapsedSeconds,
                finalDamagePercent: finalDamagePercent,
                vehicleImpounded: false,
                awardedReliefGrant: false);
        }

        public static GameRunResultSummary BuildRaceFinishResult(
            PlayableGameMode mode,
            int position,
            int totalRacers,
            double elapsedSeconds,
            double finalDamagePercent,
            bool pursuitContinuesPostFinish,
            bool awardedReliefGrant = false)
        {
            int reward = mode == PlayableGameMode.BankruptcyLoanerPve ? 0 : ComputeRaceRewardCredits(position);
            RunOutcomeKind outcome = position == 1
                ? RunOutcomeKind.Victory
                : (position <= 3 ? RunOutcomeKind.Podium : RunOutcomeKind.Finished);

            string details = mode == PlayableGameMode.BankruptcyLoanerPve
                ? "Lowest-tier PvE cleared with Free Stock Loaner! ReliefGrant vehicle awarded."
                : $"Finished P{position} / {totalRacers} in {elapsedSeconds:F1} s (+{reward} Cr)."
                  + (pursuitContinuesPostFinish ? " Police pursuit continues in open world!" : string.Empty);

            return new GameRunResultSummary(
                mode: mode,
                outcome: outcome,
                isWin: position <= 3 || mode == PlayableGameMode.BankruptcyLoanerPve,
                headline: HeadlineFor(outcome),
                details: details,
                creditsDelta: reward,
                notorietyDelta: 0.0,
                finalPosition: position,
                totalRacers: totalRacers,
                elapsedSeconds: elapsedSeconds,
                finalDamagePercent: finalDamagePercent,
                vehicleImpounded: false,
                awardedReliefGrant: awardedReliefGrant);
        }

        public static GameRunResultSummary BuildHeistSuccessResult(
            double elapsedSeconds,
            double finalDamagePercent,
            int rewardCredits = HeistMissionRuntime.DefaultRewardCredits) =>
            new GameRunResultSummary(
                mode: PlayableGameMode.ArmoredConvoyHeist,
                outcome: RunOutcomeKind.MissionSuccess,
                isWin: true,
                headline: HeadlineFor(RunOutcomeKind.MissionSuccess),
                details: $"Armored convoy immobilized in {elapsedSeconds:F1} s! (+{rewardCredits} Cr, Insurance Risk untouched).",
                creditsDelta: rewardCredits,
                notorietyDelta: 0.0,
                finalPosition: 1,
                totalRacers: 1,
                elapsedSeconds: elapsedSeconds,
                finalDamagePercent: finalDamagePercent,
                vehicleImpounded: false,
                awardedReliefGrant: false);

        public static GameRunResultSummary BuildFailureResult(
            PlayableGameMode mode,
            RunOutcomeKind outcome,
            string details,
            double elapsedSeconds,
            double finalDamagePercent) =>
            new GameRunResultSummary(
                mode: mode,
                outcome: outcome,
                isWin: false,
                headline: HeadlineFor(outcome),
                details: details,
                creditsDelta: 0,
                notorietyDelta: 0.0,
                finalPosition: 0,
                totalRacers: 1,
                elapsedSeconds: elapsedSeconds,
                finalDamagePercent: finalDamagePercent,
                vehicleImpounded: false,
                awardedReliefGrant: false);

        public static string HeadlineFor(RunOutcomeKind outcome)
        {
            switch (outcome)
            {
                case RunOutcomeKind.Victory: return "VICTORY!";
                case RunOutcomeKind.MissionSuccess: return "MISSION SUCCESS!";
                case RunOutcomeKind.Escaped: return "ESCAPED!";
                case RunOutcomeKind.Podium: return "PODIUM FINISH!";
                case RunOutcomeKind.Finished: return "RACE FINISHED";
                case RunOutcomeKind.Busted: return "BUSTED!";
                case RunOutcomeKind.Wrecked: return "VEHICLE WRECKED!";
                case RunOutcomeKind.TimeUp: return "TIME UP!";
                case RunOutcomeKind.Aborted: return "RUN ABORTED";
                default: return "COMPLETE";
            }
        }
    }
}
