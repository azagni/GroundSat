// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using GroundSat.Core.Sdr;

namespace GroundSat.Core.Decoders;

/// <summary>
/// Demodulatore BPSK 1200 bit/s per AX.25, coerente. Accetta il canale complesso dell'SDR (portante attesa
/// a 0 Hz) oppure l'audio USB della radio (portante attesa a <c>audioCenterHz</c>, 1500 Hz).
/// <list type="bullet">
/// <item>Ingresso portato in banda base complessa (l'audio con un oscillatore a 1500 Hz) e decimato a circa
/// 8 campioni per bit.</item>
/// <item>Aggancio: finché il Costas non è agganciato, ogni ~50 ms una FFT di 0,2 s del segnale al quadrato (che per la
/// BPSK ha una riga a 2·Δf) cerca la portante entro ±<see cref="SearchHz"/>; l'oscillatore parte da lì.</item>
/// <item>Anello di Costas del secondo ordine (banda ~30 Hz) sul segnale filtrato, rivelatore I·Q/(I²+Q²);
/// indicatore d'aggancio (I²−Q²)/(I²+Q²) mediato.</item>
/// <item>Sul ramo I normalizzato: decisore con clock interpolato, poi due catene in parallelo, NRZI + HDLC
/// (AX.25 BPSK classico) e descrambler G3RUH + NRZI + HDLC (le varianti «BPSK G3RUH»). L'ambiguità di
/// 180° del Costas non conta: NRZI e scrambler la assorbono.</item>
/// </list>
/// Il FUNcube (BPSK 1200 con FEC AO-40) usa un'altra trama e non è decodificato qui.
/// </summary>
public sealed class Bpsk1200Decoder : IAudioDecoder, IIqDecoder, IEyeSource
{
    /// <summary>Ricerca della portante attorno al valore atteso (Hz).</summary>
    public const double SearchHz = 1500;

    private readonly double _fs, _fs2, _baud, _audioHz;
    private readonly FrequencyShifter _mix;
    // audio → segnale analitico: passa-banda complesso solo sulle frequenze positive (200…3100 Hz)
    private readonly float[] _abR, _abI;
    private readonly float[] _ah;
    private int _apos;
    private readonly Decimator _dec;
    private float[] _work = [], _out = [];
    // filtro di ricezione (coefficienti reali) a ~8 campioni per bit: passa-basso a 0,8 × baud, il migliore
    // misurato (0,45 perde 2 dB, 0,6 un dB, 1,3 mezzo dB)
    private readonly float[] _mf;
    private readonly float[] _hi, _hq;
    private int _mpos;
    // Costas
    private double _theta, _freq;
    private readonly double _kp, _ki;
    private double _lock;
    private readonly double _lockA;
    private float _agc = 1e-6f;
    private readonly float _agcA;
    private bool _carrier;
    private int _unlocked;
    // ricerca della portante
    private readonly Fft _fft = new(2048);
    private readonly Complex[] _acq = new Complex[2048];
    private readonly Complex[] _fftBuf = new Complex[2048];
    private readonly double[] _win = new double[2048];
    private int _acqPos, _acqFill, _sinceSearch;

    private readonly ClockSlicer _slicer;
    // simboli decisi, e quando è arrivata l'ultima trama FUNcube
    private long _symbols, _ao40At = long.MinValue / 2;
    private readonly Queue<long> _axBad = new();
    private readonly FramePublisher _pub;
    private readonly float[] _eyeV = new float[4096];
    private readonly float[] _eyeP = new float[4096];
    private int _eyePos;

    public string Name { get; }
    public double SampleRate => _fs;
    public double SamplesPerBit => _fs2 / _baud;
    public DecoderStats Stats { get; } = new();
    /// <summary>Scostamento della portante agganciata dal valore atteso (Hz), NaN se non agganciata.</summary>
    public double CarrierOffsetHz => _carrier ? _freq * _fs2 / (2 * Math.PI) : double.NaN;
    public event Action<DecodedFrame>? Frame
    {
        add => _pub.Frame += value;
        remove => _pub.Frame -= value;
    }

