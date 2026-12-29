// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GroundSat.App.Controls;

/// <summary>
/// Rumore nel tempo, in dB rispetto allo zero: adesso è a destra. Linea chiara lo zero, tratteggiata rossa il massimo.
/// La scala si adatta da sola, mai più stretta di 0,2 dB: sotto si vedrebbe solo il rumore della misura.
/// </summary>
public sealed class NoiseView : Control
{
    private const double Left = 44, AxisH = 18, TopPad = 6, RightPad = 8, MinSpanDb = 0.2;

    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8796a5"));
    private static readonly IBrush PlotBg = new SolidColorBrush(Color.Parse("#05070a"));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.Parse("#1d2932")), 1);
    private static readonly IPen ZeroPen = new Pen(new SolidColorBrush(Color.Parse("#8796a5")), 1);
    private static readonly IPen MaxPen = new Pen(new SolidColorBrush(Color.Parse("#ff3b4e")), 1, new DashStyle([5, 4], 0));
    private static readonly IPen CurvePen = new Pen(new SolidColorBrush(Color.Parse("#39ff14")), 1.5, lineJoin: PenLineJoin.Round);
    private static readonly Typeface Face = new("Bahnschrift, Segoe UI, sans-serif");
    private static readonly double[] Steps = [0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 20];

    private (double T, double Db)[] _pts = [];
    private double _now, _span = 90, _zero, _max = double.NaN;

    public NoiseView() => ClipToBounds = true;

    public void SetData(IReadOnlyList<(double T, double Db)> points, double now, double spanS, double zeroDb, double maxDb)
    {
        _pts = points.Where(p => p.T >= now - spanS).ToArray();
        (_now, _span, _zero, _max) = (now, spanS, zeroDb, maxDb - zeroDb);
        InvalidateVisual();
    }

    public void Clear()
    {
        _pts = [];
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 120 || h < 60) return;
        var plot = new Rect(Left, TopPad, w - Left - RightPad, h - TopPad - AxisH);
        ctx.FillRectangle(PlotBg, plot);

        double lo = 0, hi = 0;
        if (_pts.Length > 0)
        {
            lo = Math.Min(0, _pts.Min(p => p.Db) - _zero);
            hi = Math.Max(0, _pts.Max(p => p.Db) - _zero);
        }
        double range = Math.Max(MinSpanDb, (hi - lo) * 1.15), mid = (hi + lo) / 2;
        (lo, hi) = (mid - range / 2, mid + range / 2);
        double X(double t) => plot.Right - (_now - t) / _span * plot.Width;
        double Y(double db) => plot.Bottom - (db - lo) / range * plot.Height;

        double step = Steps.FirstOrDefault(s => range / s * 18 <= plot.Height, Steps[^1]);
        string format = step < 0.1 ? "+0.00;−0.00;0" : step < 1 ? "+0.0;−0.0;0" : "+0;−0;0";
        for (int k = (int)Math.Ceiling(lo / step); k * step <= hi; k++)
        {
            double y = Math.Round(Y(k * step)) + 0.5;
            ctx.DrawLine(k == 0 ? ZeroPen : GridPen, new Point(plot.X, y), new Point(plot.Right, y));
            var ft = Ft((k * step).ToString(format, It));
            ctx.DrawText(ft, new Point(plot.X - ft.Width - 6, y - ft.Height / 2));
        }
        double dt = _span / 6;
        for (int k = 0; k <= 6; k++)
        {
            double x = Math.Round(plot.Right - k * dt / _span * plot.Width) - 0.5;
            ctx.DrawLine(GridPen, new Point(x, plot.Y), new Point(x, plot.Bottom));
            var ft = Ft(k == 0 ? "ora" : $"−{(dt * k).ToString("0", It)} s");
            ctx.DrawText(ft, new Point(Math.Clamp(x - ft.Width / 2, plot.X, plot.Right - ft.Width), plot.Bottom + 3));
        }
        if (_pts.Length < 2) return;

        using (ctx.PushClip(plot))
        {
            if (double.IsFinite(_max)) ctx.DrawLine(MaxPen, new Point(plot.X, Y(_max)), new Point(plot.Right, Y(_max)));
            // non più di un punto per pixel
            int every = Math.Max(1, (int)(_pts.Length / plot.Width));
            var g = new StreamGeometry();
            using (var gc = g.Open())
            {
                gc.BeginFigure(new Point(X(_pts[0].T), Y(_pts[0].Db - _zero)), false);
                for (int i = every; i < _pts.Length; i += every) gc.LineTo(new Point(X(_pts[i].T), Y(_pts[i].Db - _zero)));
                gc.LineTo(new Point(X(_pts[^1].T), Y(_pts[^1].Db - _zero)));
                gc.EndFigure(false);
            }
            ctx.DrawGeometry(null, CurvePen, g);
        }
    }

    private static FormattedText Ft(string t) => new(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, Dim);
}
