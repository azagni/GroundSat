// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Geo;
using GroundSat.Core.Orbit;

namespace GroundSat.Core.Astro;

/// <summary>Prossimi sorgere, tramonto e passaggio più alto (UTC); null se entro <see cref="BodyTrack.Horizon"/> non ce n'è.</summary>
public readonly record struct BodyEvents(DateTime? Rise, DateTime? Set, DateTime? Top, double TopElDeg);

/// <summary>Sole e Luna visti dal QTH: dove puntare, e quando sorgono e tramontano. Elevazione del centro, senza rifrazione.</summary>
public static class BodyTrack
{
    /// <summary>La Luna torna alla stessa altezza dopo quasi 25 ore.</summary>
    public static readonly TimeSpan Horizon = TimeSpan.FromHours(26);
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(10);

    public static LookAngles Look(bool moon, DateTime utc, GeoPoint qth)
    {
        var (jd, fr) = JulianDate.FromDateTime(utc);
        var p = moon ? SunMoon.Moon(jd + fr) : SunMoon.Sun(jd + fr);
        var (ecef, _) = Geodesy.TemeToEcef(p.ToVector(), default, JulianDate.Gmst(jd + fr));
        return Geodesy.Look(qth, ecef, default);
    }

    public static BodyEvents Next(bool moon, DateTime utc, GeoPoint qth)
    {
        double El(DateTime t) => Look(moon, t, qth).ElDeg;
        DateTime? rise = null, set = null, top = null;
        double topEl = double.NaN;
        DateTime a = utc, b = utc + Step;
        double ea = El(a), eb = El(b);
        for (DateTime end = utc + Horizon; b < end && (rise is null || set is null || top is null);)
        {
            if (rise is null && ea < 0 && eb >= 0) rise = Cross(a, b, true);
            if (set is null && ea >= 0 && eb < 0) set = Cross(a, b, false);
            DateTime c = b + Step;
            double ec = El(c);
            if (top is null && eb >= ea && eb > ec)
            {
                top = Peak(a, c);
                topEl = El(top.Value);
            }
            (a, ea, b, eb) = (b, eb, c, ec);
        }
        return new(rise, set, top, topEl);

        DateTime Cross(DateTime lo, DateTime hi, bool up)
        {
            while ((hi - lo).TotalSeconds > 1)
            {
                var m = lo + (hi - lo) / 2;
                if (El(m) >= 0 == up) hi = m; else lo = m;
            }
            return hi;
        }

        DateTime Peak(DateTime lo, DateTime hi)
        {
            while ((hi - lo).TotalSeconds > 10)
            {
                var third = (hi - lo) / 3;
                if (El(lo + third) < El(hi - third)) lo += third; else hi -= third;
            }
            return lo + (hi - lo) / 2;
        }
    }
}
