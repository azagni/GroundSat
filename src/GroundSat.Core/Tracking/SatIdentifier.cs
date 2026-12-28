// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later
// Termini aggiuntivi, sezione 7(b) e 7(c) della licenza: vedi NOTICE.md / Additional terms: see NOTICE.md

using GroundSat.Core.Geo;

namespace GroundSat.Core.Tracking;

/// <summary>Quanto è credibile un candidato.</summary>
public enum IdVerdict { Weak, Possible, Likely, Strong }

/// <summary>Un satellite che può aver prodotto il segnale ascoltato.</summary>
public sealed record IdCandidate(TrackedSatellite Satellite, Transmitter Tx, SatState State)
{
    /// <summary>Segnale ascoltato meno frequenza attesa, Doppler compreso (Hz); 0 dentro la banda di un transponder.</summary>
    public double DiffHz { get; init; }
    /// <summary>Dispersione delle misure attorno alla curva del satellite (Hz); NaN senza una traccia misurata.</summary>
    public double ShapeHz { get; init; } = double.NaN;
    /// <summary>Ritardo sul TLE che accorda meglio la curva (s); NaN se non si può ricavare.</summary>
    public double DelayS { get; init; } = double.NaN;
    public double TleAgeDays { get; init; }
    /// <summary>Trovato dalla sola curva Doppler: la frequenza non è fra quelle note del satellite, e il trasmettitore è fittizio.</summary>
    public bool OrbitOnly { get; init; }
    public IdVerdict Verdict { get; init; }
    /// <summary>Minore è meglio.</summary>
    internal double Score { get; init; }
}

/// <summary>
/// Identificazione di un segnale da ora e frequenza: i satelliti sopra l'orizzonte con un downlink che, spostato dal
/// Doppler, cade dove si è ascoltato. Con una traccia misurata nel tempo si confronta anche la forma della curva, che
/// distingue i satelliti sulla stessa frequenza.
/// </summary>
public static class SatIdentifier
{
    public const double MaxTleAgeDays = 14;
    /// <summary>Misure e secondi minimi perché la forma della curva dica qualcosa.</summary>
    public const int MinReadings = 6;
    public const double MinSpanS = 20;
    // oltre questo ritardo non è un TLE un po' vecchio, è un altro satellite
    private const double MaxDelayS = 10;

    /// <summary>Scarto ammesso: gli oscillatori di bordo e del ricevitore, più la sintonia a orecchio.</summary>
    public static double ToleranceHz(double hz) => 2000 + 15e-6 * hz;

    /// <summary>Candidati per un ascolto a un'ora e una frequenza.</summary>
    public static List<IdCandidate> Find(IEnumerable<TrackedSatellite> sats, TransmitterDb db, GeoPoint qth, DateTime utc, double hz, double? toleranceHz = null) =>
        Find(sats, db, qth, [(utc, hz)], toleranceHz);

    /// <summary>Candidati per una traccia (ora, frequenza assoluta ricevuta); con poche misure conta solo quella centrale.</summary>
    public static List<IdCandidate> Find(IEnumerable<TrackedSatellite> sats, TransmitterDb db, GeoPoint qth,
                                         IReadOnlyList<(DateTime Utc, double Hz)> track, double? toleranceHz = null)
    {
        var found = new List<IdCandidate>();
        if (track.Count == 0) return found;
        var pts = track.OrderBy(p => p.Utc).ToList();
        var mid = pts[pts.Count / 2];
        double tol = toleranceHz ?? ToleranceHz(mid.Hz);
        bool shape = pts.Count >= MinReadings && (pts[^1].Utc - pts[0].Utc).TotalSeconds >= MinSpanS;
        pts = shape ? Thin(pts) : [mid];
        // il Doppler più grande in orbita bassa è 27 ppm: fuori di qui non serve propagare
        double reach = tol + 27e-6 * mid.Hz;

        foreach (var sat in sats)
        {
            var near = db.ForSatellite(sat.NoradId).Where(t => t.DownlinkLow is double lo && mid.Hz > lo - reach
                                                            && mid.Hz < Math.Max(lo, t.DownlinkHigh ?? lo) + reach).ToList();
            if (near.Count == 0) continue;
            double age = Math.Abs((mid.Utc - sat.Tle.EpochUtc).TotalDays);
            if (age > MaxTleAgeDays) continue;
            if (sat.Compute(mid.Utc, qth) is not { } st || st.Look.ElDeg < -0.5) continue;

            IdCandidate? best = null;
            foreach (var tx in near)
            {
                double lo = tx.DownlinkLow!.Value, hi = tx.IsTransponder ? Math.Max(lo, tx.DownlinkHigh ?? lo) : lo;
                double sent = mid.Hz / Doppler.Downlink(1, st.Look.RangeRateKmS);      // riportata a bordo
                bool inside = tx.IsTransponder && sent >= lo && sent <= hi;
                double diff = inside ? 0 : sent < lo ? sent - lo : sent - hi;
                double sigma = double.NaN, delay = double.NaN;
                if (shape)
                {
                    if (Fit(sat, qth, pts, inside ? sent : diff < 0 ? lo : hi) is not var (off, d, s)) continue;
                    (sigma, delay) = (s, d);
                    if (!inside) diff = off;
                }
                if (Math.Abs(diff) > tol) continue;
                // un transponder accoglie qualunque frequenza della sua banda: vale meno di un beacon centrato
                double score = (inside ? 0.4 : Math.Abs(diff) / tol) + (tx.IsActive ? 0 : 1);
                if (shape) score += sigma / 20;
                if (best is null || score < best.Score)
                    best = new IdCandidate(sat, tx, st) { DiffHz = diff, ShapeHz = sigma, DelayS = delay, TleAgeDays = age, Score = score };
            }
            if (best is not null) found.Add(best);
        }
        found.Sort((a, b) => a.Score.CompareTo(b.Score));
        return Judge(found, pts, shape);
    }