    public Bpsk1200Decoder(double sampleRate, double baud = 1200, double audioCenterHz = 1500, string name = DecoderCatalog.Bpsk1200)
    {
        _fs = sampleRate;
        _baud = baud;
        _audioHz = audioCenterHz;
        Name = name;
        _pub = new FramePublisher(name, Stats);
        int factor = Math.Max(1, (int)Math.Floor(sampleRate / (8 * baud)));
        _fs2 = sampleRate / factor;
        _mix = new FrequencyShifter(sampleRate) { OffsetHz = audioCenterHz };
        int na = ((int)(sampleRate / 1450 * 4)) | 1;
        var lpa = Decimator.LowPass(na, 1450 / sampleRate);
        _abR = new float[na];
        _abI = new float[na];
        double ma = (na - 1) / 2.0, wa = 2 * Math.PI * (audioCenterHz + 150) / sampleRate;
        for (int i = 0; i < na; i++)
        {
            // coefficienti in ordine dal campione più vecchio: h[i] moltiplica x[n − (na−1−i)]
            double t = (na - 1 - i) - ma;
            _abR[i] = (float)(lpa[i] * Math.Cos(wa * t));
            _abI[i] = (float)(lpa[i] * Math.Sin(wa * t));
        }
        _ah = new float[2 * na];
        _dec = new Decimator(factor);
        int n = ((int)(_fs2 / baud * 4)) | 1;
        _mf = Decimator.LowPass(n, 0.8 * baud / _fs2);
        _hi = new float[2 * n];
        _hq = new float[2 * n];
        // Costas del secondo ordine: smorzamento 0,707, banda di rumore ~30 Hz (con 20 Hz non segue una deriva di 60 Hz/s)
        double zeta = 0.707, bn = 30;
        double wn = 2 * bn / (zeta + 1 / (4 * zeta)) / _fs2;
        _kp = 2 * zeta * wn;
        _ki = wn * wn;
        _lockA = 1 - Math.Exp(-1 / (_fs2 * 0.05));
        _agcA = (float)(1 - Math.Exp(-1 / (_fs2 * 0.1)));
        for (int i = 0; i < _win.Length; i++) _win[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (_win.Length - 1));
        // clock con guadagni bassi (0,05 agganciato, 0,15 in acquisizione): con quelli del G3RUH (0,1/0,5) sotto
        // i 6 dB di Es/N0 il decisore non si dichiara agganciato e il jitter rovina le trame FUNcube
        _slicer = new ClockSlicer(baud / _fs2, 0, 0.05, 0.15);
        _slicer.Soft += _ =>
        {
            _symbols++;
            // scarti AX.25 rimasti 5 s senza telemetria FUNcube attorno: sono veri
            while (_axBad.Count > 0 && _symbols - _axBad.Peek() > 6000)
            {
                _axBad.Dequeue();
                _pub.Publish([], false, true, 0);
            }
        };
        foreach (bool g3ruh in new[] { false, true })
        {
            var chain = new Ax25BitChain(g3ruh);
            _slicer.Bit += chain.Level;
            bool reference = !g3ruh;
            // durante la telemetria FUNcube i dati casuali formano ogni tanto dei flag HDLC: quelle non sono
            // trame AX.25 sbagliate. Uno scarto si conta solo se per 5 s prima e dopo non arriva una trama FUNcube
            chain.Frame += (f, ok) =>
            {
                if (ok) _pub.Publish(f, true, false, _slicer.SnrDb());
                else if (reference && _slicer.Locked && _carrier && _symbols - _ao40At > 6000) _axBad.Enqueue(_symbols);
            };
        }
        // in parallelo la telemetria FUNcube (AO-40 FEC, DBPSK): stessi simboli, altra trama
        var ao40 = new Ao40Framer();
        _slicer.Soft += ao40.Decision;
        ao40.Frame += (d, corr) =>
        {
            _ao40At = _symbols;
            _axBad.Clear();
            _pub.Publish(d, true, false, _slicer.SnrDb(), FuncubeText(d, corr));
        };
        ao40.Bad += () => _pub.Publish([], false, _carrier, 0);
    }

    /// <summary>
    /// Riga del registro per una trama AO-40 FEC: correzioni del Reed-Solomon e telemetria in chiaro se è del FUNcube-1,
    /// altrimenti i 256 byte in esadecimale.
    /// </summary>
    public static string FuncubeText(byte[] data, int corrected) => FuncubeTlm.Parse(data) is { } t
        ? $"[{t.Satellite} · {t.FrameType} · RS {corrected} corr.] " + t.Summary()
        : $"[FUNcube AO-40 FEC · {data.Length} byte · RS {corrected} corr.] " + Ax25.Hex(data);

