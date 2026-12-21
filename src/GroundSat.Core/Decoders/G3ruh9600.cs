// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;

namespace GroundSat.Core.Decoders;

/// <summary>
/// Scrambler G3RUH (polinomio 1 + x¹² + x¹⁷): in trasmissione u[n] = d[n] ⊕ u[n−12] ⊕ u[n−17]; in
/// ricezione il descrambler è autosincronizzante, d[n] = u[n] ⊕ u[n−12] ⊕ u[n−17] sui bit ricevuti, e
/// dopo 17 bit è allineato. Un bit sbagliato in ricezione ne guasta tre.
/// </summary>
public sealed class G3ruhScrambler
{
    private int _sr;   // bit 0 = il più recente sulla linea (trasmesso o ricevuto)

    public int Scramble(int bit)
    {
        int u = (bit ^ (_sr >> 11) ^ (_sr >> 16)) & 1;
        _sr = (_sr << 1) | u;
        return u;
    }

    public int Descramble(int bit)
    {
        int d = (bit ^ (_sr >> 11) ^ (_sr >> 16)) & 1;
        _sr = (_sr << 1) | (bit & 1);
        return d;
    }
}

/// <summary>Sorgente dei dati per il diagramma a occhio della scheda Decoder.</summary>
public interface IEyeSource
{
    /// <summary>Ultimi valori del decisore centrale e fase del clock (0…1, lettura a 0), dal più vecchio.</summary>
    (float[] Value, float[] Phase) Eye();
    /// <summary>Campioni per bit (per scegliere quanti bit disegnare).</summary>
    double SamplesPerBit { get; }
}

/// <summary>
/// Demodulatore G3RUH 9600 bit/s per AX.25: FSK diretta in FM della banda base filtrata, dati NRZI e
/// scrambler 1 + x¹² + x¹⁷. Lavora sull'uscita piatta di un discriminatore FM (quella «9600» della radio
/// o il discriminatore dell'SDR), da 34 kHz di campionamento in su (3,5 campioni per bit).
/// <list type="bullet">
/// <item>Passa-basso a 0,75 × baud: il miglior compromesso misurato fra rumore e interferenza fra i simboli
/// (0,5 e 0,9 × baud perdono 1–2 dB).</item>
/// <item>Livello e continua: inseguitori dei picchi positivo e negativo (attacco 1 ms, rilascio 0,2 s); la
/// soglia sta a metà, così un errore di frequenza residuo (Doppler non corretto, deriva dell'oscillatore)
/// non sposta la decisione. Il segnale si normalizza sulla semi-escursione fra i picchi.</item>
/// <item>Più decisori con soglie spostate di −0,3…+0,3 della semi-escursione, ognuno con il suo anello di
/// clock, descrambler, NRZI e HDLC; la stessa trama trovata da più decisori si pubblica una volta.</item>
/// <item>Clock: a ~5 campioni per bit l'istante del passaggio per la soglia e il valore all'istante di
/// lettura si interpolano linearmente fra due campioni, invece di prendere il campione più vicino.</item>
/// </list>
/// </summary>
public sealed class G3ruh9600Decoder : IAudioDecoder, IEyeSource
{
    private static readonly float[] Offsets = [-0.3f, -0.15f, 0f, 0.15f, 0.3f];

    private readonly double _fs, _baud;
    private readonly float[] _lp;
    private readonly float[] _hist;
    private int _hpos;
    private float _pk = 1e-6f, _nk = -1e-6f;
    private readonly float _att, _rel;
    private readonly Slicer[] _slicers;
    private readonly Dictionary<string, DateTime> _recent = new();

    private readonly float[] _eyeV = new float[4096];
    private readonly float[] _eyeP = new float[4096];
    private int _eyePos;

    public string Name { get; }
    public double SampleRate => _fs;
    public double SamplesPerBit => _fs / _baud;
    public DecoderStats Stats { get; } = new();
    public event Action<DecodedFrame>? Frame;