    private static List<(DateTime Utc, double Hz)> Thin(List<(DateTime Utc, double Hz)> pts) =>
        pts.Count <= 90 ? pts : Enumerable.Range(0, 90).Select(i => pts[(int)((long)i * (pts.Count - 1) / 89)]).ToList();

    /// <summary>Misure, secondi e deriva minimi per cercare con la sola orbita.</summary>
    public const int MinOrbitReadings = 10;
    public const double MinOrbitSpanS = 90, MinOrbitDriftHz = 1000;

    /// <summary>
    /// Ricerca di riserva, senza guardare le frequenze del catalogo: i satelliti in vista la cui orbita, da sola, spiega la
    /// curva misurata fino al livello del rumore. Serve quando la frequenza manca o è sbagliata. <paramref name="known"/> è il
    /// risultato della ricerca normale: se lì c'è già una spiegazione buona non si cerca. Mai «Strong».
    /// </summary>
    public static List<IdCandidate> FindByOrbit(IEnumerable<TrackedSatellite> sats, GeoPoint qth, IReadOnlyList<(DateTime Utc, double Hz)> track,
                                                IReadOnlyList<IdCandidate> known)
    {
        if (track.Count < MinOrbitReadings || known.Any(c => c.Verdict == IdVerdict.Strong)) return [];
        var pts = Thin(track.OrderBy(p => p.Utc).ToList());
        if ((pts[^1].Utc - pts[0].Utc).TotalSeconds < MinOrbitSpanS || pts.Max(p => p.Hz) - pts.Min(p => p.Hz) < MinOrbitDriftHz) return [];
        double noise = Noise(pts), limit = Math.Max(1.5 * noise, noise + 10);
        if (known.Any(c => c.ShapeHz <= limit)) return [];
        var mid = pts[pts.Count / 2];
        var all = new List<IdCandidate>();
        foreach (var sat in sats)
        {
            double age = Math.Abs((mid.Utc - sat.Tle.EpochUtc).TotalDays);
            if (age > MaxTleAgeDays || sat.Compute(mid.Utc, qth) is not { } st || st.Look.ElDeg < -0.5) continue;
            double sent = mid.Hz / Doppler.Downlink(1, st.Look.RangeRateKmS);
            if (Fit(sat, qth, pts, sent) is not var (off, delay, sigma) || Math.Abs(delay) > 3) continue;
            all.Add(new IdCandidate(sat, new Transmitter { NoradId = sat.NoradId, DownlinkLow = sent + off, Status = "active" }, st)
                { ShapeHz = sigma, DelayS = delay, TleAgeDays = age, Score = sigma, OrbitOnly = true });
        }
        all.Sort((a, b) => a.Score.CompareTo(b.Score));
        var good = all.Where(c => c.ShapeHz <= limit).ToList();
        // da solo, e con il secondo ben lontano, è probabile; altrimenti sono tutti possibili
        bool alone = good.Count == 1 && (all.Count == 1 || all[1].ShapeHz > 3 * Math.Max(all[0].ShapeHz, 10));
        return good.Select(c => c with { Verdict = alone ? IdVerdict.Likely : IdVerdict.Possible }).ToList();
    }

