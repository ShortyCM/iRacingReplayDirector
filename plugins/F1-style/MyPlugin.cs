using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using iRacingDirector.Plugin;
using SessionDriver = iRacingSDK.SessionData._DriverInfo._Drivers;

namespace iRacingDirector.Plugin.F1Style
{
    public partial class MyPlugin
    {
        public Graphics Graphics;
        public EventData EventData;
        public LeaderBoard LeaderBoard;
        public Driver CamDriver;
        public FastLap FastLap;
        public Driver FastestLapHolder;
        public BroadcastData Broadcast;
        public string ClassLabels;

        private static readonly Dictionary<long, (long Id, string Label)[]> SeriesClasses =
            new Dictionary<long, (long Id, string Label)[]>
            {
                { 285, new (long, string)[] { (84, "GTP"), (83, "GTO") } },
                { 539, new (long, string)[] { (4029, "GTP"), (2523, "LMP2"), (4011, "GT3") } }
            };

        private static readonly Color Black = Color.FromArgb(242, 8, 8, 8);
        private static readonly Color Dark = Color.FromArgb(238, 26, 26, 26);
        private static readonly Color Grey = Color.FromArgb(238, 49, 49, 49);
        private static readonly Color PositionGrey = Color.FromArgb(126, 126, 126);
        private static readonly Color Muted = Color.FromArgb(208, 208, 208);
        private static readonly Color[] Accents =
        {
            Color.FromArgb(62, 216, 204), Color.FromArgb(217, 30, 35), Color.FromArgb(51, 58, 202),
            Color.FromArgb(255, 87, 45), Color.FromArgb(250, 210, 19)
        };
        // Class IDs in marker palette order, independent of leaderboard order.
        // The SDK does not expose the built-in track map's marker colours.
        private static readonly Dictionary<long, long[]> TrackMapClasses = new Dictionary<long, long[]>
        {
            { 285, new long[] { 83, 84 } },               // GTO, GTP
            { 539, new long[] { 4029, 2523, 4011 } },    // GTP, LMP2, GT3
            { 112, new long[] { 4108, 4012, 4015, 74 } } // M2, GR86, Clio, MX-5
        };
        private static readonly Color[] TrackMapPalette =
        {
            Color.FromArgb(0xFF, 0xCD, 0x00), Color.FromArgb(0x01, 0x59, 0xD0),
            Color.FromArgb(0xB6, 0x1F, 0x19), Color.FromArgb(0x33, 0xD7, 0xD7),
            Color.FromArgb(0xFF, 0x82, 0xBF)
        };
        private static readonly Font Small = new Font("Arial", 11, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font Regular = new Font("Arial", 15, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font Bold = new Font("Arial", 15, FontStyle.Bold, GraphicsUnit.Pixel);
        private static readonly Font Title = new Font("Arial", 30, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly StringFormat LeftText = TextFormat(StringAlignment.Near);
        private static readonly StringFormat CentreText = TextFormat(StringAlignment.Center);
        private static readonly StringFormat RightText = TextFormat(StringAlignment.Far);
        private static readonly Bitmap FastestLapBadge = LoadFastestLapBadge();
        private static readonly Bitmap FastestLapStopwatch = FastestLapBadge.Clone(
            new Rectangle(0, 0, FastestLapBadge.Height, FastestLapBadge.Height), PixelFormat.Format32bppArgb);
        private static readonly ImageAttributes ArtworkEdges = CreateArtworkEdges();

        private EventData currentEvent;
        private Dictionary<long, SessionDriver> drivers;
        private Dictionary<long, ClassStyle> styles;
        private long[] classOrder;
        private int[] classRowCounts;
        private Bitmap seriesLogo;
        private bool multiclass;

        private sealed class ClassStyle
        {
            public string Label;
            public Color Colour;
        }

        private void ReadSession()
        {
            if (ReferenceEquals(currentEvent, EventData) && drivers != null)
                return;

            currentEvent = EventData;
            seriesLogo?.Dispose();
            var seriesId = EventData.WeekendInfo.SeriesID;
            seriesLogo = LoadSeriesLogo(seriesId);
            (long Id, string Label)[] seriesClasses;
            if (!SeriesClasses.TryGetValue(seriesId, out seriesClasses))
                seriesClasses = Array.Empty<(long, string)>();

            var entries = EventData.CompetingDrivers.Where(d => !d.IsPaceCar && d.IsSpectator == 0);
            drivers = entries.GroupBy(d => d.CarIdx).ToDictionary(d => d.Key, d => d.First());
            var groups = drivers.Values.GroupBy(d => d.CarClassID).ToArray();
            var orderedClasses = groups.OrderBy(group =>
                {
                    var index = Array.FindIndex(seriesClasses, entry => entry.Id == group.Key);
                    return index >= 0 ? index : int.MaxValue;
                })
                .ThenBy(group => group.Min(driver => driver.CarIdx)).ToArray();
            classOrder = orderedClasses.Select(group => group.Key).ToArray();
            classRowCounts = AllocateClassRows(orderedClasses.Select(group => group.Count()).ToArray());
            multiclass = groups.Length > 1 || EventData.WeekendInfo.NumCarClasses > 1;
            var overrides = new Dictionary<long, string>();
            foreach (var item in (ClassLabels ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = item.Split(new[] { '=' }, 2);
                long id;
                if (parts.Length == 2 && long.TryParse(parts[0], out id) && !string.IsNullOrWhiteSpace(parts[1]))
                    overrides[id] = parts[1].Trim();
            }

            var markerColours = GetTrackMapColours(seriesId, classOrder);
            styles = new Dictionary<long, ClassStyle>();
            for (var classIndex = 0; classIndex < orderedClasses.Length; classIndex++)
            {
                var group = orderedClasses[classIndex];
                var name = seriesClasses.FirstOrDefault(entry => entry.Id == group.Key).Label
                    ?? group.Select(d => d.CarClassShortName).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                // These car-model labels come from the supplied Kamel GT iRTVO setup.
                if (name == null && group.All(d => d.CarID == 76))
                    name = "GTO";
                if (name == null && group.All(d => d.CarID == 77))
                    name = "GTP";

                string label;
                styles[group.Key] = new ClassStyle
                {
                    Label = overrides.TryGetValue(group.Key, out label) ? label :
                        name ?? group.Key.ToString(CultureInfo.InvariantCulture),
                    Colour = markerColours[group.Key]
                };
            }
            ResetClassRecords();
        }

        private static Dictionary<long, Color> GetTrackMapColours(long seriesId, long[] classIds)
        {
            var colours = new Dictionary<long, Color>();
            long[] knownClasses;
            if (TrackMapClasses.TryGetValue(seriesId, out knownClasses))
                for (var i = 0; i < knownClasses.Length; i++)
                    if (classIds.Contains(knownClasses[i]))
                        colours[knownClasses[i]] = TrackMapPalette[i];

            // Unmapped classes take unused colours in display order.
            var available = new Queue<Color>(TrackMapPalette.Except(colours.Values));
            foreach (var id in classIds)
                if (!colours.ContainsKey(id))
                    colours[id] = available.Count > 0 ? available.Dequeue() : Accents[colours.Count % Accents.Length];

            return colours;
        }

        private SessionDriver DriverAt(long carIdx)
        {
            SessionDriver driver;
            return drivers.TryGetValue(carIdx, out driver) ? driver : null;
        }

        private string ClassLabel(SessionDriver driver)
        {
            ClassStyle style;
            return driver != null && styles.TryGetValue(driver.CarClassID, out style) ? style.Label : "";
        }

        private Color ClassColour(SessionDriver driver)
        {
            ClassStyle style;
            return multiclass && driver != null && styles.TryGetValue(driver.CarClassID, out style)
                ? style.Colour : Color.Empty;
        }

        private Color Accent(SessionDriver driver, int position)
        {
            var colour = ClassColour(driver);
            return colour.IsEmpty ? Accents[Math.Max(0, position - 1) % Accents.Length] : colour;
        }

        private void OnCanvas(Action draw)
        {
            var bounds = Graphics.VisibleClipBounds;
            var scale = Math.Min(bounds.Width / 1280f, bounds.Height / 720f);
            if (scale <= 0)
                return;

            var state = Graphics.Save();
            try
            {
                Graphics.TranslateTransform(bounds.Left + (bounds.Width - 1280 * scale) / 2,
                    bounds.Top + (bounds.Height - 720 * scale) / 2);
                Graphics.ScaleTransform(scale, scale);
                Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                Graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                draw();
            }
            finally
            {
                Graphics.Restore(state);
            }
        }

        private static Bitmap LoadSeriesLogo(long seriesId)
        {
            var resource = "iRacingDirector.Plugin.F1Style.Logos.SeriesID-" +
                seriesId.ToString(CultureInfo.InvariantCulture) + ".png";
            using (var stream = typeof(MyPlugin).Assembly.GetManifestResourceStream(resource))
            {
                if (stream == null)
                    return null;

                using (var image = new Bitmap(stream))
                    return image.Clone(new Rectangle(0, 0, image.Width, image.Height), PixelFormat.Format32bppArgb);
            }
        }

        private void DrawSeriesLogo()
        {
            if (seriesLogo == null)
                return;

            const int left = 56, width = 110, height = 52;
            var scale = Math.Min((double)width / seriesLogo.Width, (double)height / seriesLogo.Height);
            var logoWidth = (int)Math.Round(seriesLogo.Width * scale);
            var logoHeight = (int)Math.Round(seriesLogo.Height * scale);
            var top = GapBarTop + (GapBarHeight - logoHeight) / 2f;
            var state = Graphics.Save();
            Graphics.TranslateTransform(left + (width - logoWidth) / 2, top);
            DrawArtwork(seriesLogo, new Rectangle(0, 0, logoWidth, logoHeight));
            Graphics.Restore(state);
        }

        private static Bitmap LoadFastestLapBadge()
        {
            using (var stream = typeof(MyPlugin).Assembly.GetManifestResourceStream("iRacingDirector.Plugin.F1Style.FastestLap.png"))
            using (var image = new Bitmap(stream))
                return image.Clone(new Rectangle(190, 494, 732, 143), PixelFormat.Format32bppArgb);
        }

        private static ImageAttributes CreateArtworkEdges()
        {
            var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            return attributes;
        }

        private void DrawArtwork(Bitmap image, Rectangle destination)
        {
            Graphics.DrawImage(image, destination, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, ArtworkEdges);
        }

        private static StringFormat TextFormat(StringAlignment alignment)
        {
            return new StringFormat
            {
                Alignment = alignment,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap,
                Trimming = StringTrimming.EllipsisCharacter
            };
        }

        private void Text(string value, Font font, Color colour, RectangleF area, StringFormat format = null)
        {
            if (string.IsNullOrEmpty(value) || area.Width <= 0)
                return;
            using (var brush = new SolidBrush(colour))
                Graphics.DrawString(value, font, brush, area, format ?? LeftText);
        }

        private void Block(Color colour, RectangleF area)
        {
            var smoothing = Graphics.SmoothingMode;
            Graphics.SmoothingMode = SmoothingMode.None;
            try
            {
                using (var brush = new SolidBrush(colour))
                    Graphics.FillRectangle(brush, area);
            }
            finally
            {
                Graphics.SmoothingMode = smoothing;
            }
        }

        private void Stripe(RectangleF area, Color colour, int width)
        {
            const int slope = 13;
            var edge = area.Left + width;
            using (var brush = new SolidBrush(PositionGrey))
                Graphics.FillPolygon(brush, new[] { new PointF(area.Left, area.Top), new PointF(edge, area.Top),
                    new PointF(edge - slope, area.Bottom), new PointF(area.Left, area.Bottom) });
            using (var brush = new SolidBrush(colour))
                Graphics.FillPolygon(brush, new[] { new PointF(edge, area.Top), new PointF(edge + 5, area.Top),
                    new PointF(edge - slope + 5, area.Bottom), new PointF(edge - slope, area.Bottom) });
        }

        private void DriverRow(RectangleF area, int position, Color colour, Color background, int stripeWidth = 47)
        {
            Block(background, area);
            Stripe(area, colour, stripeWidth);
            var positionArea = new RectangleF(area.X, area.Y, stripeWidth - 12, area.Height);
            Text(position > 0 ? position.ToString(CultureInfo.InvariantCulture) : "–", Bold, Color.White,
                positionArea, CentreText);
        }

        private static int LatestAt<T>(IList<T> items, double seconds, Func<T, double> startTime)
        {
            var lo = 0;
            var hi = items.Count;
            while (lo < hi)
            {
                var mid = lo + (hi - lo) / 2;
                if (startTime(items[mid]) <= seconds)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            return lo - 1;
        }

        private static string SecondsText(double seconds)
        {
            return seconds >= 60
                ? TimeSpan.FromSeconds(seconds).ToString(@"m\:ss\.fff", CultureInfo.InvariantCulture)
                : seconds.ToString("0.000", CultureInfo.InvariantCulture);
        }

        private static string ShortName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "";
            var separator = name.LastIndexOf(' ');
            return separator > 0 ? name[0] + ". " + name.Substring(separator + 1) : name;
        }
    }
}
