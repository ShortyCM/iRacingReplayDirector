using iRacingReplayDirector.Phases.Analysis;
using iRacingReplayDirector.Phases.Capturing;
using iRacingSDK;
using iRacingSDK.Support;
using System;
using System.Collections.Generic;
using System.Linq;

namespace iRacingReplayDirector.Phases.Direction
{
    internal sealed class RuleOvertake : IDirectionRule
    {
        private readonly CameraControl cameras;
        private readonly Overtake[] passes;
        private readonly List<OverlayData.RaceEvent> highlights;
        private Overtake target;
        private Overtake selected;
        private Overtake recording;
        private int previousFrame = -1;
        private int lap;
        private bool showedPass;
        private double start;
        private double end;

        internal RuleOvertake(CameraControl cameras, IEnumerable<Overtake> passes, List<OverlayData.RaceEvent> highlights)
        {
            this.cameras = cameras;
            this.passes = passes.OrderBy(pass => pass.ClassPosition).ThenBy(pass => pass.ReplayFrame).ToArray();
            this.highlights = highlights;
        }

        public string Name { get { return GetType().Name; } }

        internal void BeginFrame()
        {
            selected = null;
        }

        public bool IsActive(DataSample data)
        {
            var telemetry = data.Telemetry;
            if ((telemetry.SessionState != SessionState.Racing && telemetry.SessionState != SessionState.Checkered)
                || telemetry.UnderPaceCar)
                return false;

            var time = telemetry.SessionTime;
            target = passes.FirstOrDefault(pass => time >= pass.StartSessionTime && time < pass.EndSessionTime);
            return target != null;
        }

        public void Direct(DataSample data)
        {
            selected = target;
            if (selected == recording)
                return;

            var driver = data.Telemetry.Cars[target.PassingCarIdx].Details;
            var camera = cameras.FindACamera(new[] { CameraAngle.LookingAtCar });
            cameras.CameraOnDriver(driver.CarNumberRaw, camera.CameraNumber);
            TraceInfo.WriteLine("{0} Showing {1} overtaking for class position {2}",
                data.Telemetry.SessionTimeSpan, driver.UserName, target.ClassPosition);
        }

        internal void RecordFrame(DataSample data, TimeSpan captureTime)
        {
            end = captureTime.TotalSeconds;
            if (selected != recording)
            {
                Finish();
                recording = selected;
                start = end;
            }

            var frame = data.Telemetry.ReplayFrameNum;
            if (recording != null && previousFrame >= 0 && previousFrame < recording.ReplayFrame && frame >= recording.ReplayFrame)
            {
                showedPass = true;
                lap = data.Telemetry.Lap;
            }
            previousFrame = frame;
        }

        internal void Finish()
        {
            if (showedPass && end > start)
            {
                highlights.Add(new OverlayData.RaceEvent
                {
                    Interest = InterestState.Overtake,
                    WithOvertake = true,
                    Position = recording.ClassPosition,
                    RaceLapNumber = lap,
                    StartTime = start,
                    EndTime = end
                });
            }
            showedPass = false;
        }
    }
}
