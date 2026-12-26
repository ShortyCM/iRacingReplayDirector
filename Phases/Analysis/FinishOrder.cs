using iRacingSDK;
using System;
using System.Collections.Generic;
using System.Linq;
using RaceSession = iRacingSDK.SessionData._SessionInfo._Sessions;
using Result = iRacingSDK.SessionData._SessionInfo._Sessions._ResultsPositions;

namespace iRacingReplayDirector.Phases.Analysis
{
    internal sealed class FinishCrossing
    {
        internal int CarIdx;
        internal int ReplayFrame;
        internal bool IsClassPodium;
    }

    internal sealed class FinishOrder
    {
        internal const int FramesPerSecond = 60;

        private readonly FinishCrossing[] crossings;
        private readonly Dictionary<int, FinishCrossing> byCar;
        private readonly HashSet<int> checkedCars = new HashSet<int>();
        private readonly Dictionary<long, Result> finalResults;

        internal FinishOrder(IEnumerable<FinishCrossing> crossings, RaceSession finalRace = null)
        {
            this.crossings = crossings.OrderBy(crossing => crossing.ReplayFrame).ToArray();
            byCar = this.crossings.ToDictionary(crossing => crossing.CarIdx);
            FinalRace = finalRace;
            if (finalRace != null)
                finalResults = finalRace.ResultsPositions.ToDictionary(result => result.CarIdx);
        }

        internal RaceSession FinalRace { get; private set; }

        internal Result ResultFor(Car car)
        {
            if (finalResults == null)
                return car.ResultPosition;

            Result result;
            finalResults.TryGetValue(car.CarIdx, out result);
            return result;
        }

        internal int LastFrame
        {
            get { return crossings.Length == 0 ? 0 : crossings[crossings.Length - 1].ReplayFrame; }
        }

        internal FinishCrossing ForCar(int carIdx)
        {
            FinishCrossing crossing;
            byCar.TryGetValue(carIdx, out crossing);
            return crossing;
        }

        internal void ReadFinishes(Telemetry telemetry)
        {
            var flags = ReadCarSessionFlags(telemetry);
            if (flags != null)
                for (var carIdx = 0; carIdx < flags.Length; carIdx++)
                    if (HasCheckeredFlag(flags, carIdx))
                        checkedCars.Add(carIdx);

            var session = FinalRace ?? telemetry.Session;
            if (telemetry.SessionState != SessionState.Checkered || session == null || session.ResultsOfficial != 1 || session.ResultsPositions == null)
                return;

            foreach (var result in session.ResultsPositions)
                if (result.Position > 0 && result.ReasonOutId == 0 && !checkedCars.Contains((int)result.CarIdx) &&
                    HasFinalTiming(telemetry, result))
                    checkedCars.Add((int)result.CarIdx);
        }

        internal static bool HasCheckeredFlag(int[] flags, int carIdx)
        {
            return flags != null && carIdx >= 0 && carIdx < flags.Length && flags[carIdx] != -1 &&
                (flags[carIdx] & (int)SessionFlags.checkered) != 0;
        }

        internal static int[] ReadCarSessionFlags(Telemetry telemetry)
        {
            object value;
            return telemetry.TryGetValue("CarIdxSessionFlags", out value) ? value as int[] : null;
        }

        internal static bool HasFinalTiming(Telemetry telemetry, Result result)
        {
            // F2 reports the final gap for a scored finisher. The winner always has a zero gap.
            var finalLap = MatchesTiming(telemetry, "CarIdxLastLapTime", result.CarIdx, result.LastTime);
            return result.Time <= 0 ? finalLap : MatchesTiming(telemetry, "CarIdxF2Time", result.CarIdx, result.Time) &&
                (result.LastTime <= 0 || finalLap);
        }

        private static bool MatchesTiming(Telemetry telemetry, string field, long carIdx, double officialTime)
        {
            object raw;
            if (officialTime <= 0 || !telemetry.TryGetValue(field, out raw))
                return false;

            var times = raw as float[];
            return times != null && carIdx >= 0 && carIdx < times.Length && times[carIdx] > 0 &&
                Math.Abs(times[carIdx] - officialTime) <= 0.001;
        }

        internal bool HasFinished(Car car, int replayFrame)
        {
            if (checkedCars.Contains(car.CarIdx))
                return true;

            var crossing = ForCar(car.CarIdx);
            return crossing == null ? car.HasSeenCheckeredFlag : replayFrame >= crossing.ReplayFrame;
        }

        internal FinishCrossing Next(int frame, Telemetry telemetry, int? holdUntilFrame = null)
        {
            var driverCount = telemetry.SessionData.DriverInfo.CompetingDrivers.Length;
            FinishCrossing first = null;
            foreach (var crossing in crossings)
            {
                if (holdUntilFrame.HasValue && crossing.ReplayFrame > holdUntilFrame.Value)
                    break;

                if (crossing.ReplayFrame <= frame || crossing.CarIdx >= driverCount || HasFinished(telemetry.Cars[crossing.CarIdx], frame))
                    continue;

                if (holdUntilFrame.HasValue || crossing.IsClassPodium)
                    return crossing;
                if (first == null)
                    first = crossing;
            }
            return first;
        }
    }
}