    public G3ruh9600Decoder(double sampleRate, double baud = 9600, string name = DecoderCatalog.Ax25G3ruh9600)
    {
        if (sampleRate < 3.5 * baud) throw new ArgumentOutOfRangeException(nameof(sampleRate), $"servono almeno {3.5 * baud:0} campioni/s");
        _fs = sampleRate;
        _baud = baud;
        Name = name;
        int n = ((int)(sampleRate / baud * 6)) | 1;                       // ~6 bit di risposta
        _lp = Decimator.LowPass(n, 0.75 * baud / sampleRate);
        _hist = new float[2 * n];
        _att = (float)(1 - Math.Exp(-1 / (sampleRate * 0.001)));
        _rel = (float)(1 - Math.Exp(-1 / (sampleRate * 0.2)));
        _slicers = Offsets.Select(o => new Slicer(this, o, baud / sampleRate)).ToArray();
    }

    public void Process(ReadOnlySpan<float> audio)
    {
        int n = _lp.Length;
        var taps = new ReadOnlySpan<float>(_lp);
        float levelAcc = 0;
        var c = _slicers[_slicers.Length / 2];
        for (int k = 0; k < audio.Length; k++)
        {
            float x0 = audio[k];
            levelAcc += x0 * x0;
            _hist[_hpos] = _hist[_hpos + n] = x0;
            if (++_hpos == n) _hpos = 0;
            float x = System.Numerics.Tensors.TensorPrimitives.Dot(taps, new ReadOnlySpan<float>(_hist, _hpos, n));

            _pk += (x > _pk ? _att : _rel) * (x - _pk);
            _nk += (x < _nk ? _att : _rel) * (x - _nk);
            float mid = 0.5f * (_pk + _nk), half = MathF.Max(0.5f * (_pk - _nk), 1e-9f);
            float d = (x - mid) / half;

            foreach (var s in _slicers) s.Sample(d);

            _eyeV[_eyePos] = d;
            _eyeP[_eyePos] = (float)c.Phase;
            _eyePos = (_eyePos + 1) & (_eyeV.Length - 1);
        }
        if (audio.Length > 0) Stats.Level = MathF.Sqrt(levelAcc / audio.Length);
        Stats.Locked = _slicers.Any(s => s.Locked);
    }

    public (float[] Value, float[] Phase) Eye()
    {
        int n = _eyeV.Length, p = _eyePos;
        var v = new float[n];
        var ph = new float[n];
        for (int i = 0; i < n; i++)
        {
            v[i] = _eyeV[(p + i) & (n - 1)];
            ph[i] = _eyeP[(p + i) & (n - 1)];
        }
        return (v, ph);
    }

    private void OnFrame(byte[] frame, bool ok, Slicer from)
    {
        var now = DateTime.UtcNow;
        if (!ok)
        {
            if (from == _slicers[_slicers.Length / 2] && from.Locked) Stats.PendingBad(now);
            return;
        }
        string key = Convert.ToHexString(frame);
        foreach (var old in _recent.Where(kv => (now - kv.Value).TotalSeconds > 2).Select(kv => kv.Key).ToList())
            _recent.Remove(old);
        if (_recent.ContainsKey(key)) return;
        _recent[key] = now;
        Stats.Good(now);
        Frame?.Invoke(new DecodedFrame(now, true, Name, frame, Ax25.ToText(frame), from.SnrDb));
    }

    /// <summary>Un decisore: soglia spostata, clock con interpolazione, descrambler, NRZI e HDLC.</summary>
    private sealed class Slicer
    {
        private readonly G3ruh9600Decoder _owner;
        private readonly float _thr;
        private readonly double _step;
        private readonly HdlcDeframer _hdlc = new();
        private readonly G3ruhScrambler _scr = new();
        private float _prev;
        private int _lastLevel;
        private int _transitions, _goodTransitions;
        private double _mp = 1, _mp2 = 1, _mn = -1, _mn2 = 1;

