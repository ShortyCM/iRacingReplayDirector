// This file is part of iRacingReplayDirector.
//
// Copyright 2014 Dean Netherton
// https://github.com/vipoo/iRacingReplayDirector.net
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

using iRacingDirector.Plugin;
using iRacingReplayDirector.Phases.Capturing;
using iRacingReplayDirector.Phases.Direction;
using iRacingSDK;
using iRacingSDK.Support;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace iRacingReplayDirector.Phases
{
    public partial class IRacingReplay
    {
        List<RadioTransmission> qualifyingRadio;

        void _CaptureOpeningScenes(Action onComplete)
        {
            var data = iRacing.GetDataFeed().First();
            var results = new EventData(data.SessionData).QualifyingClassification;
            var duration = FlashCardPagingCalculator.GetQualifyingDuration(results.Length);
            if (duration == TimeSpan.Zero)
                return;

            if (!iRacing.Replay.AttempToMoveToQualifyingSection())
                return;

            data = iRacing.GetDataFeed().First();
            var f = data.Telemetry.ReplayFrameNum;
            iRacing.Replay.MoveToFrame(f + 60 * 4, ReplayPositionMode.Begin, 100);
            iRacing.Replay.SetSpeed(1);

            var camera = data.SessionData.CameraInfo.Groups.FirstOrDefault(c => c.GroupName == "Scenic");
            if (camera == null)
                camera = data.SessionData.CameraInfo.Groups.FirstOrDefault(c => c.GroupName.StartsWith("Pit Lane"));
            if (camera == null)
                camera = data.SessionData.CameraInfo.Groups.FirstOrDefault(c => c.GroupName == "Chopper");
            if (camera == null)
                camera = data.SessionData.CameraInfo.Groups.FirstOrDefault(c => c.GroupName == "TV3");
            if (camera == null)
                camera = data.SessionData.CameraInfo.Groups.First();

            var scenicCameras = camera.GroupNum;
            var aCar = data.SessionData.DriverInfo.CompetingDrivers[1].CarNumberRaw;
            iRacing.Replay.CameraOnDriver((short)aCar, (short)scenicCameras);

            var videoCapture = new VideoCapture();
            videoCapture.Activate(workingFolder);
            var captureClock = Stopwatch.StartNew();
            var radio = new List<RadioTransmission>();
            Task.Run(() => CaptureQualifyingRadio(radio, captureClock, duration));
            Thread.Sleep(duration);

            var fileNames = videoCapture.Deactivate();
            if (fileNames.Count == 0)
                return;

            lock (radio)
                qualifyingRadio = new List<RadioTransmission>(radio);
            TraceInfo.WriteLine("Captured intro video into file {0}", fileNames[0]);
            _WithIntroVideo(fileNames[0].FileName);
        }

        void CaptureQualifyingRadio(List<RadioTransmission> radio, Stopwatch captureClock, TimeSpan duration)
        {
            try
            {
                foreach (var sample in new iRacingConnection().GetDataFeed(logging: false))
                {
                    lock (radio)
                    {
                        var elapsed = captureClock.Elapsed;
                        if (elapsed >= duration || token.IsCancellationRequested)
                            break;
                        if (sample.IsConnected)
                            RecordBroadcastData.RecordRadio(radio, sample.Telemetry, elapsed.TotalSeconds);
                    }
                }
            }
            catch (Exception error)
            {
                TraceError.WriteLine("Unable to capture qualifying radio telemetry. {0}", error.Message);
            }
        }
    }
}
