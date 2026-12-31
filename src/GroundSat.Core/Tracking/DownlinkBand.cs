// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;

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
        double width = Math.Clamp(sdrHz, 1e5, HighHz - LowHz);
        if (Code == "UHF")
        {
            // lo stesso tratto che si vedrà accendendo l'SDR
            double sat = aroundHz is double u && u >= LowHz && u <= HighHz ? Math.Clamp(u, UhfSegment.LowHz, UhfSegment.HighHz) : 436.5e6;
            return UhfSegment.Seen(sat, UhfSegment.Centre(sat, width), width);
        }
        double centre = aroundHz is double f && f >= LowHz && f <= HighHz ? f : Code == "VHF" ? 145.9e6 : 29.4e6;
        double from = Math.Clamp(centre - width / 2, LowHz, HighHz - width);
        return (from, from + width);
    }

    /// <summary>true se il tratto tocca una delle bande scelte; senza bande scelte vanno bene tutti.</summary>
    public static bool Touches(IReadOnlyCollection<string> codes, double lowHz, double highHz)
    {
        var bands = All.Where(b => codes.Contains(b.Code)).ToList();
        return bands.Count == 0 || bands.Any(b => highHz >= b.LowHz && lowHz <= b.HighHz);
    }

    /// <summary>true se almeno un trasmettitore attivo scende in una delle bande; senza bande scelte passano tutti.</summary>
    public static bool Passes(IReadOnlyCollection<string> codes, IEnumerable<Transmitter> transmitters)
    {
        var bands = All.Where(b => codes.Contains(b.Code)).ToList();
        return bands.Count == 0 || transmitters.Any(t => t.IsActive && bands.Any(b => b.Contains(t)));
    }
}
