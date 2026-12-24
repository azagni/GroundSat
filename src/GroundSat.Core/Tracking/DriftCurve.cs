// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Geo;

namespace GroundSat.Core.Tracking;

/// <summary>Velocità radiale (km/s, positiva in allontanamento) a un istante del passaggio.</summary>
public readonly record struct DriftPoint(DateTime T, double RangeRateKmS)
{
    /// <summary>Scostamento Doppler (Hz) in ricezione di un segnale emesso a <paramref name="hz"/>.</summary>
    public double ShiftHz(double hz) => Doppler.Downlink(hz, RangeRateKmS) - hz;
}

/// <summary>
/// Curva Doppler di un passaggio. Si campiona la velocità radiale, che non dipende dalla frequenza:
/// cambiando trasmettitore la curva si riscala senza rifare i conti orbitali.
/// </summary>
public static class DriftCurve
{
    /// <summary>Campioni a passo costante da AOS a LOS, estremi compresi.</summary>
    public static DriftPoint[] Sample(SatPass pass, GeoPoint observer, int intervals = 160)
    {
        var pts = new List<DriftPoint>(intervals + 1);
        for (int i = 0; i <= intervals; i++)
        {
            var t = pass.Aos + TimeSpan.FromTicks(pass.Duration.Ticks * i / intervals);
            if (pass.Satellite.Compute(t, observer) is { } s) pts.Add(new DriftPoint(t, s.Look.RangeRateKmS));
        }
        return pts.ToArray();
    }

    /// <summary>
    /// TCA (Time of Closest Approach): istante di minima distanza, dove la velocità radiale passa da avvicinamento ad
    /// allontanamento e il Doppler è zero. Non coincide esattamente con la massima elevazione. Null se nel passaggio
    /// non c'è (satellite geostazionario); con più minimi, il più vicino.
    /// </summary>
    public static (DateTime T, double RangeKm)? ClosestApproach(IReadOnlyList<DriftPoint> pts, SatPass pass, GeoPoint observer)
    {
        (DateTime T, double RangeKm)? best = null;
        for (int i = 1; i < pts.Count; i++)
        {
            if (!(pts[i - 1].RangeRateKmS < 0 && pts[i].RangeRateKmS >= 0)) continue;
            DateTime a = pts[i - 1].T, b = pts[i].T;
            while ((b - a).TotalMilliseconds > 10)
            {
                var m = a + (b - a) / 2;
                if (pass.Satellite.Compute(m, observer) is not { } s) break;
                if (s.Look.RangeRateKmS < 0) a = m; else b = m;
            }
            if (pass.Satellite.Compute(b, observer) is { } c && (best is null || c.Look.RangeKm < best.Value.RangeKm)) best = (b, c.Look.RangeKm);
        }
        return best;
    }

    /// <summary>Passo "tondo" (1, 2, 5 × 10ⁿ) che divide <paramref name="range"/> in al massimo <paramref name="maxTicks"/> parti.</summary>
    public static double NiceStep(double range, int maxTicks)
    {
        if (!(range > 0) || maxTicks < 1) return 1;
        double raw = range / maxTicks, p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (double m in new[] { 1.0, 2, 5 })
            if (m * p >= raw * (1 - 1e-9)) return m * p;
        return 10 * p;
    }
}
