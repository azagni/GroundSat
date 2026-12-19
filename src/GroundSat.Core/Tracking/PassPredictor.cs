// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Geo;

namespace GroundSat.Core.Tracking;

/// <summary>Un passaggio sopra l'elevazione minima.</summary>
public sealed record SatPass(
    TrackedSatellite Satellite,
    DateTime Aos, double AosAzDeg,
    DateTime Tca, double MaxElDeg, double TcaAzDeg,
    DateTime Los, double LosAzDeg)
{
    public TimeSpan Duration => Los - Aos;

    /// <summary>True se il passaggio è in corso all'istante dato.</summary>
    public bool IsActive(DateTime utc) => utc >= Aos && utc <= Los;
}

/// <summary>
/// Previsione dei passaggi: campionamento dell'elevazione a passo adattivo, poi bisezione
/// per AOS e LOS (precisione 0,5 s) e ricerca della sezione aurea per il culmine.
/// </summary>
public static class PassPredictor
{
    private const double Precision = 0.5; // s

    /// <summary>Passaggi che iniziano o sono in corso tra <paramref name="fromUtc"/> e <paramref name="fromUtc"/>+<paramref name="span"/>.</summary>
    public static List<SatPass> Predict(TrackedSatellite sat, GeoPoint observer, DateTime fromUtc, TimeSpan span,
                                        double minElDeg = 0, int maxPasses = 100)
    {
        var result = new List<SatPass>();
        DateTime end = fromUtc + span;
        double El(DateTime t) => sat.Elevation(t, observer) - minElDeg;

        // passo base: un ventesimo del periodo, tra 10 e 60 s (LEO ~ 30 s; alte orbite 60 s)
        double periodMin = sat.Period.TotalMinutes;
        double baseStep = Math.Clamp(periodMin * 60 / 200, 10, 60);

        DateTime t0 = fromUtc;
        double e0 = El(t0);
        if (double.IsNaN(e0)) return result;

        // già in vista all'inizio: si risale all'AOS (al massimo un periodo indietro)
        if (e0 > 0)
        {
            DateTime back = t0;
            double eb = e0;
            DateTime limit = t0 - TimeSpan.FromMinutes(Math.Min(periodMin, 24 * 60));
            while (eb > 0 && back > limit) { back -= TimeSpan.FromSeconds(baseStep); eb = El(back); }
            t0 = back;
            e0 = eb;
            if (e0 > 0) // sempre visibile (geostazionario): un unico "passaggio" lungo tutto l'intervallo
            {
                var p = BuildPass(sat, observer, fromUtc, end, minElDeg);
                if (p is not null) result.Add(p);
                return result;
            }
        }

        DateTime t = t0;
        double e = e0;
        while (t < end && result.Count < maxPasses)
        {
            // passo adattivo: molto sotto l'orizzonte si avanza più in fretta
            double step = e < -30 ? baseStep * 4 : e < -10 ? baseStep * 2 : baseStep;
            DateTime tn = t + TimeSpan.FromSeconds(step);
            double en = El(tn);
            if (double.IsNaN(en)) break;

            if (e <= 0 && en > 0)
            {
                DateTime aos = Bisect(El, t, tn, rising: true);
                // fine del passaggio
                DateTime u = tn;
                double eu = en;
                DateTime hardStop = aos + TimeSpan.FromDays(1);
                while (eu > 0 && u < hardStop)
                {
                    DateTime un = u + TimeSpan.FromSeconds(baseStep);
                    double eun = El(un);
                    if (double.IsNaN(eun)) break;
                    if (eun <= 0) { u = Bisect(El, u, un, rising: false); eu = 0; break; }
                    u = un; eu = eun;
                }
                var pass = BuildPass(sat, observer, aos, u, minElDeg);
                if (pass is not null && pass.Los >= fromUtc) result.Add(pass);
                t = u + TimeSpan.FromSeconds(1);
                e = El(t);
                if (double.IsNaN(e)) break;
                continue;
            }

            // un passaggio basso potrebbe cadere tutto tra due campioni sotto zero:
            // se l'elevazione ha un massimo locale vicino allo zero lo si cerca
            if (e <= 0 && en <= 0 && e > -8 && en > -8)
            {
                DateTime tm = tn + TimeSpan.FromSeconds(step);
                double em = El(tm);
                if (!double.IsNaN(em) && en > e && en > em)
                {
                    var (tPeak, ePeak) = GoldenMax(El, t, tm);
                    if (ePeak > 0)
                    {
                        DateTime aos = Bisect(El, t, tPeak, rising: true);
                        DateTime los = Bisect(El, tPeak, tm, rising: false);
                        var pass = BuildPass(sat, observer, aos, los, minElDeg);
                        if (pass is not null && pass.Los >= fromUtc) result.Add(pass);
                        t = los + TimeSpan.FromSeconds(1);
                        e = El(t);
                        continue;
                    }
                }
            }

            t = tn;
            e = en;
        }
        return result;
    }

    private static SatPass? BuildPass(TrackedSatellite sat, GeoPoint observer, DateTime aos, DateTime los, double minElDeg)
    {
        double El(DateTime t) => sat.Elevation(t, observer);
        var (tca, _) = GoldenMax(El, aos, los);
        var sAos = sat.Compute(aos, observer);
        var sTca = sat.Compute(tca, observer);
        var sLos = sat.Compute(los, observer);
        if (sAos is null || sTca is null || sLos is null) return null;
        if (sTca.Look.ElDeg < minElDeg) return null;
        return new SatPass(sat, aos, sAos.Look.AzDeg, tca, sTca.Look.ElDeg, sTca.Look.AzDeg, los, sLos.Look.AzDeg);
    }

    /// <summary>Istante di attraversamento dello zero tra a e b (f(a) e f(b) di segno opposto).</summary>
    private static DateTime Bisect(Func<DateTime, double> f, DateTime a, DateTime b, bool rising)
    {
        while ((b - a).TotalSeconds > Precision)
        {
            DateTime m = a + TimeSpan.FromTicks((b - a).Ticks / 2);
            double fm = f(m);
            if (double.IsNaN(fm)) break;
            if ((fm > 0) == rising) b = m; else a = m;
        }
        return a + TimeSpan.FromTicks((b - a).Ticks / 2);
    }

    /// <summary>Massimo di una funzione unimodale sull'intervallo (sezione aurea, precisione 0,5 s).</summary>
    private static (DateTime T, double Value) GoldenMax(Func<DateTime, double> f, DateTime a, DateTime b)
    {
        const double R = 0.6180339887498949;
        double lo = 0, hi = (b - a).TotalSeconds;
        double x1 = hi - R * (hi - lo), x2 = lo + R * (hi - lo);
        double f1 = f(a.AddSeconds(x1)), f2 = f(a.AddSeconds(x2));
        while (hi - lo > Precision)
        {
            if (f1 < f2) { lo = x1; x1 = x2; f1 = f2; x2 = lo + R * (hi - lo); f2 = f(a.AddSeconds(x2)); }
            else { hi = x2; x2 = x1; f2 = f1; x1 = hi - R * (hi - lo); f1 = f(a.AddSeconds(x1)); }
        }
        double x = (lo + hi) / 2;
        return (a.AddSeconds(x), f(a.AddSeconds(x)));
    }
}
