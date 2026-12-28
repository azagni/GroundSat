// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Sdr;

/// <summary>
/// Blocco di campioni I/Q in virgola mobile, interlacciati (I0, Q0, I1, Q1…), normalizzati a ±1.
/// Il buffer appartiene alla sorgente e vale solo durante la chiamata: chi lo vuole tenere lo copia.
/// </summary>
public delegate void IqHandler(ReadOnlySpan<float> iq, long droppedSamples);

/// <summary>
/// Una sorgente SDR qualsiasi: tutto il resto di GroundSat (waterfall, correzione Doppler,
/// decoder) lavora solo su questa interfaccia. Implementazioni: Airspy R2/Mini e RTL-SDR nativi;
/// poi SoapySDR, Pluto…
/// </summary>
public interface ISdrSource : IDisposable
{
    string Name { get; }
    /// <summary>Campioni I/Q al secondo.</summary>
    double SampleRate { get; }
    /// <summary>Frequenza centrale sintonizzata (Hz).</summary>
    long CenterHz { get; }
    bool Running { get; }
    void SetCenter(long hz);
    /// <summary>Errore del clock della sorgente in ppm (positivo = oscillatore veloce). La sorgente si
    /// sintonizza a <c>hz/(1+ppm·1e-6)</c> perché l'oscillatore reale cada su <see cref="CenterHz"/>.</summary>
    double PpmCorrection { get; set; }
    /// <summary>Guadagno in passi della sorgente (0…21: Airspy nel preset scelto, RTL-SDR lungo la tabella del tuner).</summary>
    void SetGain(int step);
    void Start(IqHandler handler);
    void Stop();
}

/// <summary>Correzione dell'errore del clock di un SDR.</summary>
public static class ClockCorrection
{
    /// <summary>Frequenza da chiedere all'hardware perché l'oscillatore, sbagliato di
    /// <paramref name="ppm"/>, cada esattamente su <paramref name="hz"/>.</summary>
    public static long HardwareHz(long hz, double ppm) => (long)Math.Round(hz / (1 + ppm * 1e-6));

    /// <summary>Errore in ppm dedotto da un segnale noto: frequenza vera e frequenza letta sulla cascata.</summary>
    public static double PpmFromReading(double trueHz, double shownHz) => (trueHz - shownHz) / trueHz * 1e6;
}
