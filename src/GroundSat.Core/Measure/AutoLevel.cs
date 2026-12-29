// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Measure;

/// <summary>
/// Cerca il passo di guadagno che porta il rumore a un livello giusto per l'ADC: abbastanza alto da coprire il rumore di
/// quantizzazione, abbastanza basso da lasciare spazio al Sole. Trovato quello, il guadagno non si tocca più.
/// </summary>
/// <param name="targetDb">Livello voluto (dBFS).</param>
/// <param name="maxStep">Passo più alto della sorgente.</param>
public sealed class AutoLevel(double targetDb, int start, int maxStep = 21)
{
    public const double ToleranceDb = 2.5;
    private const double StepDb = 2.5;                       // quanto vale all'incirca un passo
    private const int MaxTries = 12;

    private int _low = -1, _high = maxStep + 1, _tries;      // passi già visti troppo bassi e troppo alti

    public int Step { get; private set; } = Math.Clamp(start, 0, maxStep);
    public bool Done { get; private set; }

    /// <summary>Livello letto con <see cref="Step"/>. Vero se il passo è cambiato e va dato all'SDR.</summary>
    public bool Add(double inputDb, double clipped)
    {
        if (Done) return false;
        double err = clipped > 1e-5 ? Math.Min(targetDb - inputDb, -2 * StepDb) : targetDb - inputDb;
        if (Math.Abs(err) <= ToleranceDb || ++_tries >= MaxTries) { Done = true; return false; }
        if (err > 0) _low = Math.Max(_low, Step); else _high = Math.Min(_high, Step);
        int next;
        if (_high - _low <= 1)                               // fra due passi vicini, il più basso: non satura
        {
            Done = true;
            next = Math.Max(0, _low);
        }
        else
        {
            next = Step + Math.Sign(err) * Math.Clamp((int)Math.Round(Math.Abs(err) / StepDb), 1, 6);
            next = Math.Clamp(next, _low + 1, _high - 1);
        }
        bool changed = next != Step;
        Step = next;
        return changed;
    }
}
