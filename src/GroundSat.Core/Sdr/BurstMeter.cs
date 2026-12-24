// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

namespace GroundSat.Core.Sdr;

/// <summary>
/// Misura dei segnali larghi (FM, FSK, PSK) pacchetto per pacchetto: finestre di 43 ms trovano inizio e fine, e il
/// baricentro si prende solo lì dentro, con l'ora esatta. Il fondo si impara nelle pause, riga per riga, così un disturbo
/// continuo non sposta la misura. Una trasmissione lunga dà una lettura al secondo.
/// </summary>
internal sealed class BurstMeter
{
    private const int Size = 2048, Hop = Size / 2;
    private const double OnSigma = 4, OffSigma = 2, MinSigma = 20;
    private const int MaxFrames = 47, EndMiss = 3;                        // un secondo; 64 ms di silenzio chiudono il pacchetto
    private const double MaxReachHz = 8000;
    private const double HoldS = 90;                                      // pausa massima fra due pacchetti

    private readonly double _fs, _bin;
    private readonly Fft _fft = new(Size);
    private readonly double[] _win = new double[Size], _spec = new double[Size], _quiet = new double[Size], _cum = new double[Size + 1];
    private readonly double[] _i = new double[Size], _q = new double[Size];
    private readonly Complex[] _buf = new Complex[Size];
    private double[] _sorted = [];
    private int _fill, _frames;
    private double _noise, _halfHz;
    private readonly Detector _near = new(), _far = new();

    // inseguimento: ultime letture con la sintonia del canale di quel momento
    private readonly List<(DateTime T, double Hz, double Ref, double Level)> _track = [];
    private readonly List<(DateTime T, double Hz)> _other = [];
    private readonly List<(DateTime T, double Hz, double Ref)> _seen = [];
    /// <summary>Frequenze dei disturbi fermi riconosciuti finora.</summary>
    public (double Hz, DateTime Since)[] Still => [.. _still];
    private readonly List<(double Hz, DateTime Since)> _still = [];                            // righe ferme riconosciute come disturbi (Hz assoluti)

    /// <summary>C'è stato un pacchetto dall'ultima chiamata: la media lunga su quel secondo non serve.</summary>
    public bool TakeBusy()
    {
        bool b = _busy || _near.On || _far.On;
        _busy = false;
        return b;
    }
    private bool _busy;

    private sealed class Detector
    {
        public readonly double[] Sum = new double[Size], Prev = new double[Size];
        public bool On, Pending, Tail;                                // Tail: seguito di una trasmissione già misurata
        public int Centre, Frames, Miss;
        public double RefSum, PrevRef, TimeSum;
        public DateTime Origin;
        public void Clear() { On = Pending = Tail = false; Restart(); }
        public void Restart() { Array.Clear(Sum); Frames = Miss = 0; RefSum = TimeSum = 0; }
    }