        public double Phase { get; private set; }
        public bool Locked { get; private set; }
        /// <summary>SNR dell'occhio all'ultima trama (dB), come nel decoder AFSK: livelli +/− separati.</summary>
        public double SnrDb { get; private set; }

        public Slicer(G3ruh9600Decoder owner, float thr, double step)
        {
            _owner = owner;
            _thr = thr;
            _step = step;
            _hdlc.Frame += (f, ok) =>
            {
                double v = 0.5 * (Math.Max(0, _mp2 - _mp * _mp) + Math.Max(0, _mn2 - _mn * _mn));
                double half = 0.5 * (_mp - _mn);
                SnrDb = Math.Min(40, 10 * Math.Log10(half * half / Math.Max(v, 1e-12)));
                _owner.OnFrame(f, ok, this);
            };
        }

        public void Sample(float d)
        {
            float a = _prev - _thr, b = d - _thr;
            double p0 = Phase;
            if ((a > 0) != (b > 0))
            {
                // passaggio per la soglia fra i due campioni: dovrebbe cadere a metà fra due letture
                double u = a / (a - b);
                double pc = p0 + u * _step;
                if (pc >= 1) pc -= 1;
                double err = pc - 0.5;
                _transitions++;
                if (Math.Abs(err) < 0.2) _goodTransitions++;
                Phase -= err * (Locked ? 0.1 : 0.5);
                if (_transitions >= 32)
                {
                    Locked = _goodTransitions >= 24;
                    _transitions = _goodTransitions = 0;
                }
                p0 = Phase;
            }
            Phase = p0 + _step;
            if (Phase >= 1)
            {
                Phase -= 1;
                // istante di lettura (fase 1) fra i due campioni
                double t = Math.Clamp((1 - p0) / _step, 0, 1);
                float v = (float)(_prev + t * (d - _prev)) - _thr;
                const double k = 0.04;
                if (v > 0) { _mp += (v - _mp) * k; _mp2 += (v * v - _mp2) * k; }
                else { _mn += (v - _mn) * k; _mn2 += (v * v - _mn2) * k; }
                int level = v > 0 ? 1 : 0;
                int nrzi = _scr.Descramble(level);
                int bit = nrzi == _lastLevel ? 1 : 0;           // NRZI: nessun cambio = 1
                _lastLevel = nrzi;
                _hdlc.Bit(bit);
            }
            _prev = d;
        }
    }
}

/// <summary>
/// Trasmettitore G3RUH per le prove e per la sorgente simulata: NRZI, scrambler, livelli ±1 filtrati con
/// un passa-basso a 0,6 × baud (come il filtro di trasmissione), alla frequenza di campionamento voluta.
/// </summary>
public sealed class G3ruhModulator(double sampleRate, double baud = 9600)
{
    private readonly G3ruhScrambler _scr = new();

    /// <summary>Banda base (±<paramref name="amplitude"/>) per una sequenza di livelli NRZI (da <see cref="HdlcEncoder.Tones"/>).</summary>
    public float[] Modulate(IReadOnlyList<bool> nrzi, float amplitude = 0.9f)
    {
        double spb = sampleRate / baud;
        int len = (int)Math.Ceiling(nrzi.Count * spb);
        var raw = new float[len];
        var lev = nrzi.Select(t => _scr.Scramble(t ? 1 : 0) == 1 ? 1f : -1f).ToArray();
        for (int k = 0; k < len; k++) raw[k] = lev[Math.Min(lev.Length - 1, (int)(k / spb))];
        int n = ((int)(spb * 6)) | 1;
        var h = Decimator.LowPass(n, 0.6 * baud / sampleRate);
        var y = new float[len];
        int m = n / 2;
        for (int k = 0; k < len; k++)
        {
            double acc = 0;
            for (int j = 0; j < n; j++)
            {
                int i = k + j - m;
                acc += h[j] * (i < 0 ? -1 : i >= len ? raw[len - 1] : raw[i]);
            }
            y[k] = (float)(amplitude * acc);
        }
        return y;
    }
}
