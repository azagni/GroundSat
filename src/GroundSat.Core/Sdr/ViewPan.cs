// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Sdr;

/// <summary>
/// Spostamento a mano del riquadro della cascata (trascinando la scala delle frequenze): dove può andare il riquadro e
/// quando la sorgente va risintonizzata perché lo copra. Tutto in Hz.
/// </summary>
public static class ViewPan
{
    /// <summary>La frequenza ascoltata resta entro questa frazione dell'ampiezza dal centro del riquadro.</summary>
    public const double Edge = 0.45;
    /// <summary>
    /// Banda piatta della sorgente ai due lati del centro, in frazione della velocità. Misurata su un Airspy R2 a 2,5 MS/s:
    /// il filtro IF del tuner comincia a tagliare a +0,7 MHz, ben prima del bordo della banda campionata (1,25 MHz).
    /// </summary>
    public const double Flat = 0.27;
    private const double DcGuard = 0.01;                     // distanza della frequenza ascoltata dalla riga in continua

    /// <summary>Riquadro più vicino a quello chiesto che contiene ancora la frequenza ascoltata.</summary>
    public static double Limit(double wantedHz, double rxHz, double spanHz, double rate) =>
        Math.Clamp(wantedHz, rxHz - Reach(spanHz, rate), rxHz + Reach(spanHz, rate));

    /// <summary>Frequenza ascoltata portata dietro dal riquadro: ferma finché ci sta.</summary>
    public static double Carry(double rxHz, double frameHz, double spanHz, double rate) =>
        Math.Clamp(rxHz, frameHz - Reach(spanHz, rate), frameHz + Reach(spanHz, rate));

    /// <summary>Distanza massima dal centro: dentro la finestra e, se è larga, dentro la banda piatta della sorgente.</summary>
    private static double Reach(double spanHz, double rate) => Math.Min(Edge * spanHz, Flat * rate);

    /// <summary>
    /// Centro da dare alla sorgente per coprire il riquadro e la frequenza ascoltata, multiplo di 1 kHz; se quello attuale va
    /// bene resta lui (risintonizzare costa un buco nel segnale).
    /// </summary>
    public static long Center(double frameHz, double spanHz, double rxHz, double rate, long current)
    {
        double guard = DcGuard * rate;
        if (spanHz + 4 * guard > 2 * Flat * rate)
        {
            // finestra larga quanto la banda piatta o più: il centro è quello del riquadro, scostato quanto basta dalla frequenza ascoltata
            double c = Math.Abs(rxHz - frameHz) >= guard ? frameHz : rxHz + (frameHz > rxHz ? guard : -guard);
            return Khz(c);
        }
        double lo = Math.Max(frameHz + spanHz / 2 - Flat * rate, rxHz - Edge * rate);
        double hi = Math.Min(frameHz - spanHz / 2 + Flat * rate, rxHz + Edge * rate);
        if (current >= lo && current <= hi && Math.Abs(rxHz - current) >= guard) return current;
        double want = Math.Clamp(rxHz - 0.1 * rate, lo, hi);
        if (Math.Abs(rxHz - want) < guard) want = rxHz - guard >= lo ? rxHz - guard : rxHz + guard;
        return Khz(want);
    }

    private static long Khz(double hz) => (long)(Math.Round(hz / 1000) * 1000);
}
