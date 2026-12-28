// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later
// Termini aggiuntivi, sezione 7(b) e 7(c) della licenza: vedi NOTICE.md / Additional terms: see NOTICE.md

namespace GroundSat.Core.Tracking;

/// <summary>
/// Confronto fra Doppler misurato e calcolato: scarto costante in Hz (oscillatori di bordo e del ricevitore) e
/// spostamento in secondi (positivo: il satellite è in ritardo sul TLE; NaN se la parte vista non basta a separarli).
/// </summary>
public readonly record struct DriftFit(double OffsetHz, double DelayS, double RmsHz, int Count)
{
    /// <summary>
    /// TCA misurato: l'istante in cui il segnale ricevuto passa per il Doppler zero. È quello dei TLE più il ritardo
    /// trovato nelle misure. Null se il ritardo non si può ricavare o se le misure non stanno sui due lati del TCA:
    /// prima sarebbe una previsione, non una misura.
    /// </summary>
    public DateTime? MeasuredTca(DateTime computedTca, DateTime firstReading, DateTime lastReading)
    {
        if (double.IsNaN(DelayS)) return null;
        var t = computedTca.AddSeconds(DelayS);
        return firstReading < t && t < lastReading ? t : null;
    }

    /// <param name="points">Differenza fra misura e curva (Hz) e pendenza della curva (Hz/s) allo stesso istante.</param>
    public static DriftFit? Solve(IReadOnlyList<(double DiffHz, double SlopeHzS)> points)
    {
        if (points.Count < 5) return null;
        var med = Median(points.Select(p => p.DiffHz));
        var use = points.ToList();
        (double A, double D) sol = (med, double.NaN);
        double rms = 0;
        for (int pass = 0; pass < 4; pass++)
        {
            sol = Line(use);
            double Res((double DiffHz, double SlopeHzS) p) => p.DiffHz - sol.A + (double.IsNaN(sol.D) ? 0 : sol.D * p.SlopeHzS);
            // via i punti di un altro segnale: oltre 4 volte lo scarto mediano (almeno 20 Hz)
            double mad = Math.Max(5, Median(points.Select(p => Math.Abs(Res(p)))) * 1.48);
            use = points.Where(p => Math.Abs(Res(p)) <= 4 * mad).ToList();
            if (use.Count < 5) return null;
            rms = Math.Sqrt(use.Average(p => Res(p) * Res(p)));
        }
        return new DriftFit(sol.A, sol.D, rms, use.Count);
    }

    // misura(t) = curva(t − ritardo) + scarto  ⇒  differenza = scarto − ritardo · pendenza
    private static (double A, double D) Line(List<(double DiffHz, double SlopeHzS)> p)
    {
        double mx = p.Average(q => q.SlopeHzS), my = p.Average(q => q.DiffHz);
        double sxx = p.Sum(q => (q.SlopeHzS - mx) * (q.SlopeHzS - mx)), sxy = p.Sum(q => (q.SlopeHzS - mx) * (q.DiffHz - my));
        // servono almeno 5 Hz/s di variazione della pendenza, altrimenti ritardo e scarto si confondono
        if (Math.Sqrt(sxx / p.Count) < 5) return (Median(p.Select(q => q.DiffHz)), double.NaN);
        double k = sxy / sxx;
        return (my - k * mx, -k);
    }

    private static double Median(IEnumerable<double> v)
    {
        var a = v.Order().ToArray();
        return a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2;
    }
}