    /// <summary>Audio reale (USB): la portante è attesa attorno a 1500 Hz.</summary>
    public void Process(ReadOnlySpan<float> audio)
    {
        if (_work.Length < 2 * audio.Length) _work = new float[2 * audio.Length];
        var w = _work.AsSpan(0, 2 * audio.Length);
        float acc = 0;
        int na = _abR.Length;
        var tr = new ReadOnlySpan<float>(_abR);
        var ti = new ReadOnlySpan<float>(_abI);
        for (int k = 0; k < audio.Length; k++)
        {
            float x = audio[k];
            acc += x * x;
            _ah[_apos] = _ah[_apos + na] = x;
            if (++_apos == na) _apos = 0;
            var win = new ReadOnlySpan<float>(_ah, _apos, na);
            w[2 * k] = System.Numerics.Tensors.TensorPrimitives.Dot(tr, win);
            w[2 * k + 1] = System.Numerics.Tensors.TensorPrimitives.Dot(ti, win);
        }
        if (audio.Length > 0) Stats.Level = MathF.Sqrt(acc / audio.Length);
        _mix.Process(w);
        Baseband(w);
    }

    /// <summary>Canale complesso I,Q interlacciato: la portante è attesa a 0 Hz.</summary>
    public void ProcessIq(ReadOnlySpan<float> iq)
    {
        if (_work.Length < iq.Length) _work = new float[iq.Length];
        var w = _work.AsSpan(0, iq.Length);
        iq.CopyTo(w);
        float acc = 0;
        for (int k = 0; k < iq.Length; k++) acc += iq[k] * iq[k];
        if (iq.Length > 0) Stats.Level = MathF.Sqrt(acc / (iq.Length / 2));
        Baseband(w);
    }

    private void Baseband(Span<float> w)
    {
        int need = w.Length / 2 / _dec.Factor + 2;
        if (_out.Length < 2 * need) _out = new float[2 * need];
        int m = _dec.Process(w, _out);
        int n = _mf.Length;
        var taps = new ReadOnlySpan<float>(_mf);
        for (int k = 0; k < m; k++)
        {
            float zi = _out[2 * k], zq = _out[2 * k + 1];
            // ricerca: campioni grezzi nella memoria circolare
            _acq[_acqPos] = new Complex(zi, zq);
            _acqPos = (_acqPos + 1) & (_acq.Length - 1);
            if (_acqFill < _acq.Length) _acqFill++;

            // oscillatore del Costas
            float c = (float)Math.Cos(_theta), s = (float)Math.Sin(_theta);
            float yi = zi * c + zq * s, yq = zq * c - zi * s;
            _hi[_mpos] = _hi[_mpos + n] = yi;
            _hq[_mpos] = _hq[_mpos + n] = yq;
            if (++_mpos == n) _mpos = 0;
            float i = System.Numerics.Tensors.TensorPrimitives.Dot(taps, new ReadOnlySpan<float>(_hi, _mpos, n));
            float q = System.Numerics.Tensors.TensorPrimitives.Dot(taps, new ReadOnlySpan<float>(_hq, _mpos, n));
            float p = i * i + q * q + 1e-20f;
            double e = i * q / p;
            _freq += _ki * e;
            _theta += _freq + _kp * e;
            if (_theta > Math.PI) _theta -= 2 * Math.PI; else if (_theta < -Math.PI) _theta += 2 * Math.PI;
            _lock += ((i * i - q * q) / p - _lock) * _lockA;
            _agc += (MathF.Sqrt(p) - _agc) * _agcA;

            // agganciato sopra 0,35; perso dopo 0,3 s sotto 0,15 (a 5 dB di Es/N0 l'indicatore sta attorno a 0,5)
            if (_lock > 0.35) { _carrier = true; _unlocked = 0; }
            else if (_lock < 0.15 && ++_unlocked > _fs2 * 0.3) _carrier = false;
            if (!_carrier && _lock < 0.2 && ++_sinceSearch >= 512 && _acqFill == _acq.Length)
            {
                _sinceSearch = 0;
                Search();
            }

            float d = i / MathF.Max(_agc, 1e-12f);
            _slicer.Sample(d);
            _eyeV[_eyePos] = d;
            _eyeP[_eyePos] = (float)_slicer.Phase;
            _eyePos = (_eyePos + 1) & (_eyeV.Length - 1);
        }
        Stats.Locked = _carrier && _slicer.Locked;
    }

