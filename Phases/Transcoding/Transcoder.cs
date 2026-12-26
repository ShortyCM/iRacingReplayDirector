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

using iRacingDirector.Plugin;
using iRacingReplayDirector.Phases.Capturing;
using iRacingReplayDirector.Video;
using iRacingSDK.Support;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace iRacingReplayDirector.Phases.Transcoding
{
    internal static class Transcoder
    {
        internal const double FadeSeconds = 1;

        private sealed class Recording
        {
            internal CapturedVideoFile File;
            internal VideoAttributes.VideoDetails Media;
            internal double RaceTime;
            internal double Duration;
        }

        private sealed class Segment
        {
            internal Recording Recording;
            internal double Start;
            internal long Frames;
            internal long TailHoldFrames;
            internal long RaceFrameOffset;
            internal bool FadeIn;
            internal bool FadeOut;
            internal long TotalFrames { get { return Frames + TailHoldFrames; } }
        }

        private sealed class ResultsTiming
        {
            internal long StartFrame;
            internal long Frames;
        }

        internal static string Preview(string fileName, VideoAttributes.VideoDetails details, OutputOptions output, Action<long> progress)
        {
            var recording = new Recording
            {
                File = new CapturedVideoFile { FileName = fileName },
                Media = details
            };
            var destination = Path.ChangeExtension(fileName, ".preview." + output.Container);
            var segments = new[] { MakeSegment(recording, 0, Math.Min(10, recording.Media.Duration), recording.Media.FrameRate, true, false) };
            Encode(segments, recording.Media, destination, output, null, null, null,
                progress == null ? (Action<long, long>)null : (time, duration) => progress(time));
            return destination;
        }

        internal static void Replay(OverlayData data, LeaderBoard overlay, string destination, OutputOptions output,
            bool highlights, double splitGap, Func<bool> isAborted, Action<long, long> progress)
        {
            var recordings = new List<Recording>();
            double raceTime = 0;
            foreach (var file in data.VideoFiles)
            {
                if (isAborted != null && isAborted())
                    throw new OperationCanceledException();
                // Ignore post-roll in both exports, even if the recorder split it into another file.
                if (!file.isIntroVideo && data.RaceVideoEnd.HasValue && raceTime >= data.RaceVideoEnd.Value)
                    break;
                var media = VideoAttributes.TestFor(file.FileName);
                var recording = new Recording
                {
                    File = file,
                    Media = media,
                    Duration = !file.isIntroVideo && data.RaceVideoEnd.HasValue
                        ? Math.Min(media.Duration, data.RaceVideoEnd.Value - raceTime) : media.Duration,
                    RaceTime = file.isIntroVideo ? 0 : raceTime
                };
                recordings.Add(recording);
                if (!file.isIntroVideo)
                    raceTime += recording.Media.Duration + Math.Max(0, splitGap);
            }
            var main = recordings.FirstOrDefault(recording => !recording.File.isIntroVideo);
            if (main == null)
                throw new InvalidOperationException("This replay has no race recording to export.");

            var eventData = new EventData(data.SessionData);
            var qualifyingDuration = recordings.Any(recording => recording.File.isIntroVideo)
                ? FlashCardPagingCalculator.GetQualifyingDuration(eventData.QualifyingClassification.Length).TotalSeconds
                : 0;
            var resultsStart = data.TimeForOutroOverlay;
            var resultsDuration = overlay != null && overlay.DisplaysResults && resultsStart.HasValue
                ? FlashCardPagingCalculator.GetFinalResultsDuration(eventData.FinalClassification.Length).TotalSeconds
                : 0;
            var frameRate = main.Media.FrameRate;
            ResultsTiming results = null;
            var segments = highlights
                ? PlanHighlights(recordings, data, frameRate, qualifyingDuration, resultsStart, resultsDuration, out results)
                : recordings.Select(recording => FullSegment(recording, frameRate, qualifyingDuration)).ToArray();
            if (!highlights)
            {
                var firstRaceSegment = segments.First(segment => !segment.Recording.File.isIntroVideo);
                var lastRaceSegment = segments.Last(segment => !segment.Recording.File.isIntroVideo);
                firstRaceSegment.FadeIn = true;
                lastRaceSegment.FadeOut = true;

                results = ScheduleResults(segments, resultsStart, resultsDuration, frameRate);
            }

            destination = Path.GetFullPath(destination);
            var sources = new HashSet<string>(data.VideoFiles.Select(file => Path.GetFullPath(file.FileName)), StringComparer.OrdinalIgnoreCase);
            while (sources.Contains(destination))
                destination = Path.ChangeExtension(destination, ".full." + output.Container);
            Encode(segments, main.Media, destination, output, overlay, results, isAborted, progress);
        }

        private static Segment[] PlanHighlights(List<Recording> recordings, OverlayData data,
            double frameRate, double qualifyingDuration, double? resultsStart, double resultsDuration, out ResultsTiming results)
        {
            var segments = recordings.Where(recording => recording.File.isIntroVideo)
                .Select(recording => FullSegment(recording, frameRate, qualifyingDuration)).ToList();
            var sources = recordings.Where(recording => !recording.File.isIntroVideo)
                .Select(recording => new
                {
                    Recording = recording,
                    Frames = new FrameRange((long)Math.Round(recording.RaceTime * frameRate),
                        (long)Math.Round((recording.RaceTime + recording.Duration) * frameRate))
                }).ToArray();

            var available = sources.Select(source => source.Frames).Where(range => range.Length > 0).ToArray();
            if (available.Length == 0)
                throw new InvalidOperationException("The highlight edit has no race footage.");

            var finishFrame = FinishStartFrame(data, available, frameRate);
            if (resultsDuration > 0)
                finishFrame = Math.Max(available[0].Start, Math.Min(finishFrame, (long)Math.Floor(resultsStart.Value * frameRate)));

            var finish = sources.Where(source => source.Frames.End > finishFrame && source.Frames.Length > 0)
                .Select(source =>
                {
                    var start = Math.Max(finishFrame, source.Frames.Start);
                    return new Segment { Recording = source.Recording, Start = (start - source.Frames.Start) / frameRate,
                        Frames = source.Frames.End - start };
                }).ToArray();
            finish.Last().FadeOut = true;
            results = ScheduleResults(finish, resultsStart, resultsDuration, frameRate);

            var target = Settings.Default.HighlightVideoTargetDuration;
            var targetFrames = (long)Math.Floor(target.TotalSeconds * frameRate);
            var requiredFrames = segments.Sum(segment => segment.Frames) + finish.Sum(segment => segment.TotalFrames);
            var raceBudget = targetFrames - requiredFrames;
            if (raceBudget < 0)
            {
                var minimum = TimeSpan.FromSeconds(Math.Ceiling(requiredFrames / frameRate));
                throw new InvalidOperationException("The highlight duration is too short for qualifying and the complete race finish. "
                    + "Choose at least " + minimum + ".");
            }

            var beforeFinish = available.Select(range => new FrameRange(range.Start, Math.Min(range.End, finishFrame)))
                .Where(range => range.Length > 0).ToArray();
            var clips = RaceHighlightEdits.Select(data.RaceEvents, beforeFinish, raceBudget, frameRate);
            foreach (var clip in clips)
            {
                foreach (var source in sources)
                {
                    var start = Math.Max(clip.Start, source.Frames.Start);
                    var end = Math.Min(clip.End, source.Frames.End);
                    if (end > start)
                        segments.Add(new Segment { Recording = source.Recording, Start = (start - source.Frames.Start) / frameRate,
                            Frames = end - start, FadeIn = true, FadeOut = end != finishFrame });
                }
            }

            if (results != null)
                results.StartFrame += segments.Sum(segment => segment.Frames);

            var raceFrameOffset = beforeFinish.Sum(range => range.Length) - clips.Sum(clip => clip.Length);
            foreach (var segment in finish)
                segment.RaceFrameOffset = raceFrameOffset;
            segments.AddRange(finish);
            TraceInfo.WriteLine("Highlight duration target {0}, planned output {1}.", target,
                TimeSpan.FromSeconds(segments.Sum(segment => segment.TotalFrames) / frameRate));
            return segments.ToArray();
        }

        private static long FinishStartFrame(OverlayData data, FrameRange[] available, double frameRate)
        {
            var raceEnd = available[available.Length - 1].End;
            var results = data.LeaderBoards.FindIndex(board => board.RacePosition == "Results" || board.LapCounter == "Results");
            var lastLap = data.RaceEvents.FirstOrDefault(entry => entry.Interest == InterestState.LastLap && entry.EndTime > entry.StartTime);
            // The preceding leaderboard sample includes the winner's approach to the line.
            var start = results >= 0 ? data.LeaderBoards[Math.Max(0, results - 1)].StartTime
                : lastLap != null ? lastLap.StartTime : raceEnd / frameRate - 30;
            return Math.Max(available[0].Start, Math.Min(raceEnd - 1, (long)Math.Floor(start * frameRate)));
        }

        private static ResultsTiming ScheduleResults(Segment[] segments, double? resultsStart, double duration, double frameRate)
        {
            if (duration <= 0 || !resultsStart.HasValue)
                return null;

            var results = new ResultsTiming
            {
                StartFrame = FindResultsStartFrame(segments, resultsStart.Value, frameRate),
                Frames = (long)Math.Round(duration * frameRate)
            };
            segments.Last(segment => !segment.Recording.File.isIntroVideo).TailHoldFrames =
                Math.Max(0, results.StartFrame + results.Frames - segments.Sum(segment => segment.Frames));
            return results;
        }

        private static long FindResultsStartFrame(Segment[] segments, double resultsStart, double frameRate)
        {
            long outputFrame = 0;
            foreach (var segment in segments)
            {
                if (!segment.Recording.File.isIntroVideo)
                {
                    var sourceTime = segment.Recording.RaceTime + segment.Start;
                    var firstResultsFrame = Math.Ceiling(Math.Max(0, resultsStart - sourceTime) * frameRate);
                    if (firstResultsFrame < segment.Frames)
                        return outputFrame + (long)firstResultsFrame;
                }

                outputFrame += segment.Frames;
            }

            return outputFrame;
        }

        private static Segment FullSegment(Recording recording, double frameRate, double qualifyingDuration)
        {
            var intro = recording.File.isIntroVideo;
            var duration = intro && qualifyingDuration > 0 ? qualifyingDuration : recording.Duration;
            return MakeSegment(recording, 0, duration, frameRate, intro, intro);
        }

        private static Segment MakeSegment(Recording recording, double start, double end, double frameRate, bool fadeIn, bool fadeOut)
        {
            return new Segment
            {
                Recording = recording,
                Start = start,
                Frames = Math.Max(1, (long)Math.Round((end - start) * frameRate)),
                FadeIn = fadeIn,
                FadeOut = fadeOut
            };
        }

        private static void Encode(Segment[] segments, VideoAttributes.VideoDetails main, string destination, OutputOptions output,
            LeaderBoard overlay, ResultsTiming results, Func<bool> isAborted, Action<long, long> progress)
        {
            var width = (main.FrameSize.Width + 1) & ~1;
            var height = (main.FrameSize.Height + 1) & ~1;
            var size = new Size(width, height);
            var audio = string.IsNullOrEmpty(output.Audio.Encoder) ? null
                : segments.Select(segment => segment.Recording.Media).FirstOrDefault(media => media.HasAudio);
            var arguments = new List<string>();
            var graph = new List<string>();
            var rate = main.RateExpression;
            var frameRate = main.FrameRate;
            var totalTicks = Ticks(segments.Sum(segment => segment.TotalFrames) / frameRate);

            for (var index = 0; index < segments.Length; index++)
                AddSegment(arguments, graph, segments[index], index, rate, frameRate, size, audio);

            var videoLabel = "[v0]";
            var audioLabel = "[a0]";
            if (segments.Length > 1)
            {
                videoLabel = "[joinedv]";
                audioLabel = "[joineda]";
                var labels = string.Concat(Enumerable.Range(0, segments.Length).Select(index => "[v" + index + "]"
                    + (audio == null ? "" : "[a" + index + "]")));
                graph.Add(labels + "concat=n=" + segments.Length + ":v=1:a=" + (audio == null ? "0" : "1")
                    + videoLabel + (audio == null ? "" : audioLabel));
            }
            if (overlay != null)
            {
                arguments.AddRange(new[] { "-f", "rawvideo", "-pixel_format", "bgra", "-video_size",
                    width + "x" + height, "-framerate", rate, "-i", "pipe:0" });
                var format = OverlayFormat(string.IsNullOrEmpty(output.PixelFormat) ? main.PixelFormat : output.PixelFormat);
                graph.Add(videoLabel + "[" + segments.Length + ":v:0]overlay=shortest=1:format=" + format + ":alpha=straight[overlaid]");
                videoLabel = "[overlaid]";
            }
            var videoFilters = VideoFades(segments, frameRate).ToList();
            var colour = output.ColourFilter();
            if (colour.Length != 0)
                videoFilters.Add(colour);
            if (videoFilters.Count != 0)
            {
                graph.Add(videoLabel + string.Join(",", videoFilters) + "[finalv]");
                videoLabel = "[finalv]";
            }

            destination = Path.GetFullPath(destination);
            var temporary = Path.Combine(Path.GetDirectoryName(destination), ".ffmpeg-" + Guid.NewGuid().ToString("N") + "." + output.Container);
            var filterFile = Path.GetTempFileName();
            try
            {
                File.WriteAllText(filterFile, string.Join(";\n", graph), new UTF8Encoding(false));
                arguments.AddRange(new[] { "-/filter_complex", filterFile, "-map", videoLabel });
                if (audio != null)
                    arguments.AddRange(new[] { "-map", audioLabel });
                output.AddEncoderArguments(arguments, audio != null);
                arguments.AddRange(new[] { "-strict", "-2", temporary });

                Action<Stream> writeOverlay = overlay == null ? (Action<Stream>)null
                    : stream => RenderOverlay(stream, size, frameRate, segments, overlay, results, isAborted);
                Ffmpeg.Encode(arguments, writeOverlay, isAborted,
                    progress == null ? (Action<long>)null : ticks => progress(Math.Min(ticks, totalTicks), totalTicks));
                if (File.Exists(destination))
                    File.Replace(temporary, destination, null);
                else
                    File.Move(temporary, destination);
                if (progress != null)
                    progress(totalTicks, totalTicks);
            }
            finally
            {
                File.Delete(filterFile);
                File.Delete(temporary);
            }
        }

        private static void AddSegment(List<string> arguments, List<string> graph, Segment segment, int index,
            string rate, double frameRate, Size size, VideoAttributes.VideoDetails audio)
        {
            var sourceDuration = segment.Frames / frameRate;
            var duration = segment.TotalFrames / frameRate;
            var length = Ffmpeg.Seconds(duration);
            var tag = index.ToString(CultureInfo.InvariantCulture);
            arguments.AddRange(new[] { "-ss", Ffmpeg.Seconds(segment.Start), "-t", Ffmpeg.Seconds(sourceDuration + 1 / frameRate),
                "-i", segment.Recording.File.FileName });

            var video = "[" + tag + ":v:0]fps=" + rate + ":start_time=0"
                + ",scale=" + size.Width + ":" + size.Height + ":force_original_aspect_ratio=decrease"
                + ",pad=" + size.Width + ":" + size.Height + ":(ow-iw)/2:(oh-ih)/2,setsar=1"
                + (segment.TailHoldFrames > 0 ? ",trim=end_frame=" + segment.Frames : "")
                + ",tpad=stop_mode=clone:stop=" + segment.TotalFrames + ",trim=end_frame=" + segment.TotalFrames + ",setpts=PTS-STARTPTS";
            graph.Add(video + "[v" + tag + "]");
            if (audio == null)
                return;

            var sampleRate = audio.AudioSamplesPerSecond > 0 ? audio.AudioSamplesPerSecond : 48000;
            var audioInput = segment.Recording.Media.HasAudio
                ? "[" + tag + ":a:0]aresample=" + sampleRate + ":async=1:first_pts=0,aformat=channel_layouts=" + audio.AudioLayout
                    + (segment.TailHoldFrames > 0 ? ",atrim=duration=" + Ffmpeg.Seconds(sourceDuration) : "") + ",apad=whole_dur=" + length
                : "anullsrc=r=" + sampleRate + ":cl=" + audio.AudioLayout + ":d=" + length;
            graph.Add(audioInput + ",atrim=duration=" + length + ",asetpts=PTS-STARTPTS"
                + Fades(segment, duration, "afade") + "[a" + tag + "]");
        }

        private static string Fades(Segment segment, double duration, string filter)
        {
            var fadeLength = Math.Min(FadeSeconds, duration / 2);
            var length = Ffmpeg.Seconds(fadeLength);
            return (segment.FadeIn ? "," + filter + "=t=in:st=0:d=" + length : "")
                + (segment.FadeOut ? "," + filter + "=t=out:st=" + Ffmpeg.Seconds(duration - fadeLength) + ":d=" + length : "");
        }

        private static IEnumerable<string> VideoFades(IEnumerable<Segment> segments, double frameRate)
        {
            long offset = 0;
            foreach (var segment in segments)
            {
                var start = offset / frameRate;
                offset += segment.TotalFrames;
                var end = offset / frameRate;
                var length = Math.Min(FadeSeconds, (end - start) / 2);

                if (segment.FadeIn)
                    yield return EnabledFade("in", start, length);
                if (segment.FadeOut)
                    yield return EnabledFade("out", end - length, length);
            }
        }

        private static string EnabledFade(string direction, double start, double length)
        {
            return "fade=t=" + direction + ":st=" + Ffmpeg.Seconds(start) + ":d=" + Ffmpeg.Seconds(length)
                + ":enable='gte(t," + Ffmpeg.Seconds(start) + ")*lt(t," + Ffmpeg.Seconds(start + length) + ")'";
        }

        private static string OverlayFormat(string pixelFormat)
        {
            if (pixelFormat.StartsWith("yuv420p10", StringComparison.Ordinal) || pixelFormat.StartsWith("p010", StringComparison.Ordinal))
                return "yuv420p10";
            if (pixelFormat.StartsWith("yuv422p10", StringComparison.Ordinal) || pixelFormat.StartsWith("p210", StringComparison.Ordinal))
                return "yuv422p10";
            if (pixelFormat.StartsWith("yuv444p10", StringComparison.Ordinal))
                return "yuv444p10";
            if (pixelFormat == "yuv420p" || pixelFormat == "yuvj420p" || pixelFormat == "nv12")
                return "yuv420";
            if (pixelFormat == "yuv422p" || pixelFormat == "yuvj422p" || pixelFormat == "nv16")
                return "yuv422";
            if (pixelFormat == "yuv444p" || pixelFormat == "yuvj444p")
                return "yuv444";
            return "auto";
        }

        private static void RenderOverlay(Stream output, Size size, double frameRate, Segment[] segments,
            LeaderBoard renderer, ResultsTiming results, Func<bool> isAborted)
        {
            var rowBytes = checked(size.Width * 4);
            var buffer = new byte[checked(rowBytes * size.Height)];
            var bounds = new Rectangle(Point.Empty, size);
            using (var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb))
            {
                long outputFrame = 0;
                long raceFrame = 0;
                foreach (var segment in segments)
                {
                    var recording = segment.Recording;
                    for (long frame = 0; frame < segment.TotalFrames; frame++, outputFrame++)
                    {
                        if (isAborted != null && isAborted())
                            throw new OperationCanceledException();

                        var timestamp = recording.RaceTime + segment.Start + Math.Min(frame, segment.Frames - 1) / frameRate;
                        using (var graphics = Graphics.FromImage(bitmap))
                        {
                            graphics.Clear(Color.Transparent);
                            if (recording.File.isIntroVideo)
                                renderer.Intro(graphics, Ticks(segment.Frames / frameRate), Ticks(timestamp));
                            else
                                DrawRaceOverlay(renderer, graphics, timestamp, outputFrame, raceFrame++ + segment.RaceFrameOffset, frameRate, results,
                                    frame < segment.Frames);
                        }
                        var pixels = bitmap.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                        try
                        {
                            if (pixels.Stride == rowBytes)
                                Marshal.Copy(pixels.Scan0, buffer, 0, buffer.Length);
                            else
                                for (var row = 0; row < size.Height; row++)
                                    Marshal.Copy(IntPtr.Add(pixels.Scan0, row * pixels.Stride), buffer, row * rowBytes, rowBytes);
                        }
                        finally
                        {
                            bitmap.UnlockBits(pixels);
                        }
                        output.Write(buffer, 0, buffer.Length);
                    }
                }
            }
        }

        private static void DrawRaceOverlay(LeaderBoard renderer, Graphics graphics, double time, long outputFrame,
            long raceFrame, double frameRate, ResultsTiming results, bool hasRaceFootage)
        {
            if (results == null || outputFrame < results.StartFrame)
            {
                renderer.Overlay(graphics, Ticks(time), Ticks(raceFrame / frameRate));
                return;
            }

            // Time the pages in the exported video so a split or missing footage cannot shorten a page.
            var elapsed = outputFrame - results.StartFrame;
            if (elapsed < results.Frames)
                renderer.Outro(graphics, Ticks(results.Frames / frameRate), Ticks(time), Ticks(elapsed / frameRate));
            if (hasRaceFootage)
                renderer.Radio(graphics, Ticks(time));
        }

        private static long Ticks(double seconds)
        {
            return (long)Math.Round(seconds * TimeSpan.TicksPerSecond);
        }
    }
}
