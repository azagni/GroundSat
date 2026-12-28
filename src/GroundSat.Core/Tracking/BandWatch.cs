// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later
// Termini aggiuntivi, sezione 7(b) e 7(c) della licenza: vedi NOTICE.md / Additional terms: see NOTICE.md

using GroundSat.Core.Geo;

namespace GroundSat.Core.Tracking;

/// <summary>Quando arriva un satellite: già in vista, entro 10 minuti, entro un'ora.</summary>
public enum Arrival { InView, Soon, Hour }

/// <summary>Un satellite che passa a breve, con i suoi downlink attivi.</summary>
public sealed record WatchedPass(SatPass Pass, IReadOnlyList<Transmitter> Transmitters, double AosRangeRateKmS);

/// <summary>
/// Dove cade a terra un downlink, Doppler compreso; per un transponder <paramref name="LowHz"/> e
/// <paramref name="HighHz"/> sono gli estremi della banda passante, altrimenti coincidono.
/// </summary>
public sealed record BandSignal(SatPass Pass, Transmitter Tx, Arrival Arrival, double LowHz, double HighHz)
{
    public double CenterHz => (LowHz + HighHz) / 2;
    public TrackedSatellite Satellite => Pass.Satellite;
}

/// <summary>I satelliti dell'intero catalogo in vista o in arrivo entro un'ora, con le frequenze a cui si ascoltano (Candidati).</summary>
public static class BandWatch
{
    public static readonly TimeSpan SoonSpan = TimeSpan.FromMinutes(10), Horizon = TimeSpan.FromHours(1);
    /// <summary>Trasmettitori dello stesso satellite più vicini di così (modi diversi sulla stessa frequenza) sono una linea sola.</summary>
    public const double SameHz = 1000;
    private const double MaxDoppler = 30e-6;

    /// <summary>Passaggi che toccano l'intervallo. I TLE troppo vecchi (satelliti rientrati o persi) non contano.</summary>
    public static List<WatchedPass> Find(IEnumerable<TrackedSatellite> sats, TransmitterDb db, GeoPoint qth, DateTime utc,
                                         TimeSpan span, double minElDeg = 0) =>
         sats.AsParallel().WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount / 2, 1, 4)).SelectMany(sat =>
        {
            var found = new List<WatchedPass>();
            if (Math.Abs((utc - sat.Tle.EpochUtc).TotalDays) > SatIdentifier.MaxTleAgeDays) return found;
            var tx = Distinct(db.ForSatellite(sat.NoradId).Where(t => t.IsActive && t.DownlinkLow > 0));
            if (tx.Count == 0) return found;
            foreach (var p in PassPredictor.Predict(sat, qth, utc, span, minElDeg))
                if (sat.Compute(p.Aos, qth) is { } st) found.Add(new WatchedPass(p, tx, st.Look.RangeRateKmS));
            return found;
        }).OrderBy(w => w.Pass.Aos).ToList();

    /// <summary>
    /// Le linee di questo istante, prima chi è in vista. Chi deve ancora sorgere è messo dove comparirà: con il Doppler
    /// dell'AOS, non con quello che avrebbe adesso sotto l'orizzonte. Fuori dalla finestra di frequenze il Doppler non
    /// serve e non si calcola (in tutto il catalogo sono centinaia di satelliti, due volte al secondo).
    /// </summary>
    public static List<BandSignal> Signals(IEnumerable<WatchedPass> passes, IReadOnlyCollection<string> bands, GeoPoint qth, DateTime utc,
                                           double fromHz = 0, double toHz = double.MaxValue)
    {
        var chosen = DownlinkBand.All.Where(b => bands.Contains(b.Code)).ToList();
        var list = new List<BandSignal>();
        var seen = new HashSet<int>();
        foreach (var w in passes.OrderBy(w => w.Pass.Aos))
        {
            var p = w.Pass;
            if (p.Los < utc || p.Aos - utc > Horizon || !seen.Add(p.Satellite.NoradId)) continue;
            var a = p.Aos <= utc ? Arrival.InView : p.Aos - utc <= SoonSpan ? Arrival.Soon : Arrival.Hour;
            var tx = chosen.Count == 0 ? w.Transmitters : w.Transmitters.Where(t => chosen.Any(b => b.Contains(t))).ToList();
            if (tx.Count == 0) continue;
            double rate = w.AosRangeRateKmS;
            if (a == Arrival.InView && tx.Any(t => Math.Max(t.DownlinkLow!.Value, t.DownlinkHigh ?? 0) * (1 + MaxDoppler) >= fromHz
                                                   && t.DownlinkLow.Value * (1 - MaxDoppler) <= toHz))
            {
                if (p.Satellite.Compute(utc, qth) is not { } st) continue;
                rate = st.Look.RangeRateKmS;
            }
            foreach (var t in tx)
            {
                double lo = t.DownlinkLow!.Value, hi = t.IsTransponder ? Math.Max(lo, t.DownlinkHigh ?? lo) : lo;
                list.Add(new BandSignal(p, t, a, Doppler.Downlink(lo, rate), Doppler.Downlink(hi, rate)));
            }
        }
        return list.OrderBy(s => s.Arrival).ThenBy(s => s.Pass.Aos).ToList();
    }

    /// <summary>Certi trasmettitori in catalogo sono «transponder» ma hanno una sola frequenza.</summary>
    private static bool HasBand(Transmitter t) => t.IsTransponder && t.DownlinkHigh > t.DownlinkLow;

    private static List<Transmitter> Distinct(IEnumerable<Transmitter> all)
    {
        var kept = new List<Transmitter>();
        foreach (var t in all.OrderBy(t => t.DownlinkLow))
            if (!kept.Any(k => HasBand(k) == HasBand(t) && Math.Abs(k.DownlinkLow!.Value - t.DownlinkLow!.Value) < SameHz)) kept.Add(t);
        return kept;
    }
}
