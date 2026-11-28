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
using System.Linq;
using System.Threading;


namespace iRacingReplayDirector.Phases
{
    public partial class IRacingReplay
    {
        int raceStartFrameNumber;
        internal Incidents incidents;
        private List<Overtake> overtakes;
        private const int AnalysisReplaySpeed = 16;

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
            onComplete();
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
