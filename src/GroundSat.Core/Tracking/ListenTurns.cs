// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Tracking;

/// <summary>Quali satelliti si ricevono insieme: quelli che stanno nella stessa finestra dell'SDR, lontano dalla riga al centro.</summary>
public static class ListenWindow
{
    /// <summary>Metà della banda piatta della sorgente, in frazione della velocità di campionamento.</summary>
    public const double Flat = 0.27;
    /// <summary>Distanza minima dal centro, dove c'è la riga in continua (Hz).</summary>
    public const double DcGuardHz = 50_000;
    /// <summary>Canali ricevuti insieme: ognuno costa calcolo.</summary>
    public const int MaxChannels = 32;

    /// <summary>Mezzo canale più il Doppler massimo di un'orbita bassa.</summary>
    private static double Margin(double hz) => 24_000 + 2.6e-5 * hz;

    public static bool Fits(double centreHz, double hz, double sampleRate) =>
        Math.Abs(hz - centreHz) >= DcGuardHz && Math.Abs(hz - centreHz) + Margin(hz) <= Flat * sampleRate;

    /// <summary>Centro da cui si ricevono tutte le frequenze, il più lontano possibile da ognuna fino a un decimo della banda; null se non c'è.</summary>
    public static long? Centre(IReadOnlyCollection<double> hz, double sampleRate)
    {
        double reach = Flat * sampleRate;
        double lo = hz.Max(f => f + Margin(f)) - reach, hi = hz.Min(f => f - Margin(f)) + reach;
        (long C, double Clear, double Far)? best = null;
        for (long c = (long)Math.Ceiling(lo / 5000) * 5000; c <= hi; c += 5000)
        {
            if (!hz.All(f => Fits(c, f, sampleRate))) continue;
            double clear = Math.Min(hz.Min(f => Math.Abs(f - c)), 0.1 * sampleRate), far = hz.Max(f => Math.Abs(f - c));
            if (best is not { } b || clear > b.Clear + 1 || clear > b.Clear - 1 && far < b.Far - 1) best = (c, clear, far);
        }
        return best?.C;
    }

    /// <summary>Il minor numero di gruppi ricevibili ognuno in una volta, in ordine di frequenza.</summary>
    public static List<List<AutoPass>> Groups(IEnumerable<AutoPass> passes, double sampleRate)
    {
        var groups = new List<List<AutoPass>>();
        foreach (var p in passes.OrderBy(p => p.Tx.DownlinkHz ?? 0))
        {
            if (groups.LastOrDefault() is { } g && g.Count < MaxChannels
                && Centre([.. g.Select(Hz), Hz(p)], sampleRate) is not null) g.Add(p);
            else groups.Add([p]);
        }
        return groups;
    }

    internal static double Hz(AutoPass p) => p.Tx.DownlinkHz ?? 0;
}

/// <summary>
/// Finestra dell'SDR che non si sposta mai: il satellite scelto sta al bordo inferiore, e si riceve chi sta più in alto fin dove
/// l'SDR arriva. È più larga di <see cref="ListenWindow"/>: verso il bordo il filtro del tuner attenua insieme il satellite e il
/// rumore, e finché il rumore resta sopra il fondo dell'ADC si perde poco.
/// </summary>
/// <param name="CentreHz">Sintonia dell'SDR, non per forza a metà.</param>
public sealed record FixedWindow(long CentreHz, double LowHz, double HighHz)
{
    /// <summary>Segmento satellitare UHF: se l'SDR lo copre, la finestra è questo, con 15 kHz in più ai lati per il Doppler.</summary>
    private const double SegmentLowHz = 435e6, SegmentHighHz = 438e6, SegmentMarginHz = 15_000;
    private const int StepHz = 5_000, MaxShiftHz = 100_000;

    /// <summary>
    /// Banda utile sotto e sopra il centro, in frazione della velocità. Misurata il 26/12/2026 su un Airspy R2 a 436 MHz e guadagno 21:
    /// a 2,5 MS/s da −950 a +850 kHz (all'estremo il rumore cala di 13 dB e il fondo è a −20: 1 dB di SNR); a 10 MS/s piatta entro
    /// ±4 dB fino a ±4,5 MHz. Alle altre velocità (Mini) non è misurata: solo la banda piatta.
    /// </summary>
    public static (double Below, double Above) Usable(double sampleRate) =>
        sampleRate == 2.5e6 ? (0.38, 0.34) : sampleRate == 10e6 ? (0.45, 0.45) : (ListenWindow.Flat, ListenWindow.Flat);

