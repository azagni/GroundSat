// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GroundSat.App.Controls;

/// <summary>Un oggetto sul radar: azimut ed elevazione in gradi.</summary>
public sealed record RadarObject(string Name, double AzDeg, double ElDeg, bool Selected);

/// <summary>
/// Vista polare del cielo: nord in alto, est a destra, orizzonte sul bordo, zenit al centro;
/// traccia del passaggio con la parte già percorsa tratteggiata.
/// </summary>
public sealed class RadarView : Control
{
    private static readonly IBrush Bg = new SolidColorBrush(Color.Parse("#0d1016"));
    private static readonly IPen RingPen = new Pen(new SolidColorBrush(Color.Parse("#3a4a55")), 1);
    private static readonly IPen HorizonPen = new Pen(new SolidColorBrush(Color.Parse("#5f7a8a")), 1.5);
    private static readonly IPen MinElPen = new Pen(new SolidColorBrush(Color.Parse("#80ff9500")), 1, new DashStyle([4, 3], 0));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8796a5"));
    private static readonly IBrush Text = new SolidColorBrush(Color.Parse("#e8e8e8"));
    private static readonly IBrush Green = new SolidColorBrush(Color.Parse("#39ff14"));
    private static readonly IBrush Cyan = new SolidColorBrush(Color.Parse("#00d9ff"));
    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#ffd21a"));
    private static readonly IPen TrackPen = new Pen(Yellow, 2);
    private static readonly IPen TrackDonePen = new Pen(new SolidColorBrush(Color.Parse("#80ffd21a")), 1.5, new DashStyle([3, 3], 0));
    private static readonly Typeface Face = new("Bahnschrift, Segoe UI");

    private IReadOnlyList<RadarObject> _objects = [];
    private (double Az, double El)[] _track = [];
    private int _trackNow = -1;
    private double _minEl;
    private (double Az, double El)? _sun, _moon;

    public void SetScene(IReadOnlyList<RadarObject> objects, (double Az, double El)[] passTrack, int trackNowIndex,
                         double minElDeg, (double Az, double El)? sun, (double Az, double El)? moon)
    {
        _objects = objects;
        _track = passTrack;
        _trackNow = trackNowIndex;
        _minEl = minElDeg;
        _sun = sun;
        _moon = moon;
        InvalidateVisual();
    }

    private Point Center => new(Bounds.Width / 2, Bounds.Height / 2);
    private double Radius => Math.Max(10, Math.Min(Bounds.Width, Bounds.Height) / 2 - 18);

    private Point Polar(double az, double el)
    {
        double r = (90 - Math.Clamp(el, 0, 90)) / 90 * Radius;
        double a = az * Math.PI / 180;
        return Center + new Point(r * Math.Sin(a), -r * Math.Cos(a));
    }

    public override void Render(DrawingContext ctx)
    {
        var c = Center;
        double R = Radius;
        ctx.DrawEllipse(Bg, HorizonPen, c, R, R);
        foreach (double el in new[] { 30.0, 60.0 })
        {
            double r = (90 - el) / 90 * R;
            ctx.DrawEllipse(null, RingPen, c, r, r);
            Label(ctx, $"{el:0}°", c + new Point(3, -r + 1), 9, Dim);
        }
        if (_minEl > 0)
        {
            double r = (90 - _minEl) / 90 * R;
            ctx.DrawEllipse(null, MinElPen, c, r, r);
        }
        for (int i = 0; i < 12; i++)
        {
            double a = i * Math.PI / 6;
            var dir = new Point(Math.Sin(a), -Math.Cos(a));
            ctx.DrawLine(RingPen, c + dir * (i % 3 == 0 ? 0 : R * 0.9), c + dir * R);
        }
        LabelCentered(ctx, "N", c + new Point(0, -R - 10), 12, Text);
        LabelCentered(ctx, "S", c + new Point(0, R + 10), 12, Dim);
        LabelCentered(ctx, "E", c + new Point(R + 10, 0), 12, Dim);
        LabelCentered(ctx, "W", c + new Point(-R - 10, 0), 12, Dim);

        // traccia del passaggio: già percorsa tratteggiata, futura piena
        if (_track.Length > 1)
        {
            int split = Math.Clamp(_trackNow, 0, _track.Length - 1);
            if (_trackNow >= 0 && split > 0) DrawTrack(ctx, 0, split, TrackDonePen);
            DrawTrack(ctx, _trackNow >= 0 ? split : 0, _track.Length - 1, TrackPen);
            var aos = Polar(_track[0].Az, _track[0].El);
            var los = Polar(_track[^1].Az, _track[^1].El);
            ctx.DrawEllipse(Green, null, aos, 3.5, 3.5);
            ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#ff1744")), null, los, 3.5, 3.5);
        }

        if (_sun is { El: > 0 } sun)
            ctx.DrawEllipse(Yellow, null, Polar(sun.Az, sun.El), 5, 5);
        if (_moon is { El: > 0 } moon)
            ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#d8d8d8")), null, Polar(moon.Az, moon.El), 5, 5);

        foreach (var o in _objects.OrderBy(o => o.Selected))
        {
            if (o.ElDeg < 0) continue;
            var p = Polar(o.AzDeg, o.ElDeg);
            var brush = o.Selected ? Green : Cyan;
            if (o.Selected) ctx.DrawEllipse(null, new Pen(Green, 1.5), p, 10, 10);
            ctx.DrawEllipse(brush, null, p, o.Selected ? 5.5 : 4, o.Selected ? 5.5 : 4);
            Label(ctx, o.Name, p + new Point(8, -8), o.Selected ? 12 : 10, o.Selected ? Green : Text);
        }
    }

    private void DrawTrack(DrawingContext ctx, int from, int to, IPen pen)
    {
        if (to - from < 1) return;
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.BeginFigure(Polar(_track[from].Az, _track[from].El), false);
            for (int i = from + 1; i <= to; i++) gc.LineTo(Polar(_track[i].Az, _track[i].El));
            gc.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, g);
    }

    private static FormattedText Ft(string t, double size, IBrush b) =>
        new(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, b);

    private static void Label(DrawingContext ctx, string t, Point at, double size, IBrush b) =>
        ctx.DrawText(Ft(t, size, b), at);

    private static void LabelCentered(DrawingContext ctx, string t, Point at, double size, IBrush b)
    {
        var ft = Ft(t, size, b);
        ctx.DrawText(ft, at - new Point(ft.Width / 2, ft.Height / 2));
    }
}
