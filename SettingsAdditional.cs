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

using System.Configuration;

namespace iRacingReplayDirector
{
    [SettingsProvider(typeof(IracingReplayDirectorProvider))]
    public partial class Settings
    {
        [UserScopedSetting, DefaultSettingValue("False")]
        public bool bShutdownPCAfterEncoding
        {
            get { return (bool)this["bShutdownPCAfterEncoding"]; }
            set { this["bShutdownPCAfterEncoding"] = value; }
        }

        [UserScopedSetting, DefaultSettingValue("False")]
        public bool bCloseiRacingAfterRecording
        {
            get { return (bool)this["bCloseiRacingAfterRecording"]; }
            set { this["bCloseiRacingAfterRecording"] = value; }
        }

        [UserScopedSetting, DefaultSettingValue("True")]
        public bool bEncodeVideoAfterCapture
        {
            get { return (bool)this["bEncodeVideoAfterCapture"]; }
            set { this["bEncodeVideoAfterCapture"] = value; }
        }

        [UserScopedSetting, DefaultSettingValue("False")]
        public bool bShortTestOnly
        {
            get { return (bool)this["bShortTestOnly"]; }
            set { this["bShortTestOnly"] = value; }
        }

        [UserScopedSetting, DefaultSettingValue("False")]
        public bool bScanOvertakes
        {
            get { return (bool)this["bScanOvertakes"]; }
            set { this["bScanOvertakes"] = value; }
        }

        [UserScopedSetting, DefaultSettingValue("False")]
        public bool bHighLightVideoOnly
        {
            get { return (bool)this["bHighLightVideoOnly"]; }
            set { this["bHighLightVideoOnly"] = value; }
        }

        [System.Configuration.UserScopedSetting, System.Configuration.DefaultSettingValue("")]
        public string FfmpegOutputOptions
        {
            get { return (string)this["FfmpegOutputOptions"]; }
            set { this["FfmpegOutputOptions"] = value; }
        }

        [System.Configuration.UserScopedSetting, System.Configuration.DefaultSettingValue("")]
        public string F1StyleClassLabels
        {
            get { return (string)this["F1StyleClassLabels"]; }
            set { this["F1StyleClassLabels"] = value; }
        }

        [System.Configuration.UserScopedSetting, System.Configuration.DefaultSettingValue("")]
        public System.Drawing.Point? MainWindowPosition
        {
            get { return (System.Drawing.Point?)this["MainWindowPosition"]; }
            set { this["MainWindowPosition"] = value; }
        }

        [System.Configuration.UserScopedSetting, System.Configuration.DefaultSettingValue("")]
        public string WindowPositions
        {
            get { return (string)this["WindowPositions"]; }
            set { this["WindowPositions"] = value; }
        }

        public readonly int TimingFactorForShortTest = 6;

        static double appliedTimingFactor = 1.0;
        public static double AppliedTimingFactor
        {
            get
            {
                return appliedTimingFactor;
            }
            set
            {
                appliedTimingFactor = value;
            }
        }
    }
}
