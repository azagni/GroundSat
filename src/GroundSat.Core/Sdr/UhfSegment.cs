// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Sdr;

/// <summary>
/// Vista larga in UHF: i satelliti stanno fra 435 e 438 MHz, e la banda dell'SDR non si spreca fuori di lì. Vicino a 435 MHz la
/// finestra comincia da 435 e quello che avanza va verso l'alto.
/// </summary>
public static class UhfSegment
{
    public const double LowHz = 435e6, HighHz = 438e6, WidthHz = HighHz - LowHz;

    private const double Reach = ViewPan.Flat;               // il satellite sta entro la parte piatta
    private const double DcGuard = 0.04;                     // e lontano dalla riga in continua
    private const double Doppler = 15_000;

    public static bool Has(double hz) => hz is >= LowHz and <= HighHz;

    /// <summary>Sintonia dell'SDR per vedere più segmento possibile, con il satellite ricevuto bene.</summary>
    public static long Centre(double satHz, double fs)
    {
        double c = fs < WidthHz
            ? Math.Clamp(satHz - 0.1 * fs, LowHz + fs / 2, HighHz - fs / 2)
            : Math.Min(LowHz + fs / 2, HighHz + 100_000);    // se si può, la riga in continua resta fuori dal segmento
        c = Math.Clamp(c, satHz - Reach * fs, satHz + Reach * fs);
        if (Math.Abs(c - satHz) < DcGuard * fs) c = satHz + DcGuard * fs;
        return (long)Math.Round(c / 1000) * 1000;
    }

    /// <summary>Quello che si riceve del segmento con questa sintonia; un satellite proprio sul bordo ha il posto per il Doppler.</summary>
    public static (double LowHz, double HighHz) Seen(double satHz, double centreHz, double fs) =>
        (Math.Max(Math.Min(LowHz, satHz - Doppler), centreHz - fs / 2), Math.Min(Math.Max(HighHz, satHz + Doppler), centreHz + fs / 2));

    /// <summary>Riquadro largo <paramref name="spanHz"/> (0 = tutto) il più vicino a quello voluto, senza uscire da ciò che si riceve.</summary>
    public static (double CentreHz, double SpanHz) View(double wantedHz, double spanHz, double satHz, double centreHz, double fs)
    {
        var (low, high) = Seen(satHz, centreHz, fs);
        if (high - low < 1000) return (centreHz, fs);        // sintonia ancora da spostare
        return spanHz <= 0 || spanHz >= high - low ? ((low + high) / 2, high - low)
            : (Math.Clamp(wantedHz, low + spanHz / 2, high - spanHz / 2), spanHz);
    }
}
