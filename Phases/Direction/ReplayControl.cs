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
using System.Diagnostics;
using System.Linq;

namespace iRacingReplayDirector.Phases.Direction
{
    public class ReplayControl
    {
        readonly IDirectionRule[] directionRules;
        readonly IVetoRule ruleRandom;
        readonly IDirectionRule randomDirection;
        readonly RuleOvertake ruleOvertake;
        IDirectionRule currentRule;

        public ReplayControl(SessionData sessionData, Incidents incidents, RemovalEdits removalEdits, TrackCameras trackCameras)
            : this(sessionData, incidents, removalEdits, trackCameras, null, null)
        {
        }

        internal ReplayControl(SessionData sessionData, Incidents incidents, RemovalEdits removalEdits,
            TrackCameras trackCameras, OverlayData overlayData, FinishOrder finishOrder)
        {
            var cameras = trackCameras.Where(tc => tc.TrackName == sessionData.WeekendInfo.TrackDisplayName).ToArray();

            TraceInfo.WriteLineIf(cameras.Count() <= 0, "Track Cameras not defined for {0}", sessionData.WeekendInfo.TrackDisplayName);
            Debug.Assert(cameras.Count() > 0, "Track Cameras not defined for {0}".F(sessionData.WeekendInfo.TrackDisplayName));

            foreach (var tc in cameras)
                tc.CameraNumber = (short)sessionData.CameraInfo.Groups.First(g => g.GroupName.ToLower() == tc.CameraName.ToLower()).GroupNum;

            var camera = cameras.First(tc => tc.IsRaceStart);

            var cameraControl = new CameraControl(cameras);
            cameraControl.CameraOnPositon(1, camera.CameraNumber);

            var battleMarker = removalEdits.For(InterestState.Battle);
            var restartMarker = removalEdits.For(InterestState.Restart);

            var ruleLastSectors = new RuleLastLapPeriod(cameraControl, removalEdits, finishOrder);
            var ruleUnlimitedIncident = new RuleIncident(cameraControl, removalEdits, incidents, 999);
            var ruleLimitedIncident = new RuleIncident(cameraControl, removalEdits, incidents, Settings.Default.IgnoreIncidentsBelowPosition);
            var ruleFirstSectors = new RuleFirstLapPeriod(cameraControl, removalEdits);
            var rulePaceLaps = new RulePaceLaps(cameraControl, restartMarker, battleMarker);
            if (overlayData != null)
                ruleOvertake = new RuleOvertake(cameraControl, overlayData.Overtakes, overlayData.RaceEvents);
            var ruleBattle = new RuleBattle(cameraControl, battleMarker, Settings.Default.CameraStickyPeriod,
                Settings.Default.BattleStickyPeriod, Settings.Default.BattleGap, Settings.Default.BattleFactor2,
                detectOvertakes: ruleOvertake == null);
            ruleRandom = new RuleRandomDriver(cameraControl, sessionData, Settings.Default.CameraStickyPeriod);

            var firstLapVetoes = Settings.Default.IgnoreIncidentsDuringRaceStart
                ? new IDirectionRule[0] : new IDirectionRule[] { ruleUnlimitedIncident };
            if (ruleOvertake != null)
                firstLapVetoes = firstLapVetoes.Concat(new[] { ruleOvertake }).ToArray();
            var ruleForFirstSectors = firstLapVetoes.Length == 0 ? ruleFirstSectors : ruleFirstSectors.WithVeto(firstLapVetoes);
            var incidentVeto = ruleLimitedIncident.WithVeto(ruleLastSectors);
            var battleDirection = ruleOvertake == null ? ruleBattle.WithVeto(incidentVeto) : ruleBattle.WithVeto(incidentVeto, ruleOvertake);
            randomDirection = ruleOvertake == null ? ruleRandom.WithVeto(ruleLastSectors) : ruleRandom.WithVeto(ruleLastSectors, ruleOvertake);

            directionRules = new IDirectionRule[] {
                ruleLastSectors,
                ruleForFirstSectors,
                rulePaceLaps.WithVeto(ruleUnlimitedIncident.WithVeto(ruleLastSectors)),
                battleDirection,
                ruleUnlimitedIncident.WithVeto(ruleLastSectors),
                randomDirection
            };

            currentRule = directionRules[0];
        }

        public void Process(DataSample data)
        {
            if (ruleOvertake != null)
                ruleOvertake.BeginFrame();
            if (ActiveRule(currentRule, data))
                return;

            foreach (var rule in directionRules)
                if (ActiveRule(rule, data))
                    return;

            currentRule = ruleOvertake == null ? ruleRandom : randomDirection;
            ruleRandom.Direct(data);
        }

        internal void Process(DataSample data, TimeSpan captureTime)
        {
            Process(data);
            if (ruleOvertake != null)
                ruleOvertake.RecordFrame(data, captureTime);
        }

        internal void FinishOvertakes()
        {
            if (ruleOvertake != null)
                ruleOvertake.Finish();
        }

        bool ActiveRule(IDirectionRule rule, DataSample data)
        {
            if (rule.IsActive(data))
            {
                currentRule = rule;
                rule.Direct(data);
                return true;
            }

            return false;
        }
    }
}
