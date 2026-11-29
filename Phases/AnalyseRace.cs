// This file is part of iRacingReplayDirector.
//
// Copyright 2014 Dean Netherton
// https://github.com/vipoo/iRacingReplayDirector.net
//
// Copyright 2020 Merlin Cooper 
// https://github.com/MerlinCooper/iRacingReplayDirector
//
// iRacingReplayDirector is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// iRacingReplayDirector is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with iRacingReplayDirector.  If not, see <http://www.gnu.org/licenses/>.
//

using iRacingReplayDirector.Phases.Analysis;
using iRacingReplayDirector.Support;
using iRacingSDK;
using iRacingSDK.Support;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;


namespace iRacingReplayDirector.Phases
{
    public partial class IRacingReplay
    {
        int raceStartFrameNumber;
        internal Incidents incidents;
        private List<Overtake> overtakes;
        private FinishOrder finishOrder;
        private const int AnalysisReplaySpeed = 16;
        private const int FinishScanSpeed = 4;

        public void _AnalyseRace(Action onComplete)
        {
            var hwnd = Win32.Messages.FindWindow(null, "iRacing.com Simulator");
            Win32.Messages.ShowWindow(hwnd, Win32.Messages.SW_SHOWNORMAL);
            Win32.Messages.SetForegroundWindow(hwnd);
            Thread.Sleep(Settings.Default.PeriodWaitForIRacingSwitch);

            var data = iRacing.GetDataFeed()
                .WithCorrectedPercentages()
                .AtSpeed(AnalysisReplaySpeed)
                .RaceOnly()
                .First(d => d.Telemetry.SessionState == SessionState.Racing);

            raceStartFrameNumber = data.Telemetry.ReplayFrameNum - (60 * 20);

            if (raceStartFrameNumber < 0)
            {
                TraceInfo.WriteLine("Unable to start capturing at 20 seconds prior to race start.  Starting at start of replay file.");
                raceStartFrameNumber = 0;
            }

            TraceDebug.WriteLine(data.Telemetry.ToString());

            iRacing.Replay.SetSpeed(0);
            AnalyseIncidents();
            overtakes = scanOvertakes ? AnalyseOvertakes(data.Telemetry.SessionNum) : null;
            finishOrder = AnalyseFinishOrder(data);
            if (finishOrder == null || finishOrder.LastFrame == 0)
                TraceInfo.WriteLine("Replay finish crossings unavailable. Using the running replay data for finish coverage.");
            onComplete();
        }

        private FinishOrder AnalyseFinishOrder(DataSample raceStart)
        {
            TraceInfo.WriteLine("Reading the finish order from the replay.");
            var raceSession = raceStart.Telemetry.SessionNum;
            try
            {
                iRacing.Replay.SetSpeed(0);
                iRacing.Replay.MoveToEnd();
                // ReplayFrameNumEnd counts frames remaining to the end of the tape.
                var end = ReadFinishSample(t => t.ReplayFrameNum > raceStart.Telemetry.ReplayFrameNum
                    && t.ReplayFrameNumEnd >= 0 && t.ReplayFrameNumEnd <= 2);
                if (end == null)
                    return null;

                var race = end.SessionData.SessionInfo.Sessions.FirstOrDefault(session => session.SessionNum == raceSession);
                if (race == null || race.ResultsPositions == null || race.ResultsLapsComplete <= 0 ||
                    !IsPastWinningLap(end.Telemetry, raceSession, race.ResultsLapsComplete))
                    return null;

                var results = race.ResultsPositions.Where(result => result.Position > 0).OrderBy(result => result.Position).ToArray();
                var winner = results.FirstOrDefault(result => result.Position == 1 && result.ReasonOutId == 0);
                var classIds = end.Telemetry.RaceCars.ToDictionary(car => (long)car.CarIdx, car => car.Details.Driver.CarClassID);
                if (winner == null || !classIds.ContainsKey(winner.CarIdx))
                    return null;

                var podium = new HashSet<long>();
                if (classIds.Values.Distinct().Count() > 1)
                {
                    podium.UnionWith(results.Where(result => classIds.ContainsKey(result.CarIdx))
                        .GroupBy(result => classIds[result.CarIdx])
                        .SelectMany(group => group.OrderBy(result => result.ClassPosition < 0 ? long.MaxValue : result.ClassPosition)
                            .ThenBy(result => result.Position).Take(3))
                        .Where(result => result.ReasonOutId == 0).Select(result => result.CarIdx));
                }

                // Locate the checkered flag by seeking, then play only the finish portion.
                var before = raceStart.Telemetry.ReplayFrameNum;
                var after = end.Telemetry.ReplayFrameNum;
                while (after - before > 2 * FinishOrder.FramesPerSecond)
                {
                    var frame = before + (after - before) / 2;
                    iRacing.Replay.MoveToFrame(frame);
                    var sample = ReadFinishSample(t => Math.Abs(t.ReplayFrameNum - frame) <= 32);
                    if (sample == null)
                        return null;

                    if (IsPastWinningLap(sample.Telemetry, raceSession, race.ResultsLapsComplete))
                        after = sample.Telemetry.ReplayFrameNum;
                    else
                        before = sample.Telemetry.ReplayFrameNum;
                }

                iRacing.Replay.MoveToFrame(Math.Max(raceStart.Telemetry.ReplayFrameNum, before - 2 * FinishOrder.FramesPerSecond));
                var remaining = new HashSet<long>(results.Where(result => result.ReasonOutId == 0 && classIds.ContainsKey(result.CarIdx))
                    .Select(result => result.CarIdx));
                var crossings = new List<FinishCrossing>();
                iRacing.Replay.NoWait.SetSpeed(FinishScanSpeed);
                var samples = iRacing.GetDataFeed().SkipWhile(sample => !sample.IsConnected)
                    .TakeWhile(sample => sample.IsConnected)
                    .TakeUntil(3.Seconds()).AfterReplayPaused()
                    .VerifyReplayFrames().WithLastSample().WithCorrectedPercentages();
                foreach (var sample in samples)
                {
                    token.ThrowIfCancellationRequested();
                    var telemetry = sample.Telemetry;
                    if (telemetry.SessionNum > raceSession)
                        break;
                    if (!IsPastWinningLap(telemetry, raceSession, race.ResultsLapsComplete) || sample.LastSample == null)
                        continue;

                    var previous = sample.LastSample.Telemetry;
                    var completedLaps = ReadCompletedLaps(telemetry);
                    var previousCompletedLaps = ReadCompletedLaps(previous);
                    foreach (var result in results)
                    {
                        var carIdx = (int)result.CarIdx;
                        if (!remaining.Contains(carIdx))
                            continue;

                        var completedResultLap = result.LapsComplete > 0 && completedLaps != null && previousCompletedLaps != null
                            && completedLaps[carIdx] == result.LapsComplete && previousCompletedLaps[carIdx] == result.LapsComplete - 1;
                        var crossed = carIdx == winner.CarIdx || (telemetry.HasData(carIdx) &&
                            (completedResultLap || (previous.HasData(carIdx) && previous.CarIdxLapDistPct[carIdx] > 0.90f
                                && telemetry.CarIdxLapDistPct[carIdx] >= 0 && telemetry.CarIdxLapDistPct[carIdx] < 0.10f)));
                        if (!crossed)
                            continue;

                        crossings.Add(new FinishCrossing { CarIdx = carIdx, ReplayFrame = telemetry.ReplayFrameNum,
                            IsClassPodium = podium.Contains(carIdx) });
                        remaining.Remove(carIdx);
                    }
                    if (remaining.Count == 0)
                        break;
                }

                TraceInfo.WriteLine("Read {0} finish-line crossings from the replay.", crossings.Count);
                return new FinishOrder(crossings);
            }
            finally
            {
                iRacing.Replay.NoWait.SetSpeed(0);
                iRacing.Replay.MoveToFrame(raceStartFrameNumber);
            }
        }

