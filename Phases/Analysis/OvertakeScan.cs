using iRacingSDK;
using System;
using System.Collections.Generic;
using System.Linq;

namespace iRacingReplayDirector.Phases.Analysis
{
    public sealed class Overtake
    {
        public int PassingCarIdx;
        public int PassedCarIdx;
        public int Position;
        public int ClassPosition;
        public int ReplayFrame;
        public double PassSessionTime;
        public double StartSessionTime;
        public double EndSessionTime;
    }

    internal sealed class OvertakeScan
    {
        private const int MaxCars = 64;
        private const double ConfirmationSeconds = 1;
        private const double LeadInSeconds = 5;
        private const double TailSeconds = 4;
        internal const double IncidentCooldownSeconds = 5;

        private struct Pair
        {
            public int Order;
            public Overtake Pending;
        }

        private readonly Pair[,] pairs = new Pair[MaxCars, MaxCars];
        private readonly float[] distance = new float[MaxCars];
        private readonly long[] classIds = new long[MaxCars];
        private readonly float[] previousDistance = Enumerable.Repeat(-1f, MaxCars).ToArray();
        private readonly Incidents.Incident[] incidents;
        private int lastFrame = -1;
        internal readonly List<Overtake> Passes = new List<Overtake>();

        internal OvertakeScan(Incidents incidents)
        {
            this.incidents = incidents.ToArray();
        }

        internal void Process(DataSample data)
        {
            var telemetry = data.Telemetry;
            var frame = telemetry.ReplayFrameNum;
            if (frame <= lastFrame)
                return;
            lastFrame = frame;

            var time = telemetry.SessionTime;
            if ((telemetry.SessionState != SessionState.Racing && telemetry.SessionState != SessionState.Checkered)
                || telemetry.UnderPaceCar || incidents.Any(incident => time >= incident.StartSessionTime.TotalSeconds
                    && time < incident.EndSessionTime.TotalSeconds + IncidentCooldownSeconds))
            {
                Array.Clear(pairs, 0, pairs.Length);
                return;
            }

            for (var i = 0; i < MaxCars; i++)
                distance[i] = -1;
            foreach (var car in telemetry.RaceCars)
            {
                if (car.HasData && !car.HasSeenCheckeredFlag && car.TrackSurface == TrackLocation.OnTrack
                    && !car.Details.IsOnPitRoad && car.DistancePercentage >= 0 && car.DistancePercentage <= 1)
                {
                    distance[car.CarIdx] = car.TotalDistance;
                    classIds[car.CarIdx] = car.Details.Driver.CarClassID;
                }
            }

            for (var first = 0; first < MaxCars; first++)
            {
                for (var second = first + 1; second < MaxCars; second++)
                    UpdatePair(telemetry, first, second, ref pairs[first, second]);
            }

            Array.Copy(distance, previousDistance, MaxCars);
        }

        private void UpdatePair(Telemetry telemetry, int first, int second, ref Pair pair)
        {
            if (distance[first] < 0 || distance[second] < 0 || classIds[first] != classIds[second]
                || distance[first] + 0.005f < previousDistance[first]
                || distance[second] + 0.005f < previousDistance[second])
            {
                pair = default(Pair);
                return;
            }

            var order = distance[first].CompareTo(distance[second]);
            if (order == 0)
                return;
            if (pair.Order == 0 || order == pair.Order)
            {
                pair.Order = order;
                pair.Pending = null;
                return;
            }

            if (pair.Pending == null)
            {
                var leader = order > 0 ? first : second;
                pair.Pending = NewPass(telemetry, leader, order > 0 ? second : first);
            }
            else if (telemetry.SessionTime - pair.Pending.PassSessionTime >= ConfirmationSeconds)
            {
                Passes.Add(pair.Pending);
                pair.Order = order;
                pair.Pending = null;
            }
        }

        private Overtake NewPass(Telemetry telemetry, int passing, int passed)
        {
            var time = telemetry.SessionTime;
            var position = telemetry.Positions[passing];
            var classId = classIds[passing];
            var classPosition = 1 + telemetry.RaceCars.Count(car => car.Details.Driver.CarClassID == classId && car.Position < position);

            var start = time - LeadInSeconds;
            var end = time + TailSeconds;
            foreach (var incident in incidents)
            {
                var incidentStart = incident.StartSessionTime.TotalSeconds;
                var cooldownEnd = incident.EndSessionTime.TotalSeconds + IncidentCooldownSeconds;
                if (cooldownEnd <= time)
                    start = Math.Max(start, cooldownEnd);
                if (incidentStart > time)
                    end = Math.Min(end, incidentStart);
            }

            return new Overtake
            {
                PassingCarIdx = passing,
                PassedCarIdx = passed,
                Position = position,
                ClassPosition = classPosition,
                ReplayFrame = telemetry.ReplayFrameNum,
                PassSessionTime = time,
                StartSessionTime = start,
                EndSessionTime = end
            };
        }
    }
}
