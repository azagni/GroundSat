// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Rotator;

/// <summary>Caratteristiche del rotore e regole di inseguimento.</summary>
public sealed record RotatorConfig
{
    /// <summary>Il rotore muove anche l'elevazione (ERC-M, G-5500…); falso per l'ARCO solo azimut.</summary>
    public bool HasElevation { get; init; }
    /// <summary>Corsa dell'azimut: 0–360, o fino a 450 con la sovrapposizione oltre il Nord.</summary>
    public double MinAzDeg { get; init; }
    public double MaxAzDeg { get; init; } = 360;
    public double MaxElDeg { get; init; } = 90;
    /// <summary>Si muove solo se l'errore supera questa soglia (°).</summary>
    public double ToleranceDeg { get; init; } = 3;
    /// <summary>Minuti prima dell'AOS in cui ci si porta sull'azimut di levata.</summary>
    public double PrepositionMinutes { get; init; } = 2;
}

/// <summary>Comando deciso dall'inseguitore.</summary>
public readonly record struct RotatorTarget(double AzDeg, double? ElDeg, string Reason);

/// <summary>
/// Decide dove puntare: durante il passaggio sul satellite, prima dell'AOS sull'azimut di levata,
/// sempre dentro la corsa del rotore. Per tutto il passaggio si sceglie una sola rappresentazione
/// dell'azimut (a, a+360) così che il percorso stia nella corsa senza giri completi a metà.
/// </summary>
public sealed class RotatorTracker(RotatorConfig cfg)
{
    public RotatorConfig Config { get; set; } = cfg;

    // finestra d'azimut (già nella rappresentazione scelta) del passaggio in corso
    private double _winLo = double.NaN, _winHi = double.NaN;
    private object? _passKey;

    /// <summary>
    /// Pianifica un passaggio: percorso d'azimut reso continuo e spostato di k·360° in modo da stare
    /// tutto nella corsa (a parità, il più vicino alla posizione attuale). Restituisce gli estremi.
    /// </summary>
    public static (double Lo, double Hi) PlanWindow(IReadOnlyList<double> azPathDeg, RotatorConfig c, double currentAz)
    {
        var path = Unwrap(azPathDeg);
        double best = 0, bestScore = double.MaxValue;
        for (int k = -2; k <= 2; k++)
        {
            double s = k * 360;
            double lo = path.Min() + s, hi = path.Max() + s;
            // gradi fuori corsa, poi distanza del punto di partenza dalla posizione attuale
            double outside = Math.Max(0, c.MinAzDeg - lo) + Math.Max(0, hi - c.MaxAzDeg);
            double score = outside * 1000 + Math.Abs(path[0] + s - currentAz);
            if (score < bestScore) { bestScore = score; best = s; }
        }
        return (path.Min() + best, path.Max() + best);
    }

    /// <summary>Percorso reso continuo (senza salti di 360°).</summary>
    public static List<double> Unwrap(IReadOnlyList<double> az)
    {
        var o = new List<double>(az.Count) { az[0] };
        for (int i = 1; i < az.Count; i++)
        {
            double d = az[i] - az[i - 1];
            d -= 360 * Math.Round(d / 360);
            o.Add(o[^1] + d);
        }
        return o;
    }

    /// <summary>Riporta un azimut nella corsa, preferendo la rappresentazione vicina a <paramref name="near"/>.</summary>
    public double IntoTravel(double az, double near)
    {
        double best = double.NaN, bestD = double.MaxValue;
        for (int k = -1; k <= 2; k++)
        {
            double a = az + k * 360;
            if (a < Config.MinAzDeg - 1e-9 || a > Config.MaxAzDeg + 1e-9) continue;
            double d = Math.Abs(a - near);
            if (d < bestD) { bestD = d; best = a; }
        }
        if (!double.IsNaN(best)) return best;
        double n = ((az % 360) + 360) % 360;
        return Math.Clamp(n, Config.MinAzDeg, Config.MaxAzDeg);
    }

    /// <summary>
    /// Bersaglio per l'istante attuale.
    /// </summary>
    /// <param name="satAz">Azimut del satellite ora.</param>
    /// <param name="satEl">Elevazione del satellite ora.</param>
    /// <param name="minEl">Elevazione minima di lavoro.</param>
    /// <param name="passKey">Identifica il passaggio (cambia → si ricalcola lo spostamento).</param>
    /// <param name="passAzPath">Azimut lungo il passaggio, dall'AOS al LOS (anche vuoto).</param>
    /// <param name="aos">AOS del passaggio (prossimo o in corso).</param>
    /// <param name="now">Istante attuale.</param>
    /// <param name="current">Posizione letta dal rotore.</param>
    public RotatorTarget? Target(double satAz, double satEl, double minEl, object? passKey,
                                 IReadOnlyList<double> passAzPath, DateTime? aos, DateTime now, RotatorPosition current)
    {
        if (!Equals(passKey, _passKey))
        {
            _passKey = passKey;
            (_winLo, _winHi) = passAzPath.Count > 0 ? PlanWindow(passAzPath, Config, current.AzDeg) : (double.NaN, double.NaN);
        }

        double az, el;
        string why;
        if (satEl > minEl)
        {
            az = satAz; el = satEl; why = "inseguimento";
        }
        else if (aos is DateTime a && a > now && (a - now).TotalMinutes <= Config.PrepositionMinutes && passAzPath.Count > 0)
        {
            az = passAzPath[0]; el = 0; why = "attesa AOS";
        }
        else return null;

        // la rappresentazione (az + k·360) che cade nella finestra del passaggio, se è nella corsa
        double azCmd = double.NaN;
        if (!double.IsNaN(_winLo))
            for (int k = -2; k <= 2 && double.IsNaN(azCmd); k++)
            {
                double c = az + k * 360;
                if (c >= _winLo - 1 && c <= _winHi + 1 && c >= Config.MinAzDeg - 1e-9 && c <= Config.MaxAzDeg + 1e-9) azCmd = c;
            }
        if (double.IsNaN(azCmd)) azCmd = IntoTravel(az, current.AzDeg);
        double? elCmd = Config.HasElevation ? Math.Clamp(el, 0, Config.MaxElDeg) : null;

        bool azOff = Math.Abs(azCmd - current.AzDeg) > Config.ToleranceDeg;
        bool elOff = elCmd is double e && current.ElDeg is double ce && Math.Abs(e - ce) > Config.ToleranceDeg;
        return azOff || elOff ? new RotatorTarget(azCmd, elCmd, why) : null;
    }
}
