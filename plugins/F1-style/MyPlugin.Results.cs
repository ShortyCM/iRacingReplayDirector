using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using iRacingDirector.Plugin;
using Result = iRacingSDK.SessionData._SessionInfo._Sessions._ResultsPositions;

namespace iRacingDirector.Plugin.F1Style
{
    public partial class MyPlugin
    {
        public void IntroFlashCard(long duration, long timestamp)
        {
            DrawClassification(true, timestamp);
        }

        public void OutroFlashCard(long duration, long timestamp)
        {
            DrawClassification(false, timestamp);
        }

        private void DrawClassification(bool qualifying, long timestamp)
        {
            ReadSession();
            var results = qualifying ? EventData.QualifyingClassification : EventData.FinalClassification;
            if (results.Length == 0)
                return;

            var rows = qualifying && multiclass
                ? GroupQualifyingResults(results)
                : results.Select(result => (Result: result, Position: (int)result.Position, Leader: results[0]));
            var showClassPosition = !qualifying && multiclass;
            const int classPositionLeft = 331;
            const int classPositionWidth = 58;
            var firstDriverRow = qualifying ? 212 : 233;
            var carNumberLeft = showClassPosition ? 393 : 335;
            var driverNameLeft = carNumberLeft + 59;

            var pageSize = FlashCardPagingCalculator.ResultsDriversPerPage;
            var pageCount = FlashCardPagingCalculator.GetResultsPageCount(results.Length);
            var page = FlashCardPagingCalculator.GetResultsPageNumber(results.Length, timestamp);
            OnCanvas(() =>
            {
                Block(Black, new RectangleF(278, 121, 724, 47));
                Text(EventData.WeekendInfo.TrackDisplayName, Title, Color.White, new RectangleF(294, 121, 690, 47));
                Block(Black, new RectangleF(278, 174, 724, 32));
                Text(qualifying ? "Qualifying Classification" : "Race Classification", Bold, Color.White,
                    new RectangleF(294, 174, 565, 32));
                if (pageCount > 1)
                    Text((page + 1) + " / " + pageCount, Regular, Muted, new RectangleF(866, 174, 119, 32), RightText);

                if (!qualifying)
                {
                    Block(Black, new RectangleF(278, 210, 724, 19));
                    Text("Pos", Small, Color.White, new RectangleF(278, 210, 35, 19), CentreText);
                    if (showClassPosition)
                        Text("Class Pos", Small, Color.White,
                            new RectangleF(classPositionLeft, 210, classPositionWidth, 19), CentreText);
                }

                var entries = rows.Skip(page * pageSize).Take(pageSize).ToArray();
                for (var i = 0; i < entries.Length; i++)
                {
                    var entry = entries[i];
                    var result = entry.Result;
                    var driver = DriverAt(result.CarIdx);
                    var row = new RectangleF(278, firstDriverRow + 32 * i, 724, 27);
                    DriverRow(row, entry.Position, Accent(driver, entry.Position), i % 2 == 0 ? Dark : Grey);
                    if (showClassPosition)
                    {
                        var classPosition = result.ClassPosition + 1;
                        Text(classPosition > 0 ? classPosition.ToString(CultureInfo.InvariantCulture) : "–",
                            Regular, Color.White, new RectangleF(classPositionLeft, row.Y, classPositionWidth, row.Height), CentreText);
                    }
                    Text("#" + driver.CarNumber, Regular, Muted, new RectangleF(carNumberLeft, row.Y, 59, row.Height));
                    Text(driver.UserName, Regular, Color.White,
                        new RectangleF(driverNameLeft, row.Y, 817 - driverNameLeft, row.Height));
                    Text(ClassificationTime(result, entry.Leader, qualifying), Regular, Color.White,
                        new RectangleF(829, row.Y, 157, row.Height), RightText);
                }

                var footerTop = firstDriverRow + entries.Length * 32 - 1;
                Block(Black, new RectangleF(278, footerTop, 724, 30));
                Text(qualifying ? QualifyingFooter() : RaceFooter(results), Regular, Color.White,
                    new RectangleF(294, footerTop, 691, 30));
                DrawSeriesLogo();
                if (qualifying)
                    DrawRadio(Broadcast?.QualifyingRadio, TimeSpan.FromTicks(timestamp).TotalSeconds);
            });
        }

        private IEnumerable<(Result Result, int Position, Result Leader)> GroupQualifyingResults(Result[] results)
        {
            var resultsByClass = results.ToLookup(result => DriverAt(result.CarIdx).CarClassID);
            foreach (var classId in classOrder)
            {
                var entries = resultsByClass[classId].ToArray();
                if (entries.Length == 0)
                    continue;

                var leader = entries.FirstOrDefault(result => result.FastestTime > 0) ?? entries[0];
                for (var i = 0; i < entries.Length; i++)
                    yield return (entries[i], i + 1, leader);
            }
        }

        private string QualifyingFooter()
        {
            var track = EventData.WeekendInfo;
            var location = string.Join(", ", new[] { track.TrackCity, track.TrackCountry }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            return string.Join("   ·   ", new[] { track.TrackLength, location }.Where(value => !string.IsNullOrWhiteSpace(value)));
        }

        private string RaceFooter(Result[] results)
        {
            var fastest = results.Where(result => result.FastestTime > 0)
                .OrderBy(result => result.FastestTime).FirstOrDefault();
            if (fastest == null)
                return "";
            return "Fastest Lap   " + DriverAt(fastest.CarIdx).UserName + "   " + SecondsText(fastest.FastestTime);
        }

        private static string ClassificationTime(Result row, Result leader, bool qualifying)
        {
            if (qualifying)
            {
                if (row.FastestTime <= 0)
                    return "–";
                return row == leader || leader.FastestTime <= 0
                    ? SecondsText(row.FastestTime) : "+" + SecondsText(Math.Max(0, row.FastestTime - leader.FastestTime));
            }

            if (row.ReasonOutId != 0)
                return string.IsNullOrWhiteSpace(row.ReasonOutStr) ? "DNF" : row.ReasonOutStr;
            if (row == leader)
                return row.Time > 0 ? TimeSpan.FromSeconds(row.Time).ToString(@"h\:mm\:ss\.fff", CultureInfo.InvariantCulture) : "–";
            if (leader.LapsComplete > row.LapsComplete)
                return "+" + (leader.LapsComplete - row.LapsComplete) + "L";
            return row.Time >= leader.Time && row.Time > 0 ? "+" + SecondsText(row.Time - leader.Time) : "–";
        }
    }
}
