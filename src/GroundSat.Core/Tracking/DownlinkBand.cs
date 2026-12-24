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

    /// <summary>true se almeno un trasmettitore attivo scende in una delle bande; senza bande scelte passano tutti.</summary>
    public static bool Passes(IReadOnlyCollection<string> codes, IEnumerable<Transmitter> transmitters)
    {
        var bands = All.Where(b => codes.Contains(b.Code)).ToList();
        return bands.Count == 0 || transmitters.Any(t => t.IsActive && bands.Any(b => b.Contains(t)));
    }
}