        private DataSample ReadFinishSample(Func<Telemetry, bool> matches)
        {
            var timer = Stopwatch.StartNew();
            foreach (var sample in iRacing.GetDataFeed())
            {
                token.ThrowIfCancellationRequested();
                if (sample.IsConnected && matches(sample.Telemetry))
                    return sample;
                if (timer.Elapsed >= 3.Seconds())
                    break;
            }
            return null;
        }

        private static bool IsPastWinningLap(Telemetry telemetry, int raceSession, long winningLaps)
        {
            return telemetry.SessionNum > raceSession ||
                (telemetry.SessionNum == raceSession && telemetry.RaceLaps > winningLaps);
        }

        private static int[] ReadCompletedLaps(Telemetry telemetry)
        {
            object completedLaps;
            return telemetry.TryGetValue("CarIdxLapCompleted", out completedLaps) ? completedLaps as int[] : null;
        }

        private List<Overtake> AnalyseOvertakes(int raceSession)
        {
            TraceInfo.WriteLine("Scanning the full race for overtakes at {0}x.", AnalysisReplaySpeed);
            var scan = new OvertakeScan(incidents);
            iRacing.Replay.MoveToFrame(raceStartFrameNumber);
            iRacing.Replay.NoWait.SetSpeed(AnalysisReplaySpeed);
            try
            {
                var samples = iRacing.GetDataFeed().TakeWhile(sample => sample.IsConnected)
                    .TakeUntil(3.Seconds()).AfterReplayPaused()
                    .SkipWhile(sample => sample.Telemetry.SessionNum != raceSession)
                    .TakeWhile(sample => sample.Telemetry.SessionNum == raceSession && sample.Telemetry.SessionState != SessionState.CoolDown)
                    .VerifyReplayFrames().WithCorrectedPercentages().WithFinishingStatus();
                foreach (var sample in samples)
                {
                    token.ThrowIfCancellationRequested();
                    scan.Process(sample);
                }
            }
            finally
            {
                iRacing.Replay.NoWait.SetSpeed(0);
                iRacing.Replay.MoveToFrame(raceStartFrameNumber);
            }

            TraceInfo.WriteLine("Overtake scan found {0} passes.", scan.Passes.Count);
            return scan.Passes.OrderBy(pass => pass.ReplayFrame).ThenBy(pass => pass.ClassPosition).ToList();
        }

        void AnalyseIncidents()
        {
            iRacing.Replay.MoveToFrame(raceStartFrameNumber);

            incidents = new Incidents();

            if (!Settings.Default.DisableIncidentsSearch)
            {
                var incidentSamples = iRacing.GetDataFeed().RaceIncidents2(Settings.Default.IncidentScanWait, shortTestOnly ? 12 : int.MaxValue);

                foreach (var data in incidentSamples)
                    incidents.Process(data);
            }
        }
    }
}
