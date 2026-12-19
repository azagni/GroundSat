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
/// decoder) lavora solo su questa interfaccia. Prima implementazione: Airspy R2/Mini nativo;
/// poi SoapySDR, RTL-SDR, Pluto…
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
    /// <summary>Guadagno in passi della sorgente (Airspy: 0…21 del preset scelto).</summary>
    void SetGain(int step);
    void Start(IqHandler handler);
    void Stop();
}
