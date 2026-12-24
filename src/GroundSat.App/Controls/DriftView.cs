// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GroundSat.Core.Tracking;

namespace GroundSat.App.Controls;

/// <summary>
/// Curva Doppler di un passaggio, disposta come una cascata: frequenza in orizzontale con la nominale al
/// centro (linea tratteggiata), minuti dall'AOS in verticale, dall'alto in basso. Pallino verde all'AOS,
/// rosso al LOS, punti rossi le frequenze misurate con l'SDR e pallino rosso al TCA misurato, con ora e frequenza; durante il passaggio un pallino bianco segna il punto attuale.
/// </summary>
public sealed class DriftView : Control
{
    private const double ScaleW = 30;  // minuti a sinistra
    private const double RightPad = 30; // come a sinistra: la nominale cade al centro del riquadro
    private const double TopH = 18;    // frequenza nominale
    private const double AxisH = 18;   // scostamento in kHz
    private const double Pad = 8;      // aria sopra l'AOS e sotto il LOS

    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8796a5"));
    private static readonly IBrush Text = new SolidColorBrush(Color.Parse("#e8e8e8"));
    private static readonly IBrush Green = new SolidColorBrush(Color.Parse("#39ff14"));
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#ff3b4e"));
    private static readonly IBrush Nominal = new SolidColorBrush(Color.Parse("#ffd600"));   // come il triangolo della cascata SDR
    private static readonly IBrush Seen = Red;                                                  // misure: contrastano con la curva verde
    private static readonly IBrush PlotBg = new SolidColorBrush(Color.Parse("#05070a"));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.Parse("#1d2932")), 1);
    private static readonly IPen MajorPen = new Pen(new SolidColorBrush(Color.Parse("#2f424f")), 1);   // righe con il numero
    private static readonly IPen NominalPen = new Pen(Nominal, 1, new DashStyle([5, 4], 0));
    private static readonly IPen CurvePen = new Pen(Green, 2, lineJoin: PenLineJoin.Round);
    private static readonly IPen DotPen = new Pen(PlotBg, 1.5);
    private static readonly Typeface Face = new("Bahnschrift, Segoe UI, sans-serif");

    private DriftPoint[] _pts = [];
    private (DateTime T, double ShiftHz)[] _seen = [];
    private double _hz;
    private DateTime _now;
    private (DateTime T, double Hz)? _tca;
    private bool _local;

    public DriftView() => ClipToBounds = true;

    public void SetData(DriftPoint[] points, double nominalHz, DateTime nowUtc, bool localTime, (DateTime T, double ShiftHz)[]? measured = null,
                        (DateTime T, double Hz)? measuredTca = null)
    {
        _pts = points;
        _seen = measured ?? [];
        _hz = nominalHz;
        _now = nowUtc;
        _tca = measuredTca;
        _local = localTime;
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 120 || h < 90 || _pts.Length < 2 || _hz <= 0) return;
        var plot = new Rect(ScaleW, TopH, w - ScaleW - RightPad, h - TopH - AxisH);
        ctx.FillRectangle(PlotBg, plot);

        DateTime aos = _pts[0].T, los = _pts[^1].T;
        double total = (los - aos).TotalSeconds;
        if (total <= 0) return;
        double max = Math.Max(1, _pts.Max(p => Math.Abs(p.ShiftHz(_hz)))) * 1.12;
        double cx = Math.Round(plot.Center.X) + 0.5;
        double X(double shift) => cx + shift / max * plot.Width / 2;
        double Y(DateTime t) => plot.Y + Pad + (t - aos).TotalSeconds / total * (plot.Height - 2 * Pad);

        // minuti dall'AOS
        double minutes = total / 60;
        int step = new[] { 1, 2, 5, 10, 15, 30, 60, 120, 240 }.FirstOrDefault(s => minutes / s * 15 <= plot.Height - 2 * Pad, 480);
        for (int m = 0; m <= minutes; m += step)
        {
            double y = Math.Round(Y(aos.AddMinutes(m))) + 0.5;
            ctx.DrawLine(GridPen, new Point(plot.X, y), new Point(plot.Right, y));
            var ft = Ft(m.ToString(It), 10, Dim);
            ctx.DrawText(ft, new Point(plot.X - ft.Width - 6, y - ft.Height / 2));
        }
        var min = Ft("min", 10, Dim);
        double axisBase = plot.Bottom + 3 + min.Baseline;   // il segno − viene da un altro carattere: si allinea sulla linea di base
        ctx.DrawText(min, new Point(plot.X - min.Width - 6, plot.Bottom + 3));

        // scostamento in kHz, simmetrico attorno alla nominale
        double df = DriftCurve.NiceStep(max, 3);
        // righe intermedie a metà passo, senza numero (con passo 5 kHz: ±2,5 e ±7,5)
        for (double f = df / 2; f <= max; f += df)
            foreach (int sign in new[] { -1, 1 })
            {
                double x = Math.Round(X(sign * f) - 0.5) + 0.5;
                ctx.DrawLine(GridPen, new Point(x, plot.Y), new Point(x, plot.Bottom));
            }
        for (int k = 0; k * df <= max; k++)
            foreach (int sign in k == 0 ? new[] { 1 } : [-1, 1])
            {
                double x = Math.Round(X(sign * k * df) - 0.5) + 0.5;
                if (k > 0) ctx.DrawLine(MajorPen, new Point(x, plot.Y), new Point(x, plot.Bottom));
                var ft = Ft((k == 0 ? "" : sign > 0 ? "+" : "−") + (k * df / 1000).ToString("0.###", It), 10, Dim);
                ctx.DrawText(ft, new Point(x - ft.Width / 2, axisBase - ft.Baseline));
            }
        ctx.DrawText(Ft("kHz", 10, Dim), new Point(plot.Right + 6, plot.Bottom + 3));

        // frequenza nominale
        ctx.DrawLine(NominalPen, new Point(cx, plot.Y), new Point(cx, plot.Bottom));
        var nom = Ft((_hz / 1e6).ToString("0.0000", It) + " MHz", 11, Nominal);
        ctx.DrawText(nom, new Point(cx - nom.Width / 2, 1));

        // curva del segnale
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.BeginFigure(new Point(X(_pts[0].ShiftHz(_hz)), Y(aos)), false);
            foreach (var p in _pts.Skip(1)) gc.LineTo(new Point(X(p.ShiftHz(_hz)), Y(p.T)));
            gc.EndFigure(false);
        }
        ctx.DrawGeometry(null, CurvePen, g);

        // Doppler misurato sulla portante
        using (ctx.PushClip(plot))
            foreach (var (t, s) in _seen) ctx.FillRectangle(Seen, new Rect(X(s) - 1.5, Y(t) - 1.5, 3, 3));

        DrawEnd(ctx, _pts[0], "AOS", Green, X, Y, cx);
        DrawEnd(ctx, _pts[^1], "LOS", Red, X, Y, cx);

        // massimo avvicinamento misurato: la curva scende da destra in alto a sinistra in basso, a destra sotto il punto è libero
        if (_tca is var (tca, tcaHz) && tca > aos && tca < los && Math.Abs(tcaHz - _hz) < max)
        {
            var c = new Point(X(tcaHz - _hz), Y(tca));
            ctx.DrawEllipse(Seen, DotPen, c, 5, 5);
            var lines = new List<FormattedText>
            {
                Ft($"TCA {(_local ? tca.ToLocalTime() : tca):HH:mm:ss}", 11, Seen),
                Ft((tcaHz / 1e6).ToString("0.00000", It) + " MHz", 11, Seen),
            };
            double lh = Math.Ceiling(lines.Max(l => l.Height));
            double ty = Math.Min(c.Y + 6, plot.Bottom - 2 - lh * lines.Count);
            double tx = Math.Max(cx, c.X) + 10;
            foreach (var l in lines)
            {
                ctx.FillRectangle(PlotBg, new Rect(tx, ty, l.Width + 4, lh));
                ctx.DrawText(l, new Point(tx + 2, ty));
                ty += lh;
            }
        }

        // dove si è adesso (anche in tempo simulato)
        if (_now > aos && _now < los)
        {
            double f = (_now - aos).TotalSeconds / total * (_pts.Length - 1);
            int i = Math.Min((int)f, _pts.Length - 2);
            double shift = _pts[i].ShiftHz(_hz) + (f - i) * (_pts[i + 1].ShiftHz(_hz) - _pts[i].ShiftHz(_hz));
            ctx.DrawEllipse(Text, DotPen, new Point(X(shift), Y(_now)), 4, 4);
        }
    }

    /// <summary>Pallino a un estremo della curva, con ora e scostamento dal lato della nominale.</summary>
    private void DrawEnd(DrawingContext ctx, DriftPoint p, string name, IBrush brush, Func<double, double> x, Func<DateTime, double> y, double cx)
    {
        double shift = p.ShiftHz(_hz);
        var c = new Point(x(shift), y(p.T));
        ctx.DrawEllipse(brush, DotPen, c, 5, 5);
        var t = _local ? p.T.ToLocalTime() : p.T;
        var ft = Ft($"{name} {t:HH:mm}", 11, brush);
        double tx = c.X > cx ? c.X - 10 - ft.Width : c.X + 10;
        // fondo pieno: la griglia non attraversa il testo
        ctx.FillRectangle(PlotBg, new Rect(tx - 2, c.Y - ft.Height / 2, ft.Width + 4, ft.Height));
        ctx.DrawText(ft, new Point(tx, c.Y - ft.Height / 2));
    }

    private static FormattedText Ft(string t, double size, IBrush b) =>
        new(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, b);
}
