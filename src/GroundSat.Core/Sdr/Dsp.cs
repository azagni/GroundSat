// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

namespace GroundSat.Core.Sdr;

/// <summary>
/// Oscillatore numerico: moltiplica il flusso I/Q per e^(−j2πft), cioè sposta in banda base il segnale
/// che si trova a <see cref="OffsetHz"/> dal centro. La fase è tenuta in doppia precisione e non
/// salta quando l'offset cambia (la correzione Doppler lo aggiorna di continuo).
/// </summary>
public sealed class FrequencyShifter(double sampleRate)
{
    private double _phase;
    private double _offsetHz;

    public double SampleRate { get; } = sampleRate;

    /// <summary>Frequenza da portare a zero, relativa al centro (Hz). Si può cambiare da un altro thread.</summary>
    public double OffsetHz
    {
        get => Volatile.Read(ref _offsetHz);
        set => Volatile.Write(ref _offsetHz, value);
    }

    /// <summary>Elabora sul posto un blocco interlacciato I,Q.</summary>
    public void Process(Span<float> iq)
    {
        double step = -2 * Math.PI * OffsetHz / SampleRate;
        // rotatore complesso ricalcolato a ogni blocco: niente deriva d'ampiezza
        double c = Math.Cos(_phase), s = Math.Sin(_phase);
        double dc = Math.Cos(step), ds = Math.Sin(step);
        for (int k = 0; k + 1 < iq.Length; k += 2)
        {
            double i = iq[k], q = iq[k + 1];
            iq[k] = (float)(i * c - q * s);
            iq[k + 1] = (float)(i * s + q * c);
            double nc = c * dc - s * ds;
            s = c * ds + s * dc;
            c = nc;
        }
        _phase = Math.IEEERemainder(_phase + step * (iq.Length / 2), 2 * Math.PI);
    }
}

/// <summary>
/// Filtro passa-basso FIR (finestra di Blackman-Harris sul sinc) e decimazione per un intero:
/// si calcolano solo i campioni d'uscita. Banda passante utile circa 0,4 × la nuova frequenza.
/// La storia di I e Q è tenuta due volte di seguito, così la finestra del filtro è sempre contigua
/// e il prodotto scalare si fa con le istruzioni vettoriali.
/// </summary>
public sealed class Decimator
{
    private readonly float[] _taps;   // in ordine dal campione più vecchio al più nuovo
    private readonly float[] _hi, _hq;
    private int _pos;                 // prossima posizione di scrittura (0…n-1)
    private int _phase;               // campioni d'ingresso dall'ultima uscita

    public int Factor { get; }
    public int TapCount => _taps.Length;

    public Decimator(int factor, int tapsPerPhase = 10)
    {
        if (factor < 1) throw new ArgumentOutOfRangeException(nameof(factor));
        Factor = factor;
        int n = factor == 1 ? 1 : factor * tapsPerPhase | 1;
        _taps = factor == 1 ? [1f] : LowPass(n, 0.5 / factor * 0.9);
        _hi = new float[2 * n];
        _hq = new float[2 * n];
    }

    /// <summary>Taglio normalizzato alla frequenza di campionamento (0…0,5).</summary>
    public static float[] LowPass(int n, double cutoff)
    {
        var h = new double[n];
        double m = (n - 1) / 2.0, sum = 0;
        for (int i = 0; i < n; i++)
        {
            double x = i - m;
            double sinc = x == 0 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * x) / (Math.PI * x);
            double a = n == 1 ? 0 : 2 * Math.PI * i / (n - 1);
            double w = 0.35875 - 0.48829 * Math.Cos(a) + 0.14128 * Math.Cos(2 * a) - 0.01168 * Math.Cos(3 * a);
            h[i] = sinc * w;
            sum += h[i];
        }
        return h.Select(v => (float)(v / sum)).ToArray();
    }

    /// <summary>Elabora un blocco; scrive le uscite in <paramref name="output"/> e ne restituisce il numero (coppie I,Q).</summary>
    public int Process(ReadOnlySpan<float> iq, Span<float> output)
    {
        int n = _taps.Length, outCount = 0;
        var taps = new ReadOnlySpan<float>(_taps);
        for (int k = 0; k + 1 < iq.Length; k += 2)
        {
            _hi[_pos] = _hi[_pos + n] = iq[k];
            _hq[_pos] = _hq[_pos + n] = iq[k + 1];
            if (++_pos == n) _pos = 0;
            if (++_phase < Factor) continue;
            _phase = 0;
            // dopo la scrittura, il più vecchio è in _pos e il più nuovo in _pos + n − 1
            output[2 * outCount] = Dot(taps, new ReadOnlySpan<float>(_hi, _pos, n));
            output[2 * outCount + 1] = Dot(taps, new ReadOnlySpan<float>(_hq, _pos, n));
            outCount++;
        }
        return outCount;
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b) =>
        System.Numerics.Tensors.TensorPrimitives.Dot(a, b);
}

