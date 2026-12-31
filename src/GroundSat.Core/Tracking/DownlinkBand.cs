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

    /// <summary>Una frequenza comoda da cui cominciare a esplorare la banda.</summary>
    public double HomeHz => Code switch { "HF" => 29.4e6, "VHF" => 145.825e6, "UHF" => 435.9e6, _ => (LowHz + HighHz) / 2 };

    public bool Holds(double hz) => hz >= LowHz && hz <= HighHz;

    /// <summary>Il tratto dove stanno i satelliti: in UHF 435–438 MHz, altrove tutta la banda.</summary>
    public (double LowHz, double HighHz) Extent => Code == "UHF" ? (UhfSegment.LowHz, UhfSegment.HighHz) : (LowHz, HighHz);

    /// <summary>true se la frequenza cade in <see cref="Extent"/>; un NaN no.</summary>
    public bool InView(double hz) => hz >= Extent.LowHz && hz <= Extent.HighHz;

    /// <summary>Sintonia ferma per vedere più banda possibile attorno a una frequenza, che resta fuori dalla riga in continua.</summary>
    public long Centre(double hz, double fs)
    {
        if (Code == "UHF") return UhfSegment.Centre(Math.Clamp(hz, UhfSegment.LowHz, UhfSegment.HighHz), fs);
        var (low, high) = Window(fs, hz);
        double c = Math.Clamp((low + high) / 2, hz - 0.4 * fs, hz + 0.4 * fs);
        if (Math.Abs(hz - c) < 0.02 * fs) c = hz - 0.04 * fs;
        return (long)Math.Round(c / 1000) * 1000;
    }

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
