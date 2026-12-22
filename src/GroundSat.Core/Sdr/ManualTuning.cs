// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Text.RegularExpressions;

namespace GroundSat.Core.Sdr;

/// <summary>Sintonia a mano del ricevitore: frequenza scritta dall'operatore e passi della rotella.</summary>
public static partial class ManualTuning
{
    /// <summary>Campo dell'Airspy R2/Mini, con il margine per il centro spostato di un decimo di banda.</summary>
    public const double MinHz = 25e6, MaxHz = 1700e6;

    [GeneratedRegex(@"^([0-9][0-9.,\s]*)(mhz|khz|hz|m|k)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();

    /// <summary>
    /// Legge una frequenza in MHz, kHz o Hz. Senza unità la decide la grandezza, che nel campo ricevibile non è
    /// ambigua: 144,8 · 144.800 · 144.800,00 · 144800 · 144800000 sono la stessa frequenza.
    /// </summary>
    public static bool TryParse(string? text, out double hz)
    {
        hz = 0;
        var m = Pattern().Match((text ?? "").Trim());
        if (!m.Success) return false;
        string s = Regex.Replace(m.Groups[1].Value, @"\s", "");
        int dot = s.LastIndexOf('.'), comma = s.LastIndexOf(',');
        // l'ultimo separatore è quello decimale, a meno che si ripeta (145.900.000: migliaia)
        char dec = dot > comma ? '.' : ',';
        if (s.Count(c => c == dec) > 1)
        {
            if (dot >= 0 && comma >= 0) return false;
            s = s.Replace(".", "").Replace(",", "");
        }
        else s = s.Replace(dec == '.' ? "," : ".", "").Replace(dec, '.');
        if (!double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double v)) return false;
        double[] units = m.Groups[2].Value.ToLowerInvariant() switch
        {
            "mhz" or "m" => [1e6],
            "khz" or "k" => [1e3],
            "hz" => [1],
            _ => [1e6, 1e3, 1],
        };
        foreach (double u in units)
            if (v * u is >= MinHz and <= MaxHz) { hz = Math.Round(v * u); return true; }
        return false;
    }

    /// <summary>Passo della rotella: 10 Hz (FM 1 kHz), ×10 con Maiusc, ×100 con Ctrl.</summary>
    public static double StepHz(bool fm, bool shift, bool ctrl) => (fm ? 1000 : 10) * (ctrl ? 100 : shift ? 10 : 1);

    /// <summary>Uno scatto della rotella: il prossimo multiplo del passo nel verso dato, dentro il campo.</summary>
    public static double Next(double hz, int dir, double step)
    {
        double q = hz / step;
        double n = dir > 0 ? Math.Floor(q + 1e-9) + 1 : Math.Ceiling(q - 1e-9) - 1;
        return Math.Clamp(n * step, MinHz, MaxHz);
    }
}
