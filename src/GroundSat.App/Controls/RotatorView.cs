// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GroundSat.App.Controls;

/// <summary>
/// Indicatori del rotore: a sinistra la bussola dell'azimut (N in alto), a destra il quarto di cerchio
/// dell'elevazione (0° orizzontale, 90° allo zenit). Lancetta verde: dove sta il satellite;
/// lancetta ambra: dove punta l'antenna (quando il rotore è collegato).
/// </summary>
public sealed class RotatorView : Control
{
    private static readonly IBrush Face = new SolidColorBrush(Color.Parse("#0d1016"));
    private static readonly IPen Ring = new Pen(new SolidColorBrush(Color.Parse("#3a4a55")), 1);
    private static readonly IPen Tick = new Pen(new SolidColorBrush(Color.Parse("#5f7a8a")), 1);
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8796a5"));
    private static readonly IBrush Text = new SolidColorBrush(Color.Parse("#e8e8e8"));
    private static readonly Color Green = Color.Parse("#39ff14");
    private static readonly Color Amber = Color.Parse("#ff9500");
    private static readonly Typeface Font = new("Bahnschrift, Segoe UI");
    private static readonly Typeface Bold = new("Bahnschrift, Segoe UI", FontStyle.Normal, FontWeight.Bold);
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    private double _az = double.NaN, _el = double.NaN;
    private double? _rotAz, _rotEl;
    private bool _inView;
    private string _status = "";
    private bool _statusOk;

    /// <summary>Riga di stato del rotore, in alto a sinistra (verde se collegato).</summary>
    public void SetStatus(string text, bool ok)
    {
        if (text == _status && ok == _statusOk) return;
        _status = text; _statusOk = ok;
        InvalidateVisual();
    }

    /// <param name="az">Azimut del satellite (°), NaN se non c'è.</param>
    /// <param name="rotAz">Posizione letta dal rotore, null se non collegato.</param>
    public void SetState(double az, double el, bool inView, double? rotAz, double? rotEl)
    {
        _az = az; _el = el; _inView = inView; _rotAz = rotAz; _rotEl = rotEl;
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 80 || h < 60) return;
        // fasce riservate: stato in alto, valori numerici in basso; gli strumenti stanno in mezzo,
        // ciascuno centrato nella sua metà e alla stessa quota, senza toccare i bordi
        const double statusH = 16, textH = 22, pad = 6;
        double top = statusH, gaugeH = h - statusH - textH;
        double half = w / 2;
        double midY = top + gaugeH / 2;

        // ---- azimut: cerchio al centro della metà sinistra (12 px per le etichette N/E/S/W dentro)
        double r = Math.Max(10, Math.Min(half / 2 - pad, gaugeH / 2 - pad));
        var c = new Point(half / 2, midY);
        ctx.DrawEllipse(Face, Ring, c, r, r);
        for (int a = 0; a < 360; a += 30)
        {
            double len = a % 90 == 0 ? 7 : 4;
            ctx.DrawLine(Tick, Polar(c, r, a), Polar(c, r - len, a));
        }
        foreach (var (lab, a) in new[] { ("N", 0), ("E", 90), ("S", 180), ("W", 270) })
        {
            var ft = Ft(lab, 10, Dim, Font);
            var p = Polar(c, r - 15, a);
            ctx.DrawText(ft, new Point(p.X - ft.Width / 2, p.Y - ft.Height / 2));
        }
        if (_rotAz is double ra) Needle(ctx, c, r - 4, ra, Amber, 3);
        if (!double.IsNaN(_az)) Needle(ctx, c, r - 4, _az, _inView ? Green : Dim2(Green), 2);
        ctx.DrawEllipse(Text, null, c, 2.5, 2.5);

