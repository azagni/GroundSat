// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Geo;
using GroundSat.Core.Orbit;

namespace GroundSat.Core.Astro;

/// <summary>Posizione equatoriale geocentrica: ascensione retta e declinazione (gradi), distanza (km).</summary>
public readonly record struct EquatorialPosition(double RaDeg, double DecDeg, double DistanceKm)
{
    /// <summary>Vettore geocentrico nel sistema equatoriale della data (km), praticamente coincidente con TEME.</summary>
    public Vec3 ToVector()
    {
        double ra = RaDeg * Math.PI / 180, dec = DecDeg * Math.PI / 180;
        return new Vec3(DistanceKm * Math.Cos(dec) * Math.Cos(ra), DistanceKm * Math.Cos(dec) * Math.Sin(ra),
                        DistanceKm * Math.Sin(dec));
    }

    /// <summary>Punto della Terra che ha l'oggetto allo zenit.</summary>
    public GeoPoint SubPoint(double gmstRad) =>
        new(DecDeg, Geodesy.NormalizeLon(RaDeg - gmstRad * 180 / Math.PI));
}

/// <summary>
/// Sole e Luna con le formule di bassa precisione dell'Astronomical Almanac
/// (Sole ~0,01°, Luna ~0,3°): bastano per terminatore, eclissi dei satelliti e puntamento indicativo.
/// </summary>
public static class SunMoon
{
    private const double Deg = Math.PI / 180;
    private const double AuKm = 149597870.7;

    private static double Sind(double x) => Math.Sin(x * Deg);
    private static double Cosd(double x) => Math.Cos(x * Deg);

    /// <summary>Sole, da data giuliana (UT, sufficiente a questa precisione).</summary>
    public static EquatorialPosition Sun(double jd)
    {
        double n = jd - 2451545.0;
        double l = (280.460 + 0.9856474 * n) % 360;
        double g = (357.528 + 0.9856003 * n) % 360;
        double lambda = l + 1.915 * Sind(g) + 0.020 * Sind(2 * g);
        double eps = 23.439 - 0.0000004 * n;
        double ra = Math.Atan2(Cosd(eps) * Sind(lambda), Cosd(lambda)) / Deg;
        double dec = Math.Asin(Sind(eps) * Sind(lambda)) / Deg;
        double r = 1.00014 - 0.01671 * Cosd(g) - 0.00014 * Cosd(2 * g);
        return new EquatorialPosition((ra + 360) % 360, dec, r * AuKm);
    }

    /// <summary>Luna, da data giuliana (UT).</summary>
    public static EquatorialPosition Moon(double jd)
    {
        double t = (jd - 2451545.0) / 36525.0;
        double lambda = 218.32 + 481267.881 * t
            + 6.29 * Sind(134.9 + 477198.85 * t) - 1.27 * Sind(259.2 - 413335.38 * t)
            + 0.66 * Sind(235.7 + 890534.23 * t) + 0.21 * Sind(269.9 + 954397.70 * t)
            - 0.19 * Sind(357.5 + 35999.05 * t) - 0.11 * Sind(186.6 + 966404.05 * t);
        double beta = 5.13 * Sind(93.3 + 483202.03 * t) + 0.28 * Sind(228.2 + 960400.87 * t)
            - 0.28 * Sind(318.3 + 6003.18 * t) - 0.17 * Sind(217.6 - 407332.20 * t);
        double hp = 0.9508 + 0.0518 * Cosd(134.9 + 477198.85 * t) + 0.0095 * Cosd(259.2 - 413335.38 * t)
            + 0.0078 * Cosd(235.7 + 890534.23 * t) + 0.0028 * Cosd(269.9 + 954397.70 * t);
        double eps = 23.439 - 0.0130 * t;
        // coseni direttori eclittici → equatoriali
        double l = Cosd(beta) * Cosd(lambda);
        double m = Cosd(eps) * Cosd(beta) * Sind(lambda) - Sind(eps) * Sind(beta);
        double nn = Sind(eps) * Cosd(beta) * Sind(lambda) + Cosd(eps) * Sind(beta);
        double ra = Math.Atan2(m, l) / Deg;
        double dec = Math.Asin(Math.Clamp(nn, -1, 1)) / Deg;
        double dist = 6378.14 / Sind(hp);
        return new EquatorialPosition((ra + 360) % 360, dec, dist);
    }

    /// <summary>
    /// True se il satellite (posizione TEME, km) è nell'ombra della Terra
    /// (ombra cilindrica: errore di pochi secondi agli ingressi, sufficiente per l'indicazione).
    /// </summary>
    public static bool InEclipse(Vec3 satTeme, Vec3 sunTeme)
    {
        double sl = sunTeme.Length;
        var s = (1 / sl) * sunTeme;
        double along = Vec3.Dot(satTeme, s);
        if (along >= 0) return false;
        var perp = satTeme - along * s;
        return perp.Length < Geodesy.A;
    }

    /// <summary>Altezza del Sole (gradi) in un punto della Terra, dato il punto subsolare (formula sferica).</summary>
    public static double SunAltitudeAt(double latDeg, double lonDeg, GeoPoint subSolar)
    {
        double s = Sind(latDeg) * Sind(subSolar.LatDeg) +
                   Cosd(latDeg) * Cosd(subSolar.LatDeg) * Cosd(lonDeg - subSolar.LonDeg);
        return Math.Asin(Math.Clamp(s, -1, 1)) / Deg;
    }
}
