// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Concurrent;
using System.Numerics;

namespace GroundSat.Core.Sdr;

/// <summary>Una misura di frequenza: ora del centro della finestra, frequenza assoluta, SNR nella riga o nella banda.</summary>
public readonly record struct CarrierReading(DateTime Utc, double Hz, double SnrDb);

/// <summary>
/// Misura la frequenza a cui arriva il segnale del satellite, una volta al secondo, sul canale di sintonia.
/// Lo spettro si media nel riferimento del canale, che segue il Doppler previsto: la portante sta quasi ferma anche
/// quando la deriva è rapida. Con <see cref="HalfBandHz"/> zero (CW, portante) si cerca la riga più alta e poi la si
/// insegue, anche debole, vicino a dove la porta la sua deriva; altrimenti si prende
/// il baricentro della potenza sopra il rumore, che per FM, FSK e PSK cade sulla portante anche se è soppressa, pacchetto
/// per pacchetto (<see cref="BurstMeter"/>) o sulla media di un secondo se il segnale è continuo e troppo debole.
/// </summary>
public sealed class CarrierMeter
{
    private const int Size = 8192;
    private readonly Fft _fft = new(Size);
    private readonly float[] _win = new float[Size];
    private readonly Complex[] _buf = new Complex[Size];
    private readonly float[] _i = new float[Size], _q = new float[Size];
    private readonly double[] _sum = new double[Size], _p = new double[Size], _cum = new double[Size + 1];
    private int _fill, _count, _refBlocks;
    private double _refSum, _refFirst = double.NaN;
    private readonly int _need;
    private readonly BurstMeter _burst;

    // inseguimento della portante: energia in 5 righe (29 Hz), perché una portante vera è larga qualche decina di hertz
    private const int Side = 2;
    // 2,3 volte il rumore: misurato su un passaggio vero di ITAMSAT a 10° (95% dei secondi, prima 65%) e nessuna
    // lettura in 25 minuti di solo rumore dopo la scomparsa del segnale; a 1,8 il rumore ne dava una ogni 8 s
    private const double LockRatio = 2.3, FarRatio = 2;
    private const double HoldS = 15;                                      // buco massimo prima di ricominciare la ricerca
    private readonly List<(double T, double Hz)> _track = [];             // ultime letture: secondi, frequenza assoluta
    private double _now;
    private int _elsewhere;
    private double _elsewhereHz;

    public double SampleRate { get; }
    /// <summary>Metà banda del segnale modulato (Hz); 0 = portante o CW.</summary>
    public double HalfBandHz { get; set; }
    /// <summary>Quanto può distare il segnale dalla frequenza prevista (Hz).</summary>
    public double SearchHz { get; set; } = 5000;
    /// <summary>Frequenza assoluta attorno a cui cercare; NaN: quella portata a zero nel canale.</summary>
    public double TrackHz { get; set; } = double.NaN;
    /// <summary>
    /// Disturbi fermi riconosciuti nei segnali larghi (Hz assoluti) e da quando.
    /// </summary>
    public (double Hz, DateTime Since)[] Interference { get; private set; } = [];

    /// <summary>
    /// Una lettura già data da buttare: è il disturbo, oppure un pacchetto misurato con il disturbo ancora dentro la
    /// banda, che ne sposta il baricentro.
    /// </summary>
    public bool IsSpoiled(DateTime utc, double hz) =>
        Interference.Any(f => Math.Abs(hz - f.Hz) < (utc <= f.Since ? Math.Max(150, 1.5 * HalfBandHz) : 150));
    /// <summary>Letture pronte, da svuotare con TryDequeue.</summary>
    public ConcurrentQueue<CarrierReading> Readings { get; } = new();

