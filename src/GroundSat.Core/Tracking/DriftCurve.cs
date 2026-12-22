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
