// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Tracking;

/// <summary>Banda di downlink del filtro dei passaggi, estremi compresi. Il codice si salva nelle impostazioni.</summary>
public sealed record DownlinkBand(string Code, string Range, double LowHz, double HighHz)
{
    /// <summary>La divisione voluta da I2KBD: fra una banda e l'altra restano fuori, per esempio, 400 MHz e 8 GHz.</summary>
    public static readonly IReadOnlyList<DownlinkBand> All =
    [
        new("HF", "sotto 30 MHz", 0, 30e6),
        new("VHF", "136–146 MHz", 136e6, 146e6),
        new("UHF", "430–440 MHz", 430e6, 440e6),
        new("SHF", "1–3 GHz", 1e9, 3e9),
        new("X", "10–11 GHz", 10e9, 11e9),
    ];

    /// <summary>Un transponder conta se la sua banda passante tocca questa, anche solo in parte.</summary>
    public bool Contains(Transmitter t)
    {
        if (t.DownlinkLow is not (> 0 and double low)) return false;
        double high = t.DownlinkHigh is double h && h > low ? h : low;
        return low <= HighHz && high >= LowHz;
    }

    /// <summary>
    /// Il tratto da mostrare a SDR fermo: largo quanto l'SDR riceve in una volta, attorno al satellite scelto. In UHF mai oltre il
    /// segmento satellitare, 435–438 MHz. SHF e X, dove l'SDR da solo non arriva, si vedono per intero.
    /// </summary>
    /// <param name="sdrHz">Larghezza ricevuta dall'SDR.</param>
    /// <param name="aroundHz">Downlink scelto; fuori dalla banda, o nullo, si parte da dove stanno di solito i satelliti.</param>
    public (double LowHz, double HighHz) Window(double sdrHz, double? aroundHz)
    {
        if (LowHz >= 1e9) return (LowHz, HighHz);
        var (low, high, home) = Code switch
        {
            "UHF" => (435e6, 438e6, 436.5e6),
            "VHF" => (LowHz, HighHz, 145.9e6),
            _ => (LowHz, HighHz, 29.4e6),
        };
        double width = Math.Clamp(sdrHz, 1e5, high - low);
        double centre = aroundHz is double f && f >= LowHz && f <= HighHz ? f : home;
        double from = Math.Clamp(centre - width / 2, low, high - width);
        return (from, from + width);
    }

    /// <summary>true se almeno un trasmettitore attivo scende in una delle bande; senza bande scelte passano tutti.</summary>
    public static bool Passes(IReadOnlyCollection<string> codes, IEnumerable<Transmitter> transmitters)
    {
        var bands = All.Where(b => codes.Contains(b.Code)).ToList();
        return bands.Count == 0 || transmitters.Any(t => t.IsActive && bands.Any(b => b.Contains(t)));
    }
}
