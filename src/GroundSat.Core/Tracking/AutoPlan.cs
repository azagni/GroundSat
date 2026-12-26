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
    /// Trasmettitore da ascoltare: quello scelto dall'operatore, se è attivo e non è un transponder largo; poi uno a frequenza
    /// singola, poi qualsiasi altro. Di un satellite con un transponder largo si prende il suo beacon: in CW se c'è, e il più
    /// vicino al transponder (RS-44 ha anche due trasmettitori di servizio più in basso). Null se nessuno è attivo nel campo dell'SDR.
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
        var wide = chosen is not null && Wide(chosen) ? chosen : ok.FirstOrDefault(Wide);
        var single = ok.Where(t => !t.IsTransponder);
        if (wide is not null)
            single = single.OrderBy(t => t.Mode == "CW" ? 0 : 1)
                           .ThenBy(t => Math.Abs(t.DownlinkHz!.Value - Math.Clamp(t.DownlinkHz.Value, (double)wide.DownlinkLow!, (double)wide.DownlinkHigh!)));
        return chosen is not null && !Wide(chosen) ? chosen
            : single.FirstOrDefault() ?? ok.FirstOrDefault(t => !Wide(t)) ?? chosen ?? ok.FirstOrDefault();
    }

    /// <summary>
    /// Passaggi scelti, in ordine di tempo. Fra due che si sovrappongono resta quello con l'elevazione massima più alta;
    /// <paramref name="running"/>, i passaggi in ascolto adesso, non si interrompono mai.
    /// </summary>
    public static List<AutoPass> Build(IEnumerable<AutoPass> passes, DateTime utc, double minMaxElDeg, params IReadOnlyCollection<SatPass> running)
    {
        var kept = new List<AutoPass>();
        foreach (var p in passes.Where(p => p.Pass.Los - utc >= MinLeft && p.Pass.MaxElDeg >= minMaxElDeg)
                                .OrderByDescending(p => p.Pass.MaxElDeg).ThenBy(p => p.Pass.Aos))
        {
            if (running.Any(r => Overlap(p.Pass, r))) continue;
            if (!kept.Any(k => Overlap(k.Pass, p.Pass))) kept.Add(p);
        }
        return kept.OrderBy(p => p.Pass.Aos).ToList();
    }

    /// <summary>Gruppi che al più si alternano: con di più, a ognuno resterebbero pochi minuti.</summary>
    public const int MaxGroups = 4;

    /// <summary>
    /// Come <see cref="Build"/>, ma i passaggi che si sovrappongono restano tutti: si ricevono insieme o a turno. Solo quando
    /// i turni sarebbero più di <see cref="MaxGroups"/> cadono i più bassi. Quelli già in ascolto contano e non si ripetono.
    /// Con una finestra fissa non ci sono turni: restano quelli che ci stanno.
    /// </summary>
    public static List<AutoPass> BuildShared(IEnumerable<AutoPass> passes, DateTime utc, double minMaxElDeg, double sampleRate,
                                             IReadOnlyCollection<AutoPass> running, FixedWindow? window = null)
    {
        var kept = new List<AutoPass>(running);
        foreach (var p in passes.Where(p => p.Pass.Los - utc >= MinLeft && p.Pass.MaxElDeg >= minMaxElDeg)
                                .OrderByDescending(p => p.Pass.MaxElDeg).ThenBy(p => p.Pass.Aos))
        {
            if (running.Any(r => r.Pass.Satellite == p.Pass.Satellite && r.Tx.Uuid == p.Tx.Uuid && Overlap(r.Pass, p.Pass))) continue;
            if (window is not null ? window.Hears(ListenWindow.Hz(p))
                : ListenWindow.Groups([.. Together(p, kept), p], sampleRate).Count <= MaxGroups) kept.Add(p);
        }
        return kept.Skip(running.Count).OrderBy(p => p.Pass.Aos).ToList();
    }

    /// <summary>Passaggi della lista che si sovrappongono a <paramref name="p"/>, lui escluso.</summary>
    public static List<AutoPass> Together(AutoPass p, IEnumerable<AutoPass> all) =>
        all.Where(k => !ReferenceEquals(k, p) && k.Pass.Aos < p.Pass.Los && p.Pass.Aos < k.Pass.Los).ToList();

    private static bool Overlap(SatPass a, SatPass b) => a.Aos < b.Los + Gap && b.Aos < a.Los + Gap;
}