    /// <summary>Stima della portante: riga più alta dello spettro di z² entro ±2·SearchHz, se spicca sul rumore.</summary>
    private void Search()
    {
        int n = _acq.Length;
        for (int k = 0; k < n; k++)
        {
            var z = _acq[(_acqPos + k) & (n - 1)];
            _fftBuf[k] = z * z * _win[k];
        }
        _fft.Transform(_fftBuf);
        int lim = (int)Math.Min(n / 2 - 2, 2 * SearchHz / _fs2 * n);
        double best = 0, sum = 0;
        int bi = 0, cnt = 0;
        for (int k = -lim; k <= lim; k++)
        {
            double m = _fftBuf[(k + n) & (n - 1)].Magnitude;
            sum += m;
            cnt++;
            if (m > best) { best = m; bi = k; }
        }
        if (best < 6 * sum / cnt) return;                 // nessuna riga: solo rumore
        // interpolazione parabolica del picco
        double a = _fftBuf[(bi - 1 + n) & (n - 1)].Magnitude, b = best, cc = _fftBuf[(bi + 1 + n) & (n - 1)].Magnitude;
        double den = a - 2 * b + cc;
        double frac = Math.Abs(den) > 1e-20 ? 0.5 * (a - cc) / den : 0;
        double df = (bi + frac) * _fs2 / n / 2;           // la riga è a 2·Δf
        // se l'anello è già lì vicino non lo si disturba: sta solo agganciando
        if (Math.Abs(df - _freq * _fs2 / (2 * Math.PI)) > 8) _freq = 2 * Math.PI * df / _fs2;
    }

    public (float[] Value, float[] Phase) Eye() => EyeRing.Copy(_eyeV, _eyeP, _eyePos);
}

/// <summary>
/// Trasmettitore BPSK per le prove e per la sorgente simulata: NRZI (e scrambler G3RUH, se richiesto), simboli
/// ±1 filtrati con un passa-basso a 0,6 × baud, cioè un inviluppo in banda base che si moltiplica per la portante.
/// </summary>
public sealed class BpskModulator(double sampleRate, double baud = 1200, bool g3ruh = false)
{
    private readonly G3ruhScrambler _scr = new();

    /// <summary>
    /// Codifica differenziale per la DBPSK della telemetria FUNcube: bit 1 = fase uguale, bit 0 = fase invertita.
    /// I livelli si passano a <see cref="Baseband"/> (con lo scrambler G3RUH spento).
    /// </summary>
    public static List<bool> Differential(IEnumerable<byte> bits, bool start = true)
    {
        var lev = new List<bool>();
        bool l = start;
        foreach (byte b in bits)
        {
            if (b == 0) l = !l;
            lev.Add(l);
        }
        return lev;
    }

    /// <summary>Inviluppo (±1 circa) per una sequenza di livelli NRZI (da <see cref="HdlcEncoder.Tones"/>).</summary>
    public float[] Baseband(IReadOnlyList<bool> nrzi)
    {
        double spb = sampleRate / baud;
        int len = (int)Math.Ceiling(nrzi.Count * spb);
        var lev = nrzi.Select(t => (g3ruh ? _scr.Scramble(t ? 1 : 0) : t ? 1 : 0) == 1 ? 1f : -1f).ToArray();
        var raw = new float[len];
        for (int k = 0; k < len; k++) raw[k] = lev[Math.Min(lev.Length - 1, (int)(k / spb))];
        int n = ((int)(spb * 4)) | 1;
        var h = Decimator.LowPass(n, 0.6 * baud / sampleRate);
        var y = new float[len];
        int m = n / 2;
        for (int k = 0; k < len; k++)
        {
            double acc = 0;
            for (int j = 0; j < n; j++)
            {
                int i = k + j - m;
                if (i >= 0 && i < len) acc += h[j] * raw[i];
            }
            y[k] = (float)acc;
        }
        return y;
    }
}
