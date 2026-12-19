// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Orbit;

namespace GroundSat.Core.Geo;

/// <summary>Punto geodetico: latitudine e longitudine in gradi (est positivo), quota in km.</summary>
public readonly record struct GeoPoint(double LatDeg, double LonDeg, double AltKm = 0)
{
    public override string ToString() => $"{LatDeg:F4}, {LonDeg:F4}, {AltKm:F3} km";
}

/// <summary>Azimut ed elevazione (gradi), distanza (km) e velocità radiale (km/s, positiva in allontanamento).</summary>
public readonly record struct LookAngles(double AzDeg, double ElDeg, double RangeKm, double RangeRateKmS);

/// <summary>
/// Conversioni tra sistemi di riferimento.
/// TEME → terrestre per sola rotazione di GMST: si trascurano moto del polo ed equazione degli
/// equinozi (errore dell'ordine di 10-20 m al suolo, irrilevante per il puntamento d'antenna).
/// </summary>
public static class Geodesy
{
    /// <summary>Semiasse maggiore WGS-84, km.</summary>
    public const double A = 6378.137;
    /// <summary>Schiacciamento WGS-84.</summary>
    public const double F = 1.0 / 298.257223563;
    /// <summary>Eccentricità al quadrato.</summary>
    public const double E2 = F * (2 - F);
    /// <summary>Velocità angolare terrestre, rad/s.</summary>
    public const double OmegaEarth = 7.292115146706979e-5;
    /// <summary>Raggio medio, km (per footprint e geometria sferica).</summary>
    public const double MeanRadius = 6371.0;

    private const double Deg = Math.PI / 180;

    /// <summary>Ruota posizione e velocità da TEME (km, km/s) al sistema terrestre ECEF.</summary>
    public static (Vec3 R, Vec3 V) TemeToEcef(Vec3 r, Vec3 v, double gmst)
    {
        double c = Math.Cos(gmst), s = Math.Sin(gmst);
        var re = new Vec3(c * r.X + s * r.Y, -s * r.X + c * r.Y, r.Z);
        var vr = new Vec3(c * v.X + s * v.Y, -s * v.X + c * v.Y, v.Z);
        // v_ecef = R·v_teme − ω × r_ecef
        var ve = new Vec3(vr.X + OmegaEarth * re.Y, vr.Y - OmegaEarth * re.X, vr.Z);
        return (re, ve);
    }

    /// <summary>Posizione ECEF (km) di un punto geodetico WGS-84.</summary>
    public static Vec3 ToEcef(GeoPoint p)
    {
        double lat = p.LatDeg * Deg, lon = p.LonDeg * Deg;
        double sl = Math.Sin(lat), cl = Math.Cos(lat);
        double n = A / Math.Sqrt(1 - E2 * sl * sl);
        return new Vec3((n + p.AltKm) * cl * Math.Cos(lon), (n + p.AltKm) * cl * Math.Sin(lon),
                        (n * (1 - E2) + p.AltKm) * sl);
    }

    /// <summary>
    /// Punto geodetico WGS-84 da posizione ECEF (km). Iterazione φ = atan2(z + e²N sinφ, p),
    /// quota con la forma h = p cosφ + z sinφ − a²/N, stabile anche ai poli.
    /// </summary>
    public static GeoPoint FromEcef(Vec3 r)
    {
        double p = Math.Sqrt(r.X * r.X + r.Y * r.Y);
        double lon = Math.Atan2(r.Y, r.X);
        double lat = Math.Atan2(r.Z, p * (1 - E2));
        for (int i = 0; i < 10; i++)
        {
            double sl = Math.Sin(lat);
            double n = A / Math.Sqrt(1 - E2 * sl * sl);
            double next = Math.Atan2(r.Z + E2 * n * sl, p);
            bool done = Math.Abs(next - lat) < 1e-13;
            lat = next;
            if (done) break;
        }
        double s = Math.Sin(lat), c = Math.Cos(lat);
        double alt = p * c + r.Z * s - A * Math.Sqrt(1 - E2 * s * s);
        return new GeoPoint(lat / Deg, lon / Deg, alt);
    }

    /// <summary>Angoli di vista di un oggetto (ECEF, km e km/s) da un osservatore fermo al suolo.</summary>
    public static LookAngles Look(GeoPoint observer, Vec3 rEcef, Vec3 vEcef)
    {
        Vec3 o = ToEcef(observer);
        Vec3 rho = rEcef - o;
        double lat = observer.LatDeg * Deg, lon = observer.LonDeg * Deg;
        double sl = Math.Sin(lat), cl = Math.Cos(lat), so = Math.Sin(lon), co = Math.Cos(lon);
        // componenti nel sistema locale Sud-Est-Zenit
        double s = sl * co * rho.X + sl * so * rho.Y - cl * rho.Z;
        double e = -so * rho.X + co * rho.Y;
        double z = cl * co * rho.X + cl * so * rho.Y + sl * rho.Z;
        double range = rho.Length;
        double el = Math.Asin(Math.Clamp(z / range, -1, 1)) / Deg;
        double az = Math.Atan2(e, -s) / Deg;
        if (az < 0) az += 360;
        double rr = Vec3.Dot(rho, vEcef) / range;
        return new LookAngles(az, el, range, rr);
    }

    /// <summary>Angoli di vista di una direzione a distanza infinita (Sole, Luna lontana): vettore ECEF qualsiasi.</summary>
    public static (double AzDeg, double ElDeg) LookDirection(GeoPoint observer, Vec3 dirEcef)
    {
        double lat = observer.LatDeg * Deg, lon = observer.LonDeg * Deg;
        double sl = Math.Sin(lat), cl = Math.Cos(lat), so = Math.Sin(lon), co = Math.Cos(lon);
        double s = sl * co * dirEcef.X + sl * so * dirEcef.Y - cl * dirEcef.Z;
        double e = -so * dirEcef.X + co * dirEcef.Y;
        double z = cl * co * dirEcef.X + cl * so * dirEcef.Y + sl * dirEcef.Z;
        double az = Math.Atan2(e, -s) / Deg;
        if (az < 0) az += 360;
        return (az, Math.Atan2(z, Math.Sqrt(s * s + e * e)) / Deg);
    }

    /// <summary>Longitudine ricondotta a −180…180.</summary>
    public static double NormalizeLon(double lon)
    {
        lon %= 360;
        if (lon > 180) lon -= 360;
        else if (lon <= -180) lon += 360;
        return lon;
    }
}
