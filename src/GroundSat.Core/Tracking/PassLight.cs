// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Tracking;

/// <summary>
/// Luce del Sole sul satellite durante un passaggio. Alcuni satelliti vecchi hanno le batterie guaste e trasmettono solo illuminati:
/// un passaggio tutto in ombra è inutile aspettarlo.
/// </summary>
/// <param name="Shadow">Tratti in ombra della Terra, in ordine di tempo.</param>
/// <param name="DarkAtAos">In ombra già al sorgere.</param>
public sealed record PassLight(IReadOnlyList<(DateTime From, DateTime To)> Shadow, bool DarkAtAos)
{
    public static PassLight Of(SatPass p)
    {
        var step = TimeSpan.FromSeconds(Math.Clamp(p.Duration.TotalSeconds / 300, 15, 300));
        var shadow = new List<(DateTime, DateTime)>();
        bool dark = p.Satellite.InEclipse(p.Aos), first = dark;
        DateTime since = p.Aos, a = p.Aos;
        while (a < p.Los)
        {
            var b = a + step < p.Los ? a + step : p.Los;
            if (p.Satellite.InEclipse(b) != dark)
            {
                var edge = Edge(p.Satellite, a, b, dark);
                if (dark) shadow.Add((since, edge)); else since = edge;
                dark = !dark;
            }
            a = b;
        }
        if (dark) shadow.Add((since, p.Los));
        return new(shadow, first);
    }

    private static DateTime Edge(TrackedSatellite sat, DateTime lo, DateTime hi, bool dark)
    {
        while ((hi - lo).TotalSeconds > 1)
        {
            var m = lo + (hi - lo) / 2;
            if (sat.InEclipse(m) == dark) lo = m; else hi = m;
        }
        return hi;
    }

    public bool AllSun => Shadow.Count == 0;
    public bool IsDark(DateTime utc) => Shadow.Any(s => utc >= s.From && utc < s.To);

    /// <summary>Secondi al Sole del passaggio.</summary>
    public double SunS(SatPass p) => p.Duration.TotalSeconds - Shadow.Sum(s => (s.To - s.From).TotalSeconds);

    /// <summary>Quando la luce cambia la prima volta; null se resta uguale per tutto il passaggio.</summary>
    public DateTime? Change(SatPass p) => Shadow.Count == 0 ? null : !DarkAtAos ? Shadow[0].From : Shadow[0].To < p.Los ? Shadow[0].To : null;
}
