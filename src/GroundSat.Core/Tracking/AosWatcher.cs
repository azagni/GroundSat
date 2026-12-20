// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Tracking;

/// <summary>
/// Riconosce l'acquisizione (AOS) del satellite seguito, per il segnale acustico: scatta una volta sola
/// quando l'elevazione sale sopra la minima, ma solo se il satellite era stato visto sotto la soglia
/// (meno un margine) da quando lo si segue. Quindi non suona:
/// all'avvio o al cambio di satellite con il satellite già in vista; nei passaggi radenti che oscillano
/// attorno alla soglia (serve ridiscendere di <see cref="HysteresisDeg"/>); in tempo simulato, dove i salti
/// avanti e indietro darebbero falsi AOS (al ritorno al tempo reale si riparte da capo).
/// </summary>
public sealed class AosWatcher
{
    /// <summary>Discesa sotto la soglia che riarma il segnale.</summary>
    public const double HysteresisDeg = 0.5;

    private int? _norad;
    private double _minEl = double.NaN;
    private bool _armed;

    /// <summary>Nuova posizione del satellite seguito; true quando va suonato il segnale di AOS.</summary>
    public bool Update(int norad, double elDeg, double minElDeg, bool realTime)
    {
        if (!realTime || norad != _norad || minElDeg != _minEl)
        {
            // si riparte: armato solo se ora il satellite è chiaramente sotto la soglia
            _norad = realTime ? norad : null;
            _minEl = minElDeg;
            _armed = realTime && elDeg < minElDeg - HysteresisDeg;
            return false;
        }
        if (elDeg < minElDeg - HysteresisDeg) { _armed = true; return false; }
        if (_armed && elDeg > minElDeg) { _armed = false; return true; }
        return false;
    }

    /// <summary>Dimentica lo stato (satellite non più seguito o non propagabile).</summary>
    public void Reset() { _norad = null; _armed = false; }
}