/// <summary>FFT complessa radix-2 sul posto.</summary>
public sealed class Fft
{
    private readonly int _n;
    private readonly int[] _rev;
    private readonly Complex[] _tw;

    public int Size => _n;

    public Fft(int n)
    {
        if (n < 2 || (n & (n - 1)) != 0) throw new ArgumentException("la FFT vuole una potenza di 2");
        _n = n;
        int bits = BitOperations.Log2((uint)n);
        _rev = new int[n];
        for (int i = 0; i < n; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++) r |= ((i >> b) & 1) << (bits - 1 - b);
            _rev[i] = r;
        }
        _tw = new Complex[n / 2];
        for (int i = 0; i < n / 2; i++) _tw[i] = Complex.FromPolarCoordinates(1, -2 * Math.PI * i / n);
    }

    public void Transform(Complex[] x)
    {
        for (int i = 0; i < _n; i++)
        {
            int r = _rev[i];
            if (r > i) (x[i], x[r]) = (x[r], x[i]);
        }
        for (int len = 2; len <= _n; len <<= 1)
        {
            int half = len / 2, step = _n / len;
            for (int i = 0; i < _n; i += len)
                for (int j = 0; j < half; j++)
                {
                    var t = _tw[j * step] * x[i + j + half];
                    x[i + j + half] = x[i + j] - t;
                    x[i + j] += t;
                }
        }
    }
}

/// <summary>
/// Spettro di potenza: finestra di Blackman-Harris su <see cref="Size"/> campioni, FFT, dBFS di ogni
/// riga già ordinati da −fs/2 a +fs/2, con media esponenziale. Produce al massimo <c>maxRate</c> righe
/// al secondo: se la finestra è più corta del passo i campioni in più si saltano, se è più lunga le
/// finestre si sovrappongono (FFT lunghe, alta risoluzione, senza perdere righe al secondo).
/// La dimensione si può cambiare al volo con <see cref="RequestSize"/>: vale dal blocco successivo.
/// </summary>
public sealed class SpectrumAnalyzer
{
    private Fft _fft = null!;
    private float[] _window = [];
    private Complex[] _buf = [];
    private float[] _ringI = [], _ringQ = [];
    private float[] _avg = [];
    private double _windowPower;
    private int _pos, _filled;
    private long _since, _skip;
    private readonly long _hop;
    private volatile int _requested;

    public int Size { get; private set; }
    public double SampleRate { get; }
    /// <summary>0 = nessuna media, verso 1 = media lunga.</summary>
    public float Smoothing { get; set; } = 0.5f;
    /// <summary>Risoluzione: larghezza di una riga in Hz.</summary>
    public double ResolutionHz => SampleRate / Size;

    /// <summary>Una riga di spettro (dBFS, <see cref="Size"/> valori). Chiamata nel thread dei campioni.</summary>
    public event Action<float[]>? Row;

    public SpectrumAnalyzer(int size, double sampleRate, double maxRate = 25)
    {
        SampleRate = sampleRate;
        _hop = Math.Max(1, (long)(sampleRate / maxRate));
        Init(size);
        _requested = size;
    }

