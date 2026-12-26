iRacingReplayDirector
=====================

This program converts your iRacing replays into video files complete with leaderboards, fastest laps, and more. You can upload these to YouTube and/or use them however you choose.

Replay Director scans the replay's incident markers, captures a track introduction when the replay includes a usable qualifying segment, and records the race. It then uses FFmpeg to encode the video with race overlays.

Here is an example of a full length video created by Replay Director:
https://youtu.be/L8Kd0OqsEVg

This is a highlight video:
https://youtu.be/a1WaRx0R9KI 

Requirements
============
* Video capture software such as OBS or NVIDIA App.
* Use the same start/stop recording hotkey in your capture software and in **Configure General Settings**. The default is Alt+F9.
* Set your video capture software to only record the iRacing replay window.
* Put `ffmpeg.exe` and `ffprobe.exe` on `PATH` or beside Replay Director.
* Save recordings as MP4, MKV, AVI, MOV, WebM, or MPEG-TS.
* Replays should capture all competitors. Before the session, under the graphics options in iRacing, set the Max Cars box to a number greater than number of competitors.

Output settings
===============

In the **Video Encoding** tab, open **Output settings** to choose the container
and select video and audio encoders from the installed FFmpeg build. Set a bitrate
or choose CRF, CQ, QP, or VBR quality when the encoder supports it. You can also
set encoder-specific options such as the x264 or x265 preset, adjust pixel format,
colour matrix and range, and choose the audio sample rate and channel count. The
default is Matroska (.mkv) with x265 at CRF 17 using the medium preset and
AAC at 224 kb/s.

Choose a container that supports both encoders. Hardware encoders also need
compatible hardware and drivers.

F1-style overlay
================

Select **F1-style** under **Configure General Settings → Overlay**. The overlay
uses a left leaderboard with up to 20 drivers and a two- or three-driver gap
bar at the bottom based on the camera car. The Fastest Lap card shows a class's
record holder and time for 10 seconds. Other classes' records wait in order,
with the latest record shown for each waiting class. The overlay also shows
pit entry and exit, and TeamRadio when the replay supplies a transmitting
driver. Qualifying and final results have their own cards.

The leaderboard cycles through the remaining drivers every 10 seconds after
pinning the leaders. Single-class races pin the top 10 and page through the rest
in rows 11–20. In multiclass races, the leaderboard shows class positions. It
divides its 20 rows as evenly as possible using the replay's entry list.
Each class receives at most one row per pass, in class order, until the board
is full or every entrant has a row. Each class pins its top three and pages
through the remaining drivers in its section. The last page fills the rotating
rows and ends with the last-place driver, overlapping the previous page when
needed. Class order follows the lowest car index in each class. IMSA Vintage
(series 285) uses GTP, then GTO. IMSA Fixed (series 539) uses GTP, LMP2, then GT3.

Qualifying shows 10 drivers per page for 10 seconds. A final page with up to
five drivers gets 5 seconds when it follows another page.
Final race results also show 10 drivers per page for 10 seconds, with 5 seconds
for a last page of up to five drivers.

Use **F1-style class labels** to supply display names for class IDs. Enter
comma-separated assignments such as `2523=LMP2,4011=GT3`. New captures
save the timing and event history used by these panels. Captures made before
F1-style need a fresh recording to add gaps and speeds.

### iRacing track map

1. Press **Alt+K** to open iRacing's editor. In **Widget Options**, find
   **Track Map** and pin it.
2. In **Anchoring & Positioning**, move the map flush to the top-right corner.
   At 1920×1080, a map no larger than 400×400 pixels clears all F1-style
   overlays. The default 360×360 size is a good fit.
3. From the full UI, press **Space** once to hide the rest of the UI and keep
   the pinned map visible. With widgets pinned, **Space** cycles through all UI
   items, pinned widgets only, and no UI items.

In multiclass races, the built-in track map's marker colours differ from the
telemetry's CarClassColor values. The iRacing SDK does not expose the track
map's marker palette.

Building
========

Build `iRacingReplayDirectorApps.sln` for x64 in Visual Studio 2026 with the .NET Framework
4.7.2 targeting pack. The solution builds the SDK from a sibling checkout of the
[iRacingSDK.Net fork](https://github.com/ShortyCM/iRacingSDK.Net) at
`../iRacingSDK.Net/iRacingSDK.csproj`.

First-time setup
================

1. Start your capture software and open an iRacing replay.
2. On the **Race Capture** tab, open **Verify Video Capture**. Select the folder where your capture software writes recordings, then click **Verify Video Capture** in the dialog to record a sample.
3. On the **Video Encoding** tab, open **Verify Video Conversion**. Select the sample recording and click **Verify Conversion**. The test writes a preview of up to 10 seconds beside the sample using the selected output settings.

Creating a video
================

1. Open the replay in iRacing, hide iRacing's replay overlay with the space bar, and start your capture software.
2. In Replay Director, use **Configure Track Cameras** to set the camera percentages for a track you haven't configured yet.
3. Click **Begin Capture**. Replay Director locates the race start, scans incident markers, and records the race at normal playback speed. For a shorter test run, select **Short Test Only** before starting.

Select **Scan Full Race for Overtakes** to scan the whole race at 16× after the
incident scan. Replay Director tracks passes between cars in the same class
and gives the pass for the highest class position priority when shots overlap.
An incident and the five seconds after it take precedence. The replay script
saves the detected passes for reference, and the highlights include the passes
shown by the director.
4. **Encode Video After Capture** is checked by default. To encode manually, select the capture's `.replayscript` file on the **Video Encoding** tab and click **Transcode Video**.
5. Encoding produces full-race and highlight videos by default. Select **Highlight Video Only** to export just the highlights. Set the highlight target length in **Configure General Settings**.

Troubleshooting
===============

The highlight duration includes qualifying and final results. For a shorter
edit, Replay Director trims the race footage and keeps each results page at
its full duration. If the recording is shorter than the target, the edit uses
the available footage.

History
==============
iRacingReplayDirector is the successor to iRacingReplayOverlay.NET, developed by Vipoo. Merlin Cooper continued development in the `MerlinCooper/iRacingReplayDirector` fork, which this fork builds on.