    public BurstMeter(double sampleRate)
    {
        _fs = sampleRate;
        _bin = sampleRate / Size;
        for (int k = 0; k < Size; k++) _win[k] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * k / Size);
    }

    public void Process(ReadOnlySpan<float> iq, double refHz, DateTime utc, double halfHz, double trackHz, double searchHz, Action<CarrierReading> emit)
    {
        if (halfHz != _halfHz)
        {
            _halfHz = halfHz;
            _fill = _frames = 0;
            _near.Clear();
            _far.Clear();
            _track.Clear();
            _other.Clear();
            _still.Clear();
            _seen.Clear();
        }
        int n = iq.Length / 2;
        for (int k = 0; k < n; k++)
        {
            _i[_fill] = iq[2 * k];
            _q[_fill] = iq[2 * k + 1];
            if (++_fill < Size) continue;
            Frame(refHz, utc.AddSeconds(-(n - 1 - k + Hop) / _fs), trackHz, searchHz, emit);
            Array.Copy(_i, Hop, _i, 0, Hop);
            Array.Copy(_q, Hop, _q, 0, Hop);
            _fill = Hop;
        }
    }

    private int Bin(double hz) => (int)Math.Round(hz / _bin) + Size / 2;

    private void Frame(double refHz, DateTime t, double trackHz, double searchHz, Action<CarrierReading> emit)
    {
        for (int j = 0; j < Size; j++) _buf[j] = new Complex(_i[j] * _win[j], _q[j] * _win[j]);
        _fft.Transform(_buf);
        for (int j = 0; j < Size; j++)
        {
            var c = _buf[(j + Size / 2) % Size];
            _spec[j] = c.Real * c.Real + c.Imaginary * c.Imaginary;
        }
        // livello medio del rumore dal quartile basso della parte utile del canale (rumore esponenziale: quartile = 0,288 medie)
        int u0 = Bin(-0.4 * _fs), u1 = Bin(0.4 * _fs);
        if (_sorted.Length != u1 - u0 + 1) _sorted = new double[u1 - u0 + 1];
        Array.Copy(_spec, u0, _sorted, 0, _sorted.Length);
        Array.Sort(_sorted);
        double level = _sorted[_sorted.Length / 4] / 0.2877;
        if (!(level > 0)) return;
        _noise = _frames == 0 ? level : _noise + (level - _noise) / Math.Min(++_frames, 40);
        if (_frames < 8)
        {
            if (_frames == 0) _frames = 1;
            Array.Fill(_quiet, _noise);
            return;
        }

        // i disturbi fermi si tolgono; il canale ci scorre sopra, quindi la riga cambia posto
        foreach (var (hz, _) in _still)
        {
            int c = Bin(hz - refHz);
            for (int j = Math.Max(0, c - Notch); j <= Math.Min(Size - 1, c + Notch); j++) _spec[j] = _quiet[j] = _noise;
        }
        for (int j = 0; j < Size; j++) _cum[j + 1] = _cum[j] + _spec[j] - _quiet[j];
        _follows = double.IsNaN(trackHz);
        double about = double.IsNaN(trackHz) ? 0 : trackHz - refHz;
        if (_track.Count > 0 && (t - _track[^1].T).TotalSeconds > HoldS) { _track.Clear(); _near.Clear(); }
        // dopo una pausa il segnale può essere andato lontano: fino a 110 Hz al secondo
        double reach = searchHz;
        if (_track.Count > 0 && !double.IsNaN(trackHz))
            reach = Math.Clamp(300 + 110 * (t - _track[^1].T).TotalSeconds, searchHz, Math.Max(searchHz, MaxReachHz));
        Step(_far, about, reach, refHz, t, emit);
        if (_track.Count > 0)
        {
            var (hz, half) = Predict(t, refHz, double.IsNaN(trackHz), searchHz);
            Step(_near, hz - refHz, half, refHz, t, emit);
        }

        // fondo: tutto tranne le bande dei pacchetti in corso
        int h = (int)(1.5 * _halfHz / _bin);
        for (int j = 0; j < Size; j++)
            if (!(_near.On && Math.Abs(j - _near.Centre) <= h) && !(_far.On && Math.Abs(j - _far.Centre) <= h))
                _quiet[j] += (_spec[j] - _quiet[j]) / 40;
    }

    private void Step(Detector d, double aboutHz, double searchHz, double refHz, DateTime t, Action<CarrierReading> emit)
    {
        int h = Math.Max(2, (int)(_halfHz / _bin)), width = 2 * h + 1;
        double sigma = Math.Sqrt(1.5 / width);                            // una finestra, righe di Hann correlate
        double Ratio(int c) => (_cum[c + h + 1] - _cum[c - h]) / (width * _noise);
        int min = Math.Max(h, Bin(-0.45 * _fs)), max = Math.Min(Size - 1 - h, Bin(0.45 * _fs));
        if (!d.On)
        {
            int lo = Math.Clamp(Bin(aboutHz - searchHz), min, max), hi = Math.Clamp(Bin(aboutHz + searchHz), min, max);
            int best = lo;
            double top = Ratio(lo);
            for (int c = lo; c <= hi; c += Math.Max(1, h / 8)) if (Ratio(c) is var v && v > top) (best, top) = (c, v);
            bool hit = top > OnSigma * sigma;
            if (hit && d.Pending && Math.Abs(best - d.Centre) <= h)
            {
                d.Restart();
                d.Origin = t;
                Array.Copy(d.Prev, d.Sum, Size);
                (d.Frames, d.RefSum, d.TimeSum, d.On) = (1, d.PrevRef, -Hop / _fs, true);
                d.Centre = best;
                Add(d, refHz, t);
            }
            else if (hit)
            {
                for (int j = 0; j < Size; j++) d.Prev[j] = _spec[j] - _quiet[j];
                d.PrevRef = refHz;
                d.Centre = best;
            }
            d.Pending = hit;
            return;
        }
        if (Ratio(Math.Clamp(d.Centre, min, max)) > OffSigma * sigma)
        {
            d.Miss = 0;
            Add(d, refHz, t);
        }
        else d.Miss++;
        bool end = d.Miss >= EndMiss;
        if (!end && d.Frames < MaxFrames) return;
        // la coda di un pacchetto appena misurato è troppo corta per dire qualcosa di più
        if (!(d.Tail && d.Frames < 10) && Centroid(d, h) is var (c1, ratio) && ratio * Math.Sqrt(width * d.Frames / 2.0) > MinSigma)
        {
            double mean = d.RefSum / d.Frames, hz = mean + (c1 - Size / 2) * _bin;
            var at = d.Origin.AddSeconds(d.TimeSum / d.Frames);
            if (Math.Abs(hz - refHz - aboutHz) > searchHz + 100)
            {
                // il baricentro è scivolato su un segnale fuori dalla zona: non è il nostro, e da ora fa parte del fondo
                if (d == _far) for (int j = 0; j < Size; j++) _quiet[j] = Math.Max(_noise, _quiet[j] + d.Sum[j] / d.Frames);
                _busy = true;
                d.Clear();
                return;
            }
            if (d == _near ? Near(at, hz, mean, ratio) : Far(at, hz, mean, ratio, searchHz))
                emit(new CarrierReading(at, hz, 10 * Math.Log10(ratio)));
            if (!end) d.Centre = Math.Clamp((int)Math.Round(c1), min, max);
        }
        _busy = true;
        if (end) d.Clear();
        else { d.Restart(); d.Origin = t; d.Tail = true; }
    }

    private void Add(Detector d, double refHz, DateTime t)
    {
        for (int j = 0; j < Size; j++) d.Sum[j] += _spec[j] - _quiet[j];
        d.Frames++;
        d.RefSum += refHz;
        d.TimeSum += (t - d.Origin).TotalSeconds;
    }

    private (double Centre, double Ratio)? Centroid(Detector d, int h)
    {
        double c = d.Centre, sum = 0;
        for (int it = 0; it < 30; it++)
        {
            int c0 = (int)Math.Round(c);
            double s = 0;
            sum = 0;
            for (int j = Math.Max(0, c0 - h); j <= Math.Min(Size - 1, c0 + h); j++) { s += d.Sum[j] * j; sum += d.Sum[j]; }
            if (!(sum > 0)) return null;
            c = Math.Clamp(s / sum, c0 - h, c0 + h);
        }
        return (c, sum / ((2 * h + 1) * _noise * d.Frames));
    }

    private bool Near(DateTime t, double hz, double refHz, double level)
    {
        Keep(t, hz, refHz, level);
        return true;
    }

    /// <summary>Lettura dalla ricerca larga: vale finché non c'è un inseguimento; poi solo se è nettamente più forte, tre volte.</summary>
    private bool Far(DateTime t, double hz, double refHz, double level, double searchHz)
    {
        if (_track.Count == 0) { Keep(t, hz, refHz, level); return true; }
        var (at, half) = Predict(t, refHz, _follows, searchHz);
        if (Math.Abs(hz - at) <= half) return false;                      // lo misura già l'inseguimento
        if (_track.Count >= 3)
        {
            if (level < 2 * _track.Average(p => p.Level)) return false;
            if (_other.Count > 0 && Math.Abs(hz - _other[^1].Hz) > 300 + 110 * Math.Abs((t - _other[^1].T).TotalSeconds)) _other.Clear();
            _other.Add((t, hz));
            if (_other.Count < 3) return false;
        }
        _track.Clear();
        _other.Clear();
        _near.Clear();
        Keep(t, hz, refHz, level);
        return true;
    }

    private bool _follows;

    private void Keep(DateTime t, double hz, double refHz, double level)
    {
        if (_track.Count >= 90) _track.RemoveAt(0);
        _track.Add((t, hz, refHz, level));
        // Un satellite si sposta. Se il canale segue il Doppler calcolato, è un disturbo chi resta alla stessa frequenza mentre
        // il canale cammina; altrimenti chi sta fermo per tre minuti: sui 2 m, a inizio passaggio, un satellite vero si sposta
        // anche solo di 0,3 Hz al secondo. La memoria è a parte: l'inseguimento può saltare fra il disturbo e i pacchetti veri.
        _seen.Add((t, hz, refHz));
        _seen.RemoveAll(p => (t - p.T).TotalSeconds > 300);
        var near = _seen.Where(p => Math.Abs(p.Hz - hz) < 60).ToList();
        int third = near.Count / 3;
        double Moved(Func<(DateTime T, double Hz, double Ref), double> f) => Math.Abs(Mid(near.Take(third).Select(f)) - Mid(near.TakeLast(third).Select(f)));
        if (_follows ? third < 3 || Moved(p => p.Ref) < 250
                     : third < 4 || (t - near[0].T).TotalSeconds < StillS || Moved(p => p.Hz) > 20) return;
        double still = Mid(near.Select(p => p.Hz));
        _seen.Clear();
        if (_still.Count >= 8) _still.RemoveAt(0);
        _still.Add((still, t));
        _track.Clear();
        _other.Clear();
        _near.Clear();
        _far.Clear();
    }

    private const double StillS = 180;
    private static double Mid(IEnumerable<double> v) { var a = v.Order().ToArray(); return a[a.Length / 2]; }
    private const int Notch = 5;                                          // ±117 Hz

    /// <summary>Una lettura della media lunga (segnale continuo e debole): accettata solo se sta sulla traccia.</summary>
    public bool Accept(DateTime t, double hz, double refHz, double searchHz, bool follows)
    {
        if (_track.Count == 0) return true;
        var (at, half) = Predict(t, refHz, follows, searchHz);
        return Math.Abs(hz - at) <= half;
    }

    /// <summary>
    /// Dove aspettare il prossimo pacchetto. Se il canale segue già il Doppler calcolato basta la distanza dal canale;
    /// altrimenti una retta sulle ultime letture, con una finestra che cresce come la curvatura di un passaggio.
    /// </summary>
    private (double Hz, double HalfHz) Predict(DateTime t, double refHz, bool follows, double searchHz)
    {
        _follows = follows;
        var last = _track[^1];
        double gap = Math.Abs((t - last.T).TotalSeconds), slack = Math.Max(300, 0.1 * _halfHz);
        if (follows && refHz != last.Ref)
        {
            var off = _track.TakeLast(5).Select(p => p.Hz - p.Ref).Order().ToArray();
            return (refHz + off[off.Length / 2], Math.Min(searchHz, slack + 10 * gap));
        }
        var use = _track.Where(p => (last.T - p.T).TotalSeconds <= Math.Max(20, 3 * gap)).ToList();
        double span = (last.T - use[0].T).TotalSeconds;
        if (use.Count < 3 || span < 5) return (last.Hz, Math.Min(MaxReachHz, slack + 110 * gap));
        double mt = use.Average(p => (p.T - last.T).TotalSeconds), mh = use.Average(p => p.Hz);
        double rate = use.Sum(p => ((p.T - last.T).TotalSeconds - mt) * (p.Hz - mh)) / use.Sum(p => Math.Pow((p.T - last.T).TotalSeconds - mt, 2));
        rate = Math.Clamp(rate, -150, 50);
        return (mh + rate * ((t - last.T).TotalSeconds - mt), Math.Min(MaxReachHz, slack + 12 * gap + 0.75 * gap * (gap + span / 2)));
    }
}
