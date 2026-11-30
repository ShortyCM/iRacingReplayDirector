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

using iRacingSDK.Support;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace iRacingReplayDirector
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += Application_ThreadException;
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;


            //if( AwsKeys.HaveKeys)
            //    using (var awsLogListener = new AwsLogListener())
            //    {
            //        Trace.Listeners.Add(awsLogListener);
            //        TraceInfo.WriteLine("Application Start");
            //        Application.Run(new Main());
            //        TraceInfo.WriteLine("Application End");
            //    }
            //else
            //    Application.Run(new Main());

            using (var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                Application.Run(new Main { Icon = icon });
        }

        static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            var ex = e.ExceptionObject as Exception;
            if (ex != null)
            {
                TraceError.WriteLine(ex.Message);
                TraceError.WriteLine(ex.StackTrace);
            }
            else
            {
                Trace.WriteLine("An unknown error occured. {0}, {1}".F(e.ExceptionObject.GetType().Name, e.ExceptionObject.ToString()));
            }
        }

        static void Application_ThreadException(object sender, System.Threading.ThreadExceptionEventArgs e)
        {
            MessageBox.Show("An error occured.  Details have been logged.\n\n{0}".F(e.Exception.Message), "Error");
            TraceError.WriteLine(e.Exception.Message);
            TraceError.WriteLine(e.Exception.StackTrace);
        }
    }
}
