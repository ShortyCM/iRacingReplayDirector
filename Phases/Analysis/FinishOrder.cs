using iRacingSDK;
using System.Collections.Generic;
using System.Linq;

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

        internal FinishOrder(IEnumerable<FinishCrossing> crossings)
        {
            this.crossings = crossings.OrderBy(crossing => crossing.ReplayFrame).ToArray();
            byCar = this.crossings.ToDictionary(crossing => crossing.CarIdx);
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

        internal FinishCrossing Next(int frame, Telemetry telemetry)
        {
            var driverCount = telemetry.SessionData.DriverInfo.CompetingDrivers.Length;
            FinishCrossing first = null;
            foreach (var crossing in crossings)
            {
                if (crossing.ReplayFrame <= frame || crossing.CarIdx >= driverCount || telemetry.Cars[crossing.CarIdx].HasSeenCheckeredFlag)
                    continue;

                if (crossing.IsClassPodium)
                    return crossing;
                if (first == null)
                    first = crossing;
            }
            return first;
        }
    }
}