    private static double Margin(double hz) => 3_000 + 2.6e-5 * hz;

    /// <summary>Bordo del satellite scelto, con il margine per il Doppler: da qui parte una vista più stretta della finestra.</summary>
    public double StartHz { get; private init; }

    public double WidthHz => HighHz - LowHz;
    public double MiddleHz => (LowHz + HighHz) / 2;

    public bool Hears(double hz) =>
        Math.Abs(hz - CentreHz) >= ListenWindow.DcGuardHz && hz - Margin(hz) >= LowHz && hz + Margin(hz) <= HighHz;

    /// <summary>Centro di una vista larga <paramref name="spanHz"/>, il più vicino a quello chiesto, senza uscire dalla finestra.</summary>
    public double ViewCentre(double wantedHz, double spanHz) =>
        spanHz >= WidthHz ? MiddleHz : Math.Clamp(wantedHz, LowHz + spanHz / 2, HighHz - spanHz / 2);

    /// <summary>Centro di una vista che comincia dal satellite scelto.</summary>
    public double ViewFromStart(double spanHz) => ViewCentre(StartHz + spanHz / 2, spanHz);

    /// <param name="lowHz">Frequenza del satellite al bordo inferiore.</param>
    /// <param name="others">Per ogni altro satellite, le frequenze su cui si può ascoltare.</param>
    /// <param name="usable">Banda utile misurata su questo SDR; null: <see cref="Usable"/>.</param>
    public static FixedWindow From(double lowHz, IReadOnlyCollection<IReadOnlyList<double>> others, double sampleRate,
                                   (double Below, double Above)? usable = null) =>
        Place(lowHz, others, sampleRate, usable ?? Usable(sampleRate)) with { StartHz = lowHz - Margin(lowHz) };

    private static FixedWindow Place(double lowHz, IReadOnlyCollection<IReadOnlyList<double>> others, double sampleRate,
                                     (double Below, double Above) usable)
    {
        var (below, above) = usable;
        double low = Math.Floor((lowHz - Margin(lowHz)) / 10) * 10, reach = (below + above) * sampleRate;
        double wide = SegmentHighHz - SegmentLowHz + 2 * SegmentMarginHz;
        if (reach >= wide)
        {
            if (lowHz is >= SegmentLowHz and <= SegmentHighHz) low = SegmentLowHz - SegmentMarginHz;
            double high = low + wide, first = high - above * sampleRate, last = low + below * sampleRate;
            // il centro va fuori dalla finestra, dove la riga in continua non copre nessuno; se non si può, dove ne copre di meno
            if (high + MaxShiftHz <= last) return new((long)high + MaxShiftHz, low, high);
            return Enumerable.Range(0, (int)((last - first) / StepHz) + 1).Select(k => new FixedWindow((long)first + k * StepHz, low, high))
                .OrderByDescending(w => w.Hears(lowHz)).ThenByDescending(w => others.Count(o => o.Any(w.Hears)))
                .ThenBy(w => Math.Abs(w.CentreHz - w.MiddleHz)).First();
        }
        // tutta la banda utile: per togliere un satellite dalla riga in continua si può solo scendere un po'
        var windows = new List<FixedWindow>();
        for (int shift = 0; shift <= MaxShiftHz; shift += StepHz)
        {
            long c = (long)Math.Floor((low - shift + below * sampleRate) / 10) * 10;
            windows.Add(new(c, c - below * sampleRate, c + above * sampleRate));
        }
        return windows.Where(w => w.Hears(lowHz)).OrderByDescending(w => others.Count(o => o.Any(w.Hears))).FirstOrDefault() ?? windows[0];
    }
}

/// <summary>Un turno d'ascolto: i passaggi ricevuti insieme e il centro dell'SDR.</summary>
public sealed record ListenTurn(IReadOnlyList<AutoPass> Passes, long CentreHz, DateTime Start, DateTime End);

