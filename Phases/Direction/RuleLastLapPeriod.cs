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

using iRacingReplayDirector.Phases.Analysis;
using iRacingReplayDirector.Phases.Capturing;
using iRacingSDK;
using iRacingSDK.Support;
using System;
using System.Linq;

namespace iRacingReplayDirector.Phases.Direction
{
    public class RuleLastLapPeriod : IDirectionRule
    {
        readonly EditMarker editMarker;
        readonly CameraControl cameraControl;
        readonly FinishOrder finishOrder;
        const int FinishHoldFrames = 2 * FinishOrder.FramesPerSecond;

        int lastFinisherCarIdx = -1;
        int? crossedAt;
        int retryCameraAt;
        bool lastLapHasStarted;
        TimeSpan trackLeaderFrom;
        bool startLastLapPeriod = false;

        public RuleLastLapPeriod(CameraControl cameraControl, RemovalEdits removalEdits)
            : this(cameraControl, removalEdits, null)
        {
        }

        internal RuleLastLapPeriod(CameraControl cameraControl, RemovalEdits removalEdits, FinishOrder finishOrder)
        {
            this.editMarker = removalEdits.For(InterestState.LastLap);
            this.cameraControl = cameraControl;
            this.finishOrder = finishOrder ?? new FinishOrder(Enumerable.Empty<FinishCrossing>());
        }

        public bool IsActive(DataSample data)
        {
            if (startLastLapPeriod)
                return true;

            if (!lastLapHasStarted && data.Telemetry.RaceLaps == data.Telemetry.Session.ResultsLapsComplete)
            {
                lastLapHasStarted = true;
                trackLeaderFrom = data.Telemetry.SessionTimeSpan + (data.Telemetry.Session.ResultsAverageLapTime.Seconds() - Settings.Default.FollowLeaderBeforeRaceEndPeriod);
                TraceInfo.WriteLine("{0} On final lap.  Tracking leader from {1}", data.Telemetry.SessionTimeSpan, trackLeaderFrom);
            }

            var isInLastPeriod = lastLapHasStarted && data.Telemetry.SessionTimeSpan > trackLeaderFrom;

            if (isInLastPeriod)
            {
                startLastLapPeriod = true;
                editMarker.Start();
                TraceInfo.WriteLine("{0} Tracking leader on final lap", data.Telemetry.SessionTimeSpan);
            }

            return isInLastPeriod;
        }

        public void Direct(DataSample data)
        {
            var telemetry = data.Telemetry;
            if (telemetry.SessionState == SessionState.CoolDown)
                return;

            finishOrder.ReadFinishes(telemetry);
            var frame = telemetry.ReplayFrameNum;
            var current = lastFinisherCarIdx < 0 || lastFinisherCarIdx >= telemetry.SessionData.DriverInfo.CompetingDrivers.Length
                ? null : telemetry.Cars[lastFinisherCarIdx];
            if (current != null)
            {
                var recorded = finishOrder.ForCar(current.CarIdx);
                if (!crossedAt.HasValue && (finishOrder.HasFinished(current) || (recorded != null && frame >= recorded.ReplayFrame)))
                    crossedAt = frame;

                if (!crossedAt.HasValue && (recorded != null || !current.HasRetired))
                {
                    if (current.HasData && frame >= retryCameraAt &&
                        (telemetry.CamCarIdx != current.CarIdx || telemetry.CamGroupNumber != cameraControl.LastLapCameraNumber))
                        SetFinishCamera(current, frame);
                    return;
                }
            }

            var scheduled = finishOrder.Next(frame, telemetry);
            if (crossedAt.HasValue && frame < crossedAt.Value + FinishHoldFrames &&
                (scheduled == null || scheduled.ReplayFrame > crossedAt.Value + FinishHoldFrames))
                return;

            var next = scheduled == null ? FindUnscheduledFinisher(telemetry) : telemetry.Cars[scheduled.CarIdx];
            if (next == null)
                return;

            lastFinisherCarIdx = next.CarIdx;
            crossedAt = null;
            TraceInfo.WriteLine("{0} Switching finish camera to {1}", telemetry.SessionTimeSpan, next.Details.UserName);
            SetFinishCamera(next, frame);
        }

        Car FindUnscheduledFinisher(Telemetry telemetry)
        {
            var candidates = telemetry.RaceCars.Where(car => car.CarIdx != lastFinisherCarIdx && car.HasData &&
                !finishOrder.HasFinished(car) && !car.HasRetired && finishOrder.ForCar(car.CarIdx) == null);
            if (!telemetry.LeaderHasFinished)
                return candidates.OrderBy(car => car.Position).FirstOrDefault();

            return candidates.Where(car => car.TotalDistance > 0 && car.TrackSurface == TrackLocation.OnTrack)
                .OrderByDescending(car => car.DistancePercentage)
                .ThenBy(car => car.OfficialPostion == 0 ? int.MaxValue : car.OfficialPostion)
                .FirstOrDefault();
        }

        void SetFinishCamera(Car car, int frame)
        {
            cameraControl.CameraOnFinishingDriver(car.Details.CarNumberRaw);
            retryCameraAt = frame + FinishOrder.FramesPerSecond / 2;
        }

        public string Name
        {
            get { return GetType().Name; }
        }
    }
}
