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
using iRacingReplayDirector.Phases.Analysis;
using iRacingReplayDirector.Phases.Capturing;
using iRacingReplayDirector.Phases.Direction;
using iRacingReplayDirector.Phases.Transcoding;
using iRacingReplayDirector.Support;
using iRacingSDK;
using iRacingSDK.Support;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace iRacingReplayDirector.Phases
{
    public partial class IRacingReplay
    {
        string workingFolder;
        string introVideo;


        void _WithWorkingFolder(string workingFolder)
        {
            this.workingFolder = workingFolder;
        }

        void _WithIntroVideo(string fileName)
        {
            this.introVideo = fileName;
        }

        void _CaptureRace(Action<string> onComplete)
        {
            _CaptureRaceTest(onComplete, new iRacingConnection().GetBufferedDataFeed());
        }

        internal void _CaptureRaceTest(Action<string> onComplete, IEnumerable<DataSample> samples)
        {
            var overlayData = new OverlayData();
            if (qualifyingRadio != null)
                overlayData.Broadcast.QualifyingRadio = qualifyingRadio;
            if (overtakes != null)
                overlayData.Overtakes.AddRange(overtakes);
            var removalEdits = new RemovalEdits(overlayData.RaceEvents);
            var commentaryMessages = new CommentaryMessages(overlayData);
            var recordPitStop = new RecordPitStop(commentaryMessages);
            var recordBroadcastData = new RecordBroadcastData(overlayData.Broadcast);
            var fastestLaps = new RecordFastestLaps(overlayData);
            var raceFinishOrder = finishOrder ?? new FinishOrder(Enumerable.Empty<FinishCrossing>());
            var replayControl = new ReplayControl(samples.First().SessionData, incidents, removalEdits, TrackCameras,
                overtakes == null ? null : overlayData, raceFinishOrder);
            var sessionDataCapture = new SessionDataCapture(overlayData);
            var captureLeaderBoardEveryHalfSecond = new SampleFilter(TimeSpan.FromSeconds(0.5),
                new CaptureLeaderBoard(overlayData, commentaryMessages, removalEdits, raceFinishOrder).Process);
            var captureCamDriverEveryQuaterSecond = new SampleFilter(TimeSpan.FromSeconds(0.25),
                 new CaptureCamDriver(overlayData, raceFinishOrder).Process);

            var captureCamDriverEvery4Seconds = new SampleFilter(TimeSpan.FromSeconds(4),
                new LogCamDriver().Process);


            TraceDebug.WriteLine("Cameras:");
            TraceDebug.WriteLine(TrackCameras.ToString());



            var videoCapture = new VideoCapture();

            ApplyFirstLapCameraDirection(samples, replayControl);

            samples = samples
                .VerifyReplayFrames()
                .WithCorrectedPercentages()
                .WithCorrectedDistances()
                .WithFastestLaps()
                .WithFinishingStatus()
                .TakeUntil(3.Seconds()).AfterReplayPaused();

            if (shortTestOnly)
            {
                samples = samples.AtSpeed(Settings.Default.TimingFactorForShortTest);
                Settings.AppliedTimingFactor = 1.0 / Settings.Default.TimingFactorForShortTest;
            }

            videoCapture.Activate(workingFolder);
            var captureClock = Stopwatch.StartNew();

            overlayData.CapturedVersion = Assembly.GetExecutingAssembly().GetName().Version.ToString();

            TimeSpan? raceCompleteSince = null;
            const double postRollSeconds = 3;
            foreach (var data in samples)
            {
                var relativeTime = captureClock.Elapsed;
                var sessionTime = data.Telemetry.SessionTimeSpan;
                if (!RaceCoverageComplete(data.Telemetry, raceFinishOrder))
                {
                    raceCompleteSince = null;
                    overlayData.RaceVideoEnd = null;
                }
                else if (!raceCompleteSince.HasValue)
                    raceCompleteSince = sessionTime;

                TraceDebug.WriteLine("Recording at time: {0}", relativeTime);

                recordPitStop.Process(data, relativeTime);
                replayControl.Process(data, relativeTime);
                sessionDataCapture.Process(data);
                captureLeaderBoardEveryHalfSecond.Process(data, relativeTime);
                captureCamDriverEveryQuaterSecond.Process(data, relativeTime);
                recordBroadcastData.Process(data, relativeTime);
                fastestLaps.Process(data, relativeTime);
                removalEdits.Process(data, relativeTime);
                captureCamDriverEvery4Seconds.Process(data, relativeTime);

                // Finish coverage uses replay time. Results and the fade use recorded video time.
                if (!raceCompleteSince.HasValue || sessionTime - raceCompleteSince.Value < 3.Seconds())
                    continue;

                if (!overlayData.RaceVideoEnd.HasValue)
                {
                    var end = relativeTime.TotalSeconds;
                    if (overlayData.TimeForOutroOverlay.HasValue)
                    {
                        sessionDataCapture.UseFinalRace(raceFinishOrder.FinalRace);
                        var results = new EventData(overlayData.SessionData).FinalClassification;
                        var duration = FlashCardPagingCalculator.GetFinalResultsDuration(results.Length);
                        end = Math.Max(end, overlayData.TimeForOutroOverlay.Value + duration.TotalSeconds + Transcoder.FadeSeconds);
                    }
                    overlayData.RaceVideoEnd = end;
                }
                if (relativeTime.TotalSeconds >= overlayData.RaceVideoEnd.Value + postRollSeconds)
                    break;
            }

            var files = videoCapture.Deactivate();

            replayControl.FinishOvertakes();
            removalEdits.Stop();

            sessionDataCapture.UseFinalRace(raceFinishOrder.FinalRace);
            var overlayFile = SaveOverlayData(overlayData, files);

            iRacing.Replay.SetSpeed(0);

            AltTabBackToApp();

            if (files.Count == 0)
                throw new Exception("Unable to find video files in '{0}' - possible wrong working folder".F(workingFolder));

            _WithOverlayFile(overlayFile);

            onComplete(overlayFile);

            //terminate iRacing after video capture completed to free up CPU resources
            if (bCloseiRacingAfterRecording)
            {
                try
                {
                    //To be added: Option to select/deselect termination of iRacing after capturing video in new settings Dialog
                    Process[] iRacingProc = Process.GetProcessesByName("iRacingSim64DX11");
                    iRacingProc[0].Kill();
                }
                catch
                {
                    throw new Exception("Could not terminate iRacing Simulator".F(workingFolder));
                }
            }
        }

        static bool RaceCoverageComplete(Telemetry telemetry, FinishOrder raceFinishOrder)
        {
            if (telemetry.Session.SessionType != "Race")
                return false;

            raceFinishOrder.ReadFinishes(telemetry);
            if (telemetry.SessionState == SessionState.CoolDown)
                return true;

            return telemetry.LeaderHasFinished && telemetry.RaceCars.All(car =>
                raceFinishOrder.HasFinished(car, telemetry.ReplayFrameNum) ||
                (car.HasRetired && raceFinishOrder.ForCar(car.CarIdx) == null));
        }

        static void AltTabBackToApp()
        {
            KeyboardEmulator.SendHotkey(KeyboardEmulator.Win32VirtualKeyCodes.VK_TAB, KeyboardEmulator.Win32VirtualKeyCodes.VK_MENU);
            /*Keyboard.keybd_event(Keyboard.VK_MENU, 0, 0, UIntPtr.Zero);
            Thread.Sleep(200);
            Keyboard.keybd_event(Keyboard.VK_TAB, 0, 0, UIntPtr.Zero);
            Thread.Sleep(200);
            Keyboard.keybd_event(Keyboard.VK_TAB, 0, Keyboard.KEYEVENTF_KEYUP, UIntPtr.Zero);
            Thread.Sleep(200);
            Keyboard.keybd_event(Keyboard.VK_MENU, 0, Keyboard.KEYEVENTF_KEYUP, UIntPtr.Zero);*/
        }

        void ApplyFirstLapCameraDirection(IEnumerable<DataSample> samples, ReplayControl replayControl)
        {
            iRacing.Replay.MoveToFrame(raceStartFrameNumber);
            iRacing.Replay.SetSpeed(1);

            iRacing.Replay.Wait();
            Thread.Sleep(1000);

            replayControl.Process(samples.First());

            iRacing.Replay.Wait();
            Thread.Sleep(1000);
        }

        string SaveOverlayData(OverlayData overlayData, List<CapturedVideoFile> files)
        {
            string firstFileName;

            if (files.Count == 0)
                //firstFileName = workingFolder + "/unknown_capture-{0}".F(DateTime.Now.ToString("yyyy-MM-dd-HH-mm-ss"));
                firstFileName = workingFolder + "/unknown_capture-{0}".F(overlayData.overlayDateTime.ToString("yyyy-MM-dd-HH-mm-ss"));
            else
                firstFileName = files.First().FileName;

            var overlayFile = Path.ChangeExtension(firstFileName, ".replayscript");
            Trace.WriteLine("Saving overlay data to {0}".F(overlayFile));

            if (this.introVideo != null)
                files = new[] { new CapturedVideoFile { FileName = this.introVideo, isIntroVideo = true } }
                        .Concat(files).ToList();

            overlayData.VideoFiles = files;
            overlayData.SaveTo(overlayFile);

            return overlayFile;
        }

    }
}