/// <summary>
/// Divide l'SDR fra i passaggi in corso. Finché stanno tutti nella stessa finestra si ricevono insieme, senza interruzioni;
/// altrimenti a turno di un minuto, prima chi aspetta da più tempo. Il minuto attorno al TCA spetta a chi è al massimo.
/// </summary>
public sealed class TurnScheduler(double sampleRate)
{
    public static readonly TimeSpan TurnTime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Half = TurnTime / 2;
    /// <summary>Un turno più corto di così non si comincia: si va subito da chi sta per arrivare al TCA.</summary>
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(20);

    private readonly Dictionary<AutoPass, DateTime> _heard = new(ReferenceEqualityComparer.Instance);

    public ListenTurn? Current { get; private set; }

    /// <summary>Finestra fissa al posto dei turni: l'SDR non si risintonizza mai.</summary>
    public FixedWindow? Fixed { get; set; }

    /// <param name="live">Passaggi in corso.</param>
    public ListenTurn? Update(IReadOnlyList<AutoPass> live, DateTime t)
    {
        if (live.Count == 0) return Current = null;
        if (Fixed is { } w) return Set(Hear(live, w.CentreHz, Current?.Passes ?? [], w.Hears), w.CentreHz, t, t + TurnTime);
        if (Current is { } now)
            foreach (var p in now.Passes) _heard[p] = t;

        // la finestra di adesso va ancora bene per tutti: nessuna risintonia
        if (Current is { } c && Hear(live, c.CentreHz, []) is var all && all.Count == live.Count)
            return Set(all, c.CentreHz, t, t + TurnTime);

        var groups = ListenWindow.Groups(live, sampleRate);
        var peak = live.Where(p => (t - p.Pass.Tca).Duration() < Half).MaxBy(p => p.Pass.MaxElDeg);
        if (groups.Count > 1 && Current is { } cur)
        {
            var still = Hear(live, cur.CentreHz, cur.Passes);
            bool give = peak is not null && !still.Contains(peak) && !still.Any(p => (t - p.Pass.Tca).Duration() < Half);
            if (still.Count > 0 && t < cur.End && !give) return Set(still, cur.CentreHz, cur.Start, cur.End);
        }
        // il turno nuovo durerebbe pochi secondi prima di cederlo a un TCA: tanto vale cominciare da quello
        peak ??= live.Where(p => p.Pass.Tca - Half >= t && p.Pass.Tca - Half < t + Short).MaxBy(p => p.Pass.MaxElDeg);
        var next = groups.FirstOrDefault(g => peak is not null && g.Contains(peak))
            ?? groups.OrderBy(g => g.Min(p => _heard.GetValueOrDefault(p))).ThenByDescending(g => g.Max(p => p.Pass.MaxElDeg)).First();
        long centre = ListenWindow.Centre([.. next.Select(ListenWindow.Hz)], sampleRate) ?? (long)(ListenWindow.Hz(next[0]) - 0.1 * sampleRate);
        var end = peak is not null && next.Contains(peak) ? peak.Pass.Tca + Half : t + TurnTime;
        return Set(Hear(live, centre, next), centre, t, end);
    }

    private ListenTurn Set(IReadOnlyList<AutoPass> passes, long centre, DateTime start, DateTime end)
    {
        if (Current is { } c && c.CentreHz == centre && c.Passes.SequenceEqual(passes)) return Current = c with { End = end };
        return Current = new ListenTurn(passes, centre, start, end);
    }

    /// <summary>Tutti i passaggi che si sentono da quel centro: prima quelli già scelti, poi i più alti.</summary>
    private List<AutoPass> Hear(IReadOnlyList<AutoPass> live, long centre, IReadOnlyList<AutoPass> first, Func<double, bool>? hears = null)
    {
        hears ??= hz => ListenWindow.Fits(centre, hz, sampleRate);
        var got = live.Where(first.Contains).ToList();
        got.AddRange(live.Where(p => !first.Contains(p) && hears(ListenWindow.Hz(p)))
                         .OrderByDescending(p => p.Pass.MaxElDeg).Take(Math.Max(0, ListenWindow.MaxChannels - got.Count)));
        return live.Where(got.Contains).ToList();
    }
}