    public CarrierMeter(double sampleRate)
    {
        SampleRate = sampleRate;
        _burst = new BurstMeter(sampleRate);
        _need = Math.Max(2, (int)Math.Round(sampleRate / (Size / 2)));     // finestre a metà sovrapposizione in 1 s
        for (int k = 0; k < Size; k++) _win[k] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * k / Size));
    }

    /// <param name="iq">Canale complesso.</param>
    /// <param name="refHz">Frequenza assoluta portata a zero in questo blocco.</param>
    /// <param name="utc">Ora della fine del blocco.</param>
    public void Process(ReadOnlySpan<float> iq, double refHz, DateTime utc)
    {
        if (HalfBandHz > 0) _burst.Process(iq, refHz, utc, HalfBandHz, TrackHz, SearchHz, Emit);
        if (HalfBandHz > 0) Interference = _burst.Still;
        // risintonia o rotella: la media ricomincia (il Doppler muove al più un centinaio di hertz al secondo)
        if (double.IsNaN(_refFirst) || Math.Abs(refHz - _refFirst) > 400) { Reset(); _refFirst = refHz; }
        _refSum += refHz;
        _refBlocks++;
        for (int k = 0; k + 1 < iq.Length; k += 2)
        {
            _i[_fill] = iq[k];
            _q[_fill] = iq[k + 1];
            if (++_fill < Size) continue;
            for (int j = 0; j < Size; j++) _buf[j] = new Complex(_i[j] * _win[j], _q[j] * _win[j]);
            _fft.Transform(_buf);
            for (int j = 0; j < Size; j++)
            {
                var c = _buf[(j + Size / 2) % Size];
                _sum[j] += c.Real * c.Real + c.Imaginary * c.Imaginary;
            }
            Array.Copy(_i, Size / 2, _i, 0, Size / 2);
            Array.Copy(_q, Size / 2, _q, 0, Size / 2);
            _fill = Size / 2;
            if (++_count < _need) continue;
            double seconds = (_count + 1) * (Size / 2) / SampleRate;
            _now += _count * (Size / 2) / SampleRate;
            bool busy = HalfBandHz > 0 && _burst.TakeBusy();              // il secondo l'ha già misurato chi guarda i pacchetti
            if (!busy && Measure() is var (off, snr)
                && (HalfBandHz <= 0 || _burst.Accept(utc.AddSeconds(-seconds / 2), _refSum / _refBlocks + off, _refSum / _refBlocks, SearchHz, double.IsNaN(TrackHz))))
                Emit(new CarrierReading(utc.AddSeconds(-seconds / 2), _refSum / _refBlocks + off, snr));
            Array.Clear(_sum);
            _count = 0;
            _refSum = refHz;
            _refBlocks = 1;
            _refFirst = refHz;
        }
    }

    private void Emit(CarrierReading r)
    {
        Readings.Enqueue(r);
        while (Readings.Count > 600) Readings.TryDequeue(out _);
    }

    private void Reset()
    {
        Array.Clear(_sum);
        _fill = _count = _refBlocks = 0;
        _refSum = 0;
    }

    private (double Hz, double SnrDb)? Measure()
    {
        double bin = SampleRate / Size;
        int Bin(double hz) => Math.Clamp((int)Math.Round(hz / bin) + Size / 2, 1, Size - 2);
        double about = double.IsNaN(TrackHz) ? 0 : TrackHz - _refSum / _refBlocks;
        if (Math.Abs(about) > 0.4 * SampleRate) return null;
        // rumore: mediana della parte utile del canale
        int u0 = Bin(-0.4 * SampleRate), u1 = Bin(0.4 * SampleRate);
        var sorted = _sum.AsSpan(u0, u1 - u0 + 1).ToArray();
        Array.Sort(sorted);
        double floor = sorted[sorted.Length / 4];                 // il quarto più basso: regge anche un segnale che riempie mezzo canale
        if (!(floor > 0)) return null;

        if (HalfBandHz <= 0)
        {
            return Line(about, bin, floor, Bin);
        }

        // segnale largo: finestra della sua banda dove la potenza è massima, poi baricentro sopra il rumore
        double noise = floor * 1.12;                              // dal quartile alla media, per una decina di finestre
        for (int k = 0; k < Size; k++)
        {
            _p[k] = Math.Max(0, _sum[k] - noise);
            _cum[k + 1] = _cum[k] + _p[k];
        }
        int half = Math.Max(2, (int)(HalfBandHz / bin));
        int lo = Bin(about - SearchHz), hi = Bin(about + SearchHz), best = lo;
        double Pow(int c) => _cum[Math.Min(Size, c + half + 1)] - _cum[Math.Max(0, c - half)];
        for (int k = lo; k <= hi; k++) if (Pow(k) > Pow(best)) best = k;
        double centre = best;
        for (int it = 0; it < 8; it++)
        {
            int c0 = Math.Max(0, (int)Math.Round(centre) - half), c1 = Math.Min(Size - 1, (int)Math.Round(centre) + half);
            double s = 0, w = 0;
            for (int k = c0; k <= c1; k++) { s += _p[k] * k; w += _p[k]; }
            if (w <= 0) return null;
            centre = s / w;
        }
        double inBand = Pow((int)Math.Round(centre)) / ((2 * half + 1) * noise);
        double db = 10 * Math.Log10(inBand + 1e-12);
        double offset = (centre - Size / 2) * bin;
        return db < 1 || Math.Abs(offset - about) > SearchHz ? null : (offset, db);
    }

    /// <summary>
    /// Portante. Senza aggancio serve una riga ben sopra il rumore in tutto il campo di ricerca; con l'aggancio basta un
    /// segnale molto più debole, purché vicino a dove lo porta la sua deriva. Un segnale nettamente più forte altrove per
    /// tre misure di fila prende il posto di quello inseguito, che allora era un disturbo.
    /// </summary>
    private (double Hz, double SnrDb)? Line(double about, double bin, double floor, Func<double, int> toBin)
    {
        double refHz = _refSum / _refBlocks;
        double Sum(int k)
        {
            double s = 0;
            for (int j = Math.Max(0, k - Side); j <= Math.Min(Size - 1, k + Side); j++) s += _sum[j];
            return s / ((2 * Side + 1) * floor);
        }
        int Max(int a, int b)
        {
            int m = a;
            double best = Sum(a);
            for (int k = a + 1; k <= b; k++) if (Sum(k) is var v && v > best) (m, best) = (k, v);
            return m;
        }
        (double, double) Take(int k)
        {
            // baricentro sopra il rumore, ricentrato: la riga può essere larga
            double c = k;
            for (int it = 0; it < 4; it++)
            {
                double s = 0, w = 0;
                int c0 = (int)Math.Round(c);
                for (int j = Math.Max(0, c0 - Side - 1); j <= Math.Min(Size - 1, c0 + Side + 1); j++)
                {
                    double p = Math.Max(0, _sum[j] - 1.3 * floor);
                    s += p * j;
                    w += p;
                }
                if (w > 0) c = s / w;
            }
            double off = (c - Size / 2) * bin;
            if (_track.Count >= 30) _track.RemoveAt(0);
            _track.Add((_now, refHz + off));
            return (off, 10 * Math.Log10(Sum((int)Math.Round(c))));
        }

        int lo = toBin(about - SearchHz), hi = toBin(about + SearchHz), far = Max(lo, hi);
        // la riga più alta del solo rumore resta sotto 7 dB
        int peak = far;
        for (int j = Math.Max(1, far - Side); j <= Math.Min(Size - 2, far + Side); j++) if (_sum[j] > _sum[peak]) peak = j;
        bool strong = _sum[peak] > 10 * floor && peak > lo && peak < hi;

        if (_track.Count > 0 && _now - _track[^1].T <= HoldS)
        {
            double gap = _now - _track[^1].T;
            var (hz, half) = Predict(gap);
            double at = hz - refHz;
            if (Math.Abs(at) < 0.4 * SampleRate)
            {
                int near = Max(toBin(at - half), toBin(at + half));
                double here = Sum(near);
                if (strong && Math.Abs(far - near) > 4 * Side && Sum(far) > FarRatio * here)
                {
                    double farHz = refHz + (far - Size / 2) * bin;
                    _elsewhere = _elsewhere > 0 && Math.Abs(farHz - _elsewhereHz) < 200 ? _elsewhere + 1 : 1;
                    _elsewhereHz = farHz;
                    if (_elsewhere >= 3) { _track.Clear(); _elsewhere = 0; return Take(far); }
                }
                else _elsewhere = 0;
                return here > LockRatio ? Take(near) : null;
            }
        }
        _track.Clear();
        _elsewhere = 0;
        return strong ? Take(far) : null;
    }

    /// <summary>Dove cercare adesso: retta sulle letture degli ultimi 20 s. Poche letture o un buco allargano la finestra.</summary>
    private (double Hz, double HalfHz) Predict(double gap)
    {
        var last = _track[^1];
        var use = _track.Where(p => last.T - p.T <= 20).ToList();
        if (use.Count < 5 || last.T - use[0].T < 5) return (last.Hz, 60 + 110 * gap);        // il Doppler arriva a 100 Hz/s
        double mt = use.Average(p => p.T), mh = use.Average(p => p.Hz);
        double rate = use.Sum(p => (p.T - mt) * (p.Hz - mh)) / use.Sum(p => (p.T - mt) * (p.T - mt));
        return (mh + rate * (_now - mt), 60 + 12 * gap);
    }
}
