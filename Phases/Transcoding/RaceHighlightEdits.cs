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

using iRacingReplayDirector.Phases.Capturing;
using System;
using System.Collections.Generic;
using System.Linq;

namespace iRacingReplayDirector.Phases.Transcoding
{
    internal struct FrameRange
    {
        internal readonly long Start;
        internal readonly long End;

        internal FrameRange(long start, long end)
        {
            Start = start;
            End = end;
        }

        internal long Length { get { return End - Start; } }
    }

    internal static class RaceHighlightEdits
    {
        internal static FrameRange[] Select(IEnumerable<OverlayData.RaceEvent> raceEvents, FrameRange[] available,
            long budget, double frameRate)
        {
            if (available.Length == 0 || budget <= 0)
                return new FrameRange[0];
            if (available.Sum(range => range.Length) <= budget)
                return available;

            var events = raceEvents.Where(entry => entry.EndTime > entry.StartTime)
                .OrderBy(entry => entry.StartTime).ToArray();
            var selected = new List<FrameRange>();
            var bookend = Math.Min((long)Math.Round(30 * frameRate), Math.Max(1, budget / 4));
            var firstLap = events.FirstOrDefault(entry => entry.Interest == InterestState.FirstLap);
            var opening = firstLap == null
                ? new FrameRange(available[0].Start, available[0].Start + bookend)
                : new FrameRange(Math.Max(Frame(firstLap.StartTime, frameRate), Frame(firstLap.EndTime, frameRate) - bookend),
                    Frame(firstLap.EndTime, frameRate));
            Retain(opening, available, selected, ref budget);

            var lastLap = events.FirstOrDefault(entry => entry.Interest == InterestState.LastLap
                && Frame(entry.StartTime, frameRate) < available[available.Length - 1].End);
            var raceEnd = available[available.Length - 1].End;
            var finishStart = lastLap == null ? raceEnd - bookend : Frame(lastLap.StartTime, frameRate);
            if (lastLap != null)
            {
                var expectedFinish = Frame(lastLap.StartTime + Settings.Default.FollowLeaderBeforeRaceEndPeriod.TotalSeconds, frameRate);
                finishStart = Math.Min(raceEnd - bookend, Math.Max(finishStart, expectedFinish - bookend / 2));
            }
            Retain(new FrameRange(finishStart, finishStart + bookend), available, selected, ref budget);

            foreach (var entry in events.Where(IsRaceAction).OrderBy(Priority).ThenBy(entry => entry.Position))
            {
                if (budget == 0)
                    break;
                Retain(new FrameRange(Frame(entry.StartTime, frameRate), Frame(entry.EndTime, frameRate)),
                    available, selected, ref budget);
            }

            if (budget > 0)
                Retain(new FrameRange(available[0].Start, raceEnd), available, selected, ref budget);

            return Merge(selected).ToArray();
        }

        private static long Frame(double seconds, double frameRate)
        {
            return (long)Math.Round(seconds * frameRate);
        }

        private static bool IsRaceAction(OverlayData.RaceEvent entry)
        {
            return entry.Interest == InterestState.Overtake || entry.Interest == InterestState.Incident
                || entry.Interest == InterestState.Restart || entry.Interest == InterestState.Battle;
        }

        private static int Priority(OverlayData.RaceEvent entry)
        {
            if (entry.Interest == InterestState.Overtake || entry.Interest == InterestState.Incident || entry.WithOvertake)
                return 0;
            return entry.Interest == InterestState.Restart ? 1 : 2;
        }

        private static void Retain(FrameRange clip, FrameRange[] available, List<FrameRange> selected, ref long budget)
        {
            var occupied = selected.OrderBy(range => range.Start).ToArray();
            foreach (var source in available)
            {
                var intersection = new FrameRange(Math.Max(clip.Start, source.Start), Math.Min(clip.End, source.End));
                foreach (var range in Unselected(intersection, occupied))
                {
                    if (budget == 0)
                        return;
                    var length = Math.Min(range.Length, budget);
                    selected.Add(new FrameRange(range.Start, range.Start + length));
                    budget -= length;
                }
            }
        }

        private static IEnumerable<FrameRange> Unselected(FrameRange clip, FrameRange[] occupied)
        {
            var cursor = clip.Start;
            if (cursor >= clip.End)
                yield break;

            foreach (var range in occupied)
            {
                if (range.End <= cursor)
                    continue;
                if (range.Start >= clip.End)
                    break;
                if (range.Start > cursor)
                    yield return new FrameRange(cursor, range.Start);
                cursor = range.End;
                if (cursor >= clip.End)
                    yield break;
            }

            if (cursor < clip.End)
                yield return new FrameRange(cursor, clip.End);
        }

        private static IEnumerable<FrameRange> Merge(List<FrameRange> selected)
        {
            var ordered = selected.OrderBy(range => range.Start).ToArray();
            if (ordered.Length == 0)
                yield break;

            var current = ordered[0];
            foreach (var range in ordered.Skip(1))
            {
                if (range.Start <= current.End)
                    current = new FrameRange(current.Start, Math.Max(current.End, range.End));
                else
                {
                    yield return current;
                    current = range;
                }
            }
            yield return current;
        }
    }
}
