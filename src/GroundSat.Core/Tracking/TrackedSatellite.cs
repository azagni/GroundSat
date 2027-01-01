// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Astro;
using GroundSat.Core.Geo;
using GroundSat.Core.Orbit;

namespace GroundSat.Core.Tracking;

/// <summary>Stato di un satellite in un istante, visto da un osservatore.</summary>
public sealed record SatState(
    DateTime Utc,
    GeoPoint SubPoint,
    LookAngles Look,
    double VelocityKmS,
    double FootprintRadiusKm,
    bool Eclipsed)
{
    /// <summary>Spostamento Doppler (Hz) su una frequenza ricevuta dal satellite: −f·ṙ/c.</summary>
    public double DopplerHz(double frequencyHz) => -frequencyHz * Look.RangeRateKmS / 299792.458;

    /// <summary>Visibile sopra l'orizzonte geometrico.</summary>
    public bool AboveHorizon => Look.ElDeg > 0;
}

/// <summary>Un satellite del catalogo con il suo propagatore SGP4 pronto all'uso.</summary>
public sealed class TrackedSatellite
{
    public Tle Tle { get; }
    public Sgp4 Propagator { get; }
    public string Name => Tle.Name ?? Tle.SatNum;
    public int NoradId { get; }

    public TrackedSatellite(Tle tle)
    {
        Tle = tle;
        Propagator = new Sgp4(tle, GravityModel.Wgs72);
        NoradId = int.TryParse(tle.SatNum, out int n) ? n : Tle.Alpha5ToNumber(tle.SatNum);
    }

    /// <summary>Posizione e velocità ECEF (km, km/s); false se SGP4 segnala un errore (satellite rientrato ecc.).</summary>
    public bool TryEcef(DateTime utc, out Vec3 r, out Vec3 v, out Vec3 rTeme)
    {
        var err = Propagator.Propagate(utc, out rTeme, out Vec3 vTeme);
        if (err != Sgp4Error.None || double.IsNaN(rTeme.X))
        {
            r = v = Vec3.NaN;
            return false;
        }
        var (jd, fr) = JulianDate.FromDateTime(utc);
        (r, v) = Geodesy.TemeToEcef(rTeme, vTeme, JulianDate.Gmst(jd + fr));
        return true;
    }

    /// <summary>Solo l'elevazione (gradi), per le ricerche dei passaggi; NaN se non propagabile.</summary>
    public double Elevation(DateTime utc, GeoPoint observer)
    {
        if (!TryEcef(utc, out Vec3 r, out Vec3 v, out _)) return double.NaN;
        return Geodesy.Look(observer, r, v).ElDeg;
    }

    /// <summary>true se è nell'ombra della Terra; false anche se non propagabile.</summary>
    public bool InEclipse(DateTime utc)
    {
        if (Propagator.Propagate(utc, out Vec3 rTeme, out _) != Sgp4Error.None || double.IsNaN(rTeme.X)) return false;
        var (jd, fr) = JulianDate.FromDateTime(utc);
        return SunMoon.InEclipse(rTeme, SunMoon.Sun(jd + fr).ToVector());
    }

    /// <summary>Stato completo; null se non propagabile.</summary>
    public SatState? Compute(DateTime utc, GeoPoint observer)
    {
        if (!TryEcef(utc, out Vec3 r, out Vec3 v, out Vec3 rTeme)) return null;
        var sub = Geodesy.FromEcef(r);
        var look = Geodesy.Look(observer, r, v);
        var (jd, fr) = JulianDate.FromDateTime(utc);
        bool ecl = SunMoon.InEclipse(rTeme, SunMoon.Sun(jd + fr).ToVector());
        // velocità inerziale (orbitale), non quella relativa alla Terra che ruota
        Propagator.Propagate(utc, out _, out Vec3 vTeme);
        return new SatState(utc, sub, look, vTeme.Length, GreatCircle.FootprintRadiusKm(sub.AltKm), ecl);
    }

    /// <summary>Punti sub-satellitari tra due istanti, con longitudini continue (traccia al suolo).</summary>
    public GeoPoint[] GroundTrack(DateTime fromUtc, DateTime toUtc, TimeSpan step)
    {
        var list = new List<GeoPoint>();
        for (var t = fromUtc; t <= toUtc; t += step)
            if (TryEcef(t, out Vec3 r, out _, out _))
                list.Add(Geodesy.FromEcef(r));
        var arr = list.ToArray();
        if (arr.Length > 0) GreatCircle.Unwrap(arr, arr[0].LonDeg);
        return arr;
    }

    /// <summary>Periodo orbitale.</summary>
    public TimeSpan Period => TimeSpan.FromMinutes(2 * Math.PI / Tle.MeanMotion);

    public override string ToString() => Name;
}
