// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GroundSat.App.Controls;
using GroundSat.Core.Sdr;

namespace GroundSat.App;

/// <summary>
/// Immagine del waterfall di un passaggio: frequenza in orizzontale (zero = satellite), tempo dal basso in alto come nella
/// cascata, elevazione a destra.
/// </summary>
internal static class PassImage
{
    private const int Left = 70, Right = 70, Top = 74, Bottom = 58, MinHeight = 520;
    private const double RangeDb = 28;
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private static readonly Typeface Face = new("Bahnschrift, Segoe UI, sans-serif");

    /// <param name="rows">Righe del waterfall, la prima è la più vecchia.</param>
    /// <param name="elevation">Elevazione a un certo istante UTC.</param>
    public static void Save(string path, PassRecord r, float[]?[] rows, int columns, double binHz, double rowS, string station,
                            Func<DateTime, double> elevation)
    {
        int scale = Math.Max(1, (int)Math.Ceiling(MinHeight / (double)rows.Length));
        int w = columns, h = rows.Length * scale;
        using var bmp = Heat(rows, columns);
        var size = new PixelSize(Left + w + Right, Top + h + Bottom);
        using var target = new RenderTargetBitmap(size);
        using (var g = target.CreateDrawingContext())
        {
            g.FillRectangle(new SolidColorBrush(Color.Parse("#0a0d12")), new Rect(0, 0, size.Width, size.Height));
            var plot = new Rect(Left, Top, w, h);
            using (g.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
                g.DrawImage(bmp, new Rect(0, 0, columns, rows.Length), plot);
            var line = new Pen(new SolidColorBrush(Color.Parse("#2a3542")));
            g.DrawRectangle(line, plot);

            double total = rows.Length * rowS;
            // titolo
            Text(g, r.Satellite, 20, Palette.Green, Left, 12, FontWeight.Bold);
            string f = $"{r.NominalHz / 1e6:0.000###} MHz".Replace('.', ',') + (r.Mode.Length > 0 ? " " + r.Mode : "");
            Text(g, f, 15, Palette.Text, Left + w, 16, align: 1);
            Text(g, $"{r.StartUtc:dd/MM/yyyy  HH:mm:ss}–{r.EndUtc:HH:mm:ss} UTC · el. max {r.MaxElDeg:0}° · {station}"
                + (r.HeardS > 0 && r.HeardS < 0.95 * total ? $" · a turno, ascoltati {(int)r.HeardS / 60}:{(int)r.HeardS % 60:00}" : ""), 12, Palette.Dim, Left, 44);
            Text(g, $"NORAD {r.NoradId}", 12, Palette.Dim, Left + w, 44, align: 1);

            // frequenza
            double khz = w * binHz / 1000;
            for (int k = -20; k <= 20; k += 5)
            {
                double x = Left + w / 2.0 + k / khz * w;
                if (x < Left || x > Left + w) continue;
                g.DrawLine(line, new Point(x, Top + h), new Point(x, Top + h + 6));
                Text(g, k == 0 ? "0" : k.ToString("+0;−0", It), 12, Palette.Text, x, Top + h + 9, align: 0.5);
            }
            Text(g, "kHz dalla frequenza del satellite, corretta per il Doppler", 11, Palette.Dim, Left + w / 2.0, Top + h + 30, align: 0.5);

            // tempo ed elevazione
            double step = new double[] { 10, 30, 60, 120, 300, 600, 1800, 3600, 7200 }.FirstOrDefault(s => total / s <= 12, 14400);
            var first = new DateTime((long)Math.Ceiling(r.StartUtc.Ticks / (step * 1e7)) * (long)(step * 1e7), DateTimeKind.Utc);
            for (var t = first; (t - r.StartUtc).TotalSeconds < total; t = t.AddSeconds(step))
            {
                double y = Top + h - (t - r.StartUtc).TotalSeconds / total * h;
                g.DrawLine(line, new Point(Left - 6, y), new Point(Left, y));
                g.DrawLine(line, new Point(Left + w, y), new Point(Left + w + 6, y));
                Text(g, t.ToString(step < 60 ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture), 12, Palette.Text, Left - 10, y - 8, align: 1);
                Text(g, $"{Math.Max(0, elevation(t)):0}°", 12, Palette.Text, Left + w + 10, y - 8);
            }
            Text(g, "UTC", 11, Palette.Dim, Left - 10, Top - 18, align: 1);
            Text(g, "el.", 11, Palette.Dim, Left + w + 10, Top - 18);
            // TCA
            double tca = (r.TcaUtc - r.StartUtc).TotalSeconds;
            if (tca > 0 && tca < total)
            {
                double y = Top + h - tca / total * h;
                var amber = new Pen(new SolidColorBrush(Color.Parse("#ff9a00")), 1.5);
                g.DrawLine(amber, new Point(Left - 6, y), new Point(Left, y));
                g.DrawLine(amber, new Point(Left + w, y), new Point(Left + w + 6, y));
            }
            Text(g, "GroundSat", 11, Palette.Dim, size.Width - 10, size.Height - 20, align: 1);
        }
        target.Save(path);
    }

    private static void Text(DrawingContext g, string s, double size, IBrush brush, double x, double y, FontWeight weight = FontWeight.Normal, double align = 0)
    {
        var t = new FormattedText(s, It, FlowDirection.LeftToRight, new Typeface(Face.FontFamily, FontStyle.Normal, weight), size, brush);
        g.DrawText(t, new Point(Math.Round(x - align * t.Width), y));
    }

    private static WriteableBitmap Heat(float[]?[] rows, int columns)
    {
        double lo = PassWaterfall.NoiseDb(rows) - 0.1 * RangeDb;
        var px = new int[columns];
        var bmp = new WriteableBitmap(new PixelSize(columns, rows.Length), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var fb = bmp.Lock();
        for (int y = 0; y < rows.Length; y++)
        {
            var r = rows[rows.Length - 1 - y];
            for (int c = 0; c < columns; c++)
                px[c] = r is null ? unchecked((int)0xff0a0d12)
                    : unchecked((int)WaterfallView.Palette[(int)Math.Clamp((r[c] - lo) / RangeDb * 255, 0, 255)]);
            Marshal.Copy(px, 0, fb.Address + y * fb.RowBytes, columns);
        }
        return bmp;
    }
}
