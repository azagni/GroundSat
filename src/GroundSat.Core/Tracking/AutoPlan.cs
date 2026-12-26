// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Tracking;

/// <summary>Un passaggio da ascoltare da soli, con il trasmettitore su cui sintonizzarsi.</summary>
public sealed record AutoPass(SatPass Pass, Transmitter Tx);

/// <summary>Coda dell'ascolto automatico: un passaggio per volta, il più alto vince.</summary>
public static class AutoPlan
{
    /// <summary>Tempo lasciato fra un passaggio e il successivo.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromSeconds(5);
    /// <summary>Un transponder più largo di così non sta nel waterfall: meglio il beacon.</summary>
    public const double WideHz = 30_000;
    /// <summary>Un passaggio che sta per finire non si comincia, e non toglie il posto agli altri.</summary>
    public static readonly TimeSpan MinLeft = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Trasmettitore da ascoltare: quello scelto dall'operatore, se è attivo e non è un transponder largo; poi il primo a
    /// frequenza singola (il beacon), poi qualsiasi altro. Null se nessuno è attivo nel campo dell'SDR.
    /// </summary>
    /// <param name="bands">Bande che la stazione riceve (<see cref="DownlinkBand"/>); vuoto = tutte.</param>
    public static Transmitter? PickTx(IEnumerable<Transmitter> all, string? chosenUuid, double minHz, double maxHz,
                                      IReadOnlyCollection<string>? bands = null)
    {
        var mine = DownlinkBand.All.Where(b => bands?.Contains(b.Code) == true).ToList();
        var ok = all.Where(t => t.IsActive && t.DownlinkHz is double hz && hz >= minHz && hz <= maxHz
                                && (mine.Count == 0 || mine.Any(b => hz >= b.LowHz && hz <= b.HighHz))).ToList();
        static bool Wide(Transmitter t) => t.DownlinkHigh - t.DownlinkLow > WideHz;
        var chosen = ok.FirstOrDefault(t => t.Uuid == chosenUuid);
        return chosen is not null && !Wide(chosen) ? chosen
            : ok.FirstOrDefault(t => !t.IsTransponder) ?? ok.FirstOrDefault(t => !Wide(t)) ?? chosen ?? ok.FirstOrDefault();
    }

    /// <summary>
    /// Passaggi scelti, in ordine di tempo. Fra due che si sovrappongono resta quello con l'elevazione massima più alta;
    /// <paramref name="running"/>, il passaggio in ascolto adesso, non si interrompe mai.
    /// </summary>
    public static List<AutoPass> Build(IEnumerable<AutoPass> passes, DateTime utc, double minMaxElDeg, SatPass? running = null)
    {
        var kept = new List<AutoPass>();
        foreach (var p in passes.Where(p => p.Pass.Los - utc >= MinLeft && p.Pass.MaxElDeg >= minMaxElDeg)
                                .OrderByDescending(p => p.Pass.MaxElDeg).ThenBy(p => p.Pass.Aos))
        {
            if (running is not null && Overlap(p.Pass, running)) continue;
            if (!kept.Any(k => Overlap(k.Pass, p.Pass))) kept.Add(p);
        }
        return kept.OrderBy(p => p.Pass.Aos).ToList();
    }

    private static bool Overlap(SatPass a, SatPass b) => a.Aos < b.Los + Gap && b.Aos < a.Los + Gap;
}
