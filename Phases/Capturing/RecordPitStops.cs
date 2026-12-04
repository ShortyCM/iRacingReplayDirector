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

using iRacingSDK;
using iRacingSDK.Support;
using System;

namespace iRacingReplayDirector.Phases.Capturing
{
    public class RecordPitStop
    {
        readonly CommentaryMessages commentaryMessages;

        readonly bool[] canCountStop = new bool[64];
        readonly int?[] lastStopLap = new int?[64];
        readonly int[] stopCounts = new int[64];

        public RecordPitStop(CommentaryMessages commentaryMessages)
        {
            this.commentaryMessages = commentaryMessages;
        }

        public void Process(DataSample data, TimeSpan relativeTime)
        {
            foreach (var car in data.Telemetry.RaceCars)
            {
                var index = car.CarIdx;
                // A car must reach the track before its first pit stop can count.
                if (car.TrackSurface == TrackLocation.OnTrack && !car.Details.IsOnPitRoad)
                    canCountStop[index] = true;

                if (!car.IsInPits || !canCountStop[index])
                    continue;

                canCountStop[index] = false;
                if (lastStopLap[index] == car.Lap)
                    continue;

                lastStopLap[index] = car.Lap;
                stopCounts[index]++;
                var msg = "{0} has pitted".F(car.Details.UserName);
                TraceInfo.WriteLine("{0} {1}", data.Telemetry.SessionTimeSpan, msg);
                commentaryMessages.Add(msg, relativeTime);
            }

            data.Telemetry.CarIdxPitStopCount = (int[])stopCounts.Clone();
        }
    }
}
