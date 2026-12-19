// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Geo;

/// <summary>Geometria sulla sfera di raggio medio: distanze, rotte, footprint.</summary>
public static class GreatCircle
{
    private const double Deg = Math.PI / 180;

    /// <summary>Punto raggiunto partendo da <paramref name="from"/> con rotta <paramref name="bearingDeg"/> per <paramref name="distanceKm"/>.</summary>
    public static GeoPoint Destination(GeoPoint from, double bearingDeg, double distanceKm)
    {
        double d = distanceKm / Geodesy.MeanRadius, b = bearingDeg * Deg;
        double p1 = from.LatDeg * Deg, l1 = from.LonDeg * Deg;
        double p2 = Math.Asin(Math.Clamp(Math.Sin(p1) * Math.Cos(d) + Math.Cos(p1) * Math.Sin(d) * Math.Cos(b), -1, 1));
        double l2 = l1 + Math.Atan2(Math.Sin(b) * Math.Sin(d) * Math.Cos(p1), Math.Cos(d) - Math.Sin(p1) * Math.Sin(p2));
        return new GeoPoint(p2 / Deg, Geodesy.NormalizeLon(l2 / Deg));
    }

    /// <summary>Distanza (km) e rotta iniziale (gradi) tra due punti.</summary>
    public static (double DistanceKm, double BearingDeg) Inverse(GeoPoint a, GeoPoint b)
    {
        double p1 = a.LatDeg * Deg, p2 = b.LatDeg * Deg, dl = (b.LonDeg - a.LonDeg) * Deg;
        double h = Math.Sin((p2 - p1) / 2);
        double k = Math.Sin(dl / 2);
        double c = 2 * Math.Asin(Math.Min(1, Math.Sqrt(h * h + Math.Cos(p1) * Math.Cos(p2) * k * k)));
        double brg = Math.Atan2(Math.Sin(dl) * Math.Cos(p2), Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl)) / Deg;
        return (c * Geodesy.MeanRadius, (brg + 360) % 360);
    }

    /// <summary>
    /// Raggio al suolo (km) dell'area da cui il satellite a quota <paramref name="altKm"/> si vede
    /// sopra l'elevazione <paramref name="minElDeg"/>.
    /// </summary>
    public static double FootprintRadiusKm(double altKm, double minElDeg = 0)
    {
        if (altKm <= 0) return 0;
        double re = Geodesy.MeanRadius, el = minElDeg * Deg;
        // angolo al centro della Terra: ψ = acos(Re·cos(el)/(Re+h)) − el
        double psi = Math.Acos(Math.Clamp(re * Math.Cos(el) / (re + altKm), -1, 1)) - el;
        return Math.Max(0, psi) * re;
    }

    /// <summary>
    /// Contorno del footprint come sequenza chiusa di punti, con longitudini "srotolate"
    /// (senza salti di 360°): così si disegna attraverso l'antimeridiano e attorno ai poli.
    /// </summary>
    public static GeoPoint[] FootprintOutline(GeoPoint center, double radiusKm, int steps = 120)
    {
        var pts = new GeoPoint[steps + 1];
        for (int i = 0; i <= steps; i++)
            pts[i] = Destination(center, 360.0 * i / steps, radiusKm);
        Unwrap(pts, center.LonDeg);
        return pts;
    }

    /// <summary>Rende continue le longitudini di una sequenza, partendo vicino a <paramref name="startLon"/>.</summary>
    public static void Unwrap(GeoPoint[] pts, double startLon)
    {
        if (pts.Length == 0) return;
        double prev = startLon;
        for (int i = 0; i < pts.Length; i++)
        {
            double lon = pts[i].LonDeg;
            lon += 360 * Math.Round((prev - lon) / 360);
            pts[i] = pts[i] with { LonDeg = lon };
            prev = lon;
        }
    }
}