    /// <summary>
    /// Rumore delle misure (Hz): dispersione di ogni misura attorno alla retta fra le due vicine. Non dipende da quale
    /// satellite sia; nelle pause lunghe la curvatura lo gonfia un poco, e il confronto diventa solo più largo.
    /// </summary>
    internal static double Noise(List<(DateTime Utc, double Hz)> p)
    {
        var e = new List<double>();
        for (int i = 1; i + 1 < p.Count; i++)
        {
            double t = (p[i + 1].Utc - p[i - 1].Utc).TotalSeconds;
            if (t <= 0) continue;
            double w = (p[i].Utc - p[i - 1].Utc).TotalSeconds / t;
            e.Add(Math.Abs(p[i].Hz - (1 - w) * p[i - 1].Hz - w * p[i + 1].Hz) / Math.Sqrt(1 + w * w + (1 - w) * (1 - w)));
        }
        return e.Count == 0 ? 0 : 1.4826 * Median(e);
    }

    /// <summary>
    /// Accorda la curva del satellite alle misure: scarto fisso e ritardo, poi dispersione mediana di TUTTE le misure
    /// (non si scartano quelle che non tornano, altrimenti ogni satellite si accorderebbe a qualcosa).
    /// </summary>
    private static (double OffsetHz, double DelayS, double SigmaHz)? Fit(TrackedSatellite sat, GeoPoint qth, List<(DateTime Utc, double Hz)> pts, double hz)
    {
        var d = new (double Diff, double Slope)[pts.Count];
        for (int i = 0; i < d.Length; i++)
        {
            if (Rate(sat, qth, pts[i].Utc) is not double r || Rate(sat, qth, pts[i].Utc.AddSeconds(1)) is not double r1) return null;
            double f = Doppler.Downlink(hz, r);
            d[i] = (pts[i].Hz - f, Doppler.Downlink(hz, r1) - f);
        }
        double off = Median(d.Select(p => p.Diff)), delay = double.NaN;
        double Sigma(double o, double t) => 1.4826 * Median(d.Select(p => Math.Abs(p.Diff - o + t * p.Slope)));
        double sigma = Sigma(off, 0);
        if (DriftFit.Solve(d) is { } fit && Math.Abs(fit.DelayS) <= MaxDelayS && Sigma(fit.OffsetHz, fit.DelayS) is var s && s < sigma)
            (off, delay, sigma) = (fit.OffsetHz, fit.DelayS, s);
        return (off, delay, sigma);
    }

    private static double? Rate(TrackedSatellite sat, GeoPoint qth, DateTime utc) =>
        sat.TryEcef(utc, out var r, out var v, out _) ? Geodesy.Look(qth, r, v).RangeRateKmS : null;

    /// <summary>
    /// Giudizio. Solo una traccia con una deriva ben visibile, che un satellite spiega molto meglio degli altri, vale
    /// «Strong»; ora e frequenza da sole arrivano al più a «Likely», quando il candidato è uno solo.
    /// </summary>
    private static List<IdCandidate> Judge(List<IdCandidate> c, List<(DateTime Utc, double Hz)> pts, bool shape)
    {
        if (c.Count == 0) return c;
        double drift = pts.Max(p => p.Hz) - pts.Min(p => p.Hz);
        double span = (pts[^1].Utc - pts[0].Utc).TotalSeconds;
        double bestShape = c.Min(x => x.ShapeHz);
        var res = new List<IdCandidate>(c.Count);
        foreach (var x in c)
        {
            IdVerdict v;
            if (!x.Tx.IsActive && !(shape && x.ShapeHz < 100 && drift > 500)) v = IdVerdict.Weak;
            else if (shape && drift >= 300)
            {
                double others = c.Where(y => y != x).Select(y => y.ShapeHz).DefaultIfEmpty(double.PositiveInfinity).Min();
                double floor = Math.Max(x.ShapeHz, 10);
                v = x.ShapeHz > Math.Max(0.15 * drift, 3 * Math.Max(bestShape, 10)) ? IdVerdict.Weak
                  : others > 3 * floor && span >= 90 && Certain(x, drift, pts[0].Hz) ? IdVerdict.Strong
                  : others > 3 * floor ? IdVerdict.Likely : IdVerdict.Possible;
            }
            else v = c.Count(y => y.Tx.IsActive) == 1 ? IdVerdict.Likely : IdVerdict.Possible;
            res.Add(x with { Verdict = v });
        }
        return res;
    }

    /// <summary>
    /// Curva aderente con un ritardo piccolo. Vicino al TCA la pendenza è quasi costante e il ritardo non si separa dallo
    /// scarto: allora servono una deriva grande, un accordo ancora migliore e uno scarto da oscillatore (8 ppm).
    /// </summary>
    private static bool Certain(IdCandidate x, double drift, double hz) =>
        double.IsNaN(x.DelayS)
            ? !x.Tx.IsTransponder && drift > 2000 && x.ShapeHz < 0.01 * drift && Math.Abs(x.DiffHz) < 8e-6 * hz
            : drift > 1000 && x.ShapeHz < 0.03 * drift && Math.Abs(x.DelayS) <= 3;

    private static double Median(IEnumerable<double> v)
    {
        var a = v.Order().ToArray();
        return a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2;
    }
}