    /// <summary>Nuova dimensione della FFT (potenza di 2); applicata nel thread dei campioni.</summary>
    public void RequestSize(int size)
    {
        if (size < 2 || (size & (size - 1)) != 0) throw new ArgumentException("la FFT vuole una potenza di 2");
        _requested = size;
    }

    private void Init(int size)
    {
        Size = size;
        _fft = new Fft(size);
        _buf = new Complex[size];
        _ringI = new float[size];
        _ringQ = new float[size];
        _avg = new float[size];
        Array.Fill(_avg, float.NaN);
        _window = new float[size];
        double wp = 0;
        for (int i = 0; i < size; i++)
        {
            double a = 2 * Math.PI * i / (size - 1);
            _window[i] = (float)(0.35875 - 0.48829 * Math.Cos(a) + 0.14128 * Math.Cos(2 * a) - 0.01168 * Math.Cos(3 * a));
            wp += _window[i];
        }
        _windowPower = wp * wp;
        _pos = _filled = 0;
        _since = _skip = 0;
    }

    public void Process(ReadOnlySpan<float> iq)
    {
        if (_requested != Size) Init(_requested);
        int k = 0;
        int pairs = iq.Length / 2;
        int mask = Size - 1;
        while (k < pairs)
        {
            if (_skip > 0)
            {
                long s = Math.Min(_skip, pairs - k);
                _skip -= s; k += (int)s;
                continue;
            }
            // campioni fino alla prossima riga possibile (o alla fine del blocco), nell'anello
            long need = Math.Max(Size - _filled, _hop - _since);
            int take = (int)Math.Min(Math.Max(1, need), pairs - k);
            for (int t = 0; t < take; t++)
            {
                _ringI[_pos] = iq[2 * (k + t)];
                _ringQ[_pos] = iq[2 * (k + t) + 1];
                _pos = (_pos + 1) & mask;
            }
            k += take;
            _filled = (int)Math.Min(Size, _filled + (long)take);
            _since += take;
            if (_filled < Size || _since < _hop) continue;
            Emit();
            _since = 0;
            if (_hop >= Size)
            {
                // nessuna sovrapposizione: si salta fino all'inizio della prossima finestra
                _filled = 0;
                _skip = _hop - Size;
                _since = _skip;                       // i saltati contano nel passo
            }
        }
    }

    private void Emit()
    {
        int mask = Size - 1;
        for (int i = 0; i < Size; i++)
        {
            int j = (_pos + i) & mask;              // dal campione più vecchio
            _buf[i] = new Complex(_ringI[j] * _window[i], _ringQ[j] * _window[i]);
        }
        _fft.Transform(_buf);
        var row = new float[Size];
        float a = Smoothing;
        for (int i = 0; i < Size; i++)
        {
            int src = (i + Size / 2) % Size;          // da −fs/2 a +fs/2
            var c = _buf[src];
            double p = (c.Real * c.Real + c.Imaginary * c.Imaginary) / _windowPower;
            float db = (float)(10 * Math.Log10(p + 1e-20));
            _avg[i] = float.IsNaN(_avg[i]) ? db : a * _avg[i] + (1 - a) * db;
            row[i] = _avg[i];
        }
        Row?.Invoke(row);
    }

    /// <summary>Frequenza (relativa al centro, Hz) della riga <paramref name="bin"/>.</summary>
    public double BinHz(int bin) => (bin - Size / 2) * SampleRate / Size;

    /// <summary>Potenza di 2 per avere circa <paramref name="bins"/> righe su <paramref name="spanHz"/>,
    /// arrotondata in scala logaritmica (verso l'alto se <paramref name="up"/>) e limitata a [min, max].</summary>
    public static int SizeFor(double sampleRate, double spanHz, int bins, int min, int max, bool up = false)
    {
        double want = sampleRate / (spanHz / bins);
        double l = Math.Log2(Math.Max(2, want));
        int n = 1 << (int)(up ? Math.Ceiling(l - 1e-9) : Math.Round(l));
        return Math.Clamp(n, min, max);
    }
}