        // ---- elevazione: quarto di cerchio con il centro in basso a sinistra; attorno, 18 px per le
        // etichette (90° sopra, 0° a destra). Il riquadro (raggio + etichette) è centrato nella metà
        // destra e, in altezza, sulla stessa linea mediana della bussola; non più grande della bussola.
        const double labPad = 18;
        double re = Math.Max(10, Math.Min(Math.Min(half - 2 * pad - labPad, gaugeH - 2 * pad - labPad), 2 * r - labPad));
        double boxW = re + labPad, boxH = re + labPad;
        var ce = new Point(half + (half - boxW) / 2, midY - boxH / 2 + labPad + re);
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(ce, true);
            g.LineTo(new Point(ce.X + re, ce.Y));
            g.ArcTo(new Point(ce.X, ce.Y - re), new Size(re, re), 0, false, SweepDirection.CounterClockwise);
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Face, Ring, arc);
        foreach (int e in new[] { 0, 30, 60, 90 })
        {
            ctx.DrawLine(Tick, ElPoint(ce, re, e), ElPoint(ce, re - 5, e));
            var ft = Ft($"{e}°", 9, Dim, Font);
            var p = ElPoint(ce, re + 9, e);
            ctx.DrawText(ft, new Point(p.X - ft.Width / 2, p.Y - ft.Height / 2));
        }
        if (_rotEl is double rel) ElNeedle(ctx, ce, re - 3, rel, Amber, 3);
        if (!double.IsNaN(_el)) ElNeedle(ctx, ce, re - 3, _el, _inView ? Green : Dim2(Green), 2);
        ctx.DrawEllipse(Text, null, ce, 2.5, 2.5);

        if (_status.Length > 0)
        {
            var st = Ft(_status, 10, _statusOk ? new SolidColorBrush(Green) : Dim, Font);
            ctx.DrawText(st, new Point(0, (statusH - st.Height) / 2));
        }

        // ---- valori numerici sotto ciascun indicatore
        DrawValue(ctx, "AZ", _az, _rotAz, new Rect(0, h - textH, half, textH));
        DrawValue(ctx, "EL", _el, _rotEl, new Rect(half, h - textH, half, textH));
    }

    private void DrawValue(DrawingContext ctx, string name, double sat, double? rot, Rect box)
    {
        // AZ/EL alla stessa altezza del valore, staccati di 6 px; tutto allineato sulla linea di base
        const double gap = 6, gapRot = 8;
        string s = double.IsNaN(sat) ? "—" : sat.ToString("0.0", It) + "°";
        var label = Ft(name, 14, Dim, Font);
        var val = Ft(s, 14, new SolidColorBrush(_inView ? Green : Color.Parse("#e8e8e8")), Bold);
        var rv = rot is double v ? Ft("ant " + v.ToString("0", It) + "°", 11, new SolidColorBrush(Amber), Font) : null;
        double total = label.Width + gap + val.Width + (rv is null ? 0 : gapRot + rv.Width);
        double x = box.X + (box.Width - total) / 2;
        double baseY = box.Y + (box.Height - val.Height) / 2 + val.Baseline;
        ctx.DrawText(label, new Point(x, baseY - label.Baseline));
        x += label.Width + gap;
        ctx.DrawText(val, new Point(x, baseY - val.Baseline));
        x += val.Width + gapRot;
        if (rv is not null) ctx.DrawText(rv, new Point(x, baseY - rv.Baseline));
    }

    private static Color Dim2(Color c) => Color.FromArgb(150, c.R, c.G, c.B);

    private static Point Polar(Point c, double r, double azDeg)
    {
        double a = azDeg * Math.PI / 180;
        return new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a));
    }

    private static Point ElPoint(Point c, double r, double elDeg)
    {
        double a = Math.Clamp(elDeg, 0, 90) * Math.PI / 180;
        return new Point(c.X + r * Math.Cos(a), c.Y - r * Math.Sin(a));
    }

    private static void Needle(DrawingContext ctx, Point c, double r, double az, Color col, double width) =>
        ctx.DrawLine(new Pen(new SolidColorBrush(col), width, lineCap: PenLineCap.Round), c, Polar(c, r, az));

    private static void ElNeedle(DrawingContext ctx, Point c, double r, double el, Color col, double width)
    {
        // sotto l'orizzonte la lancetta resta a 0°, tratteggiata
        var pen = el < 0
            ? new Pen(new SolidColorBrush(col), width, new DashStyle([2, 2], 0), PenLineCap.Flat)
            : new Pen(new SolidColorBrush(col), width, lineCap: PenLineCap.Round);
        ctx.DrawLine(pen, c, ElPoint(c, r, el));
    }

    private static FormattedText Ft(string t, double size, IBrush b, Typeface f) =>
        new(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, f, size, b);
}
