// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;

namespace GroundSat.Core.Decoders;

/// <summary>
/// Demodulatore AFSK 1200 bit/s (Bell 202: mark 1200 Hz, space 2200 Hz) per AX.25, su audio reale a
/// qualunque frequenza di campionamento (scheda audio a 48 kHz o discriminatore FM dell'SDR a ~48,08 kHz).
/// <list type="bullet">
/// <item>Passa-banda 900…2500 Hz, poi due correlatori complessi lunghi un bit: |Σ x·e^(−jω₁n)| e
/// |Σ x·e^(−jω₂n)|, con somme mobili.</item>
/// <item>Le due ampiezze si normalizzano ciascuna sul proprio inviluppo (attacco veloce, rilascio lento),
/// così la differenza dipende poco dalla preenfasi del trasmettitore e dalla deenfasi della radio.</item>
/// <item>Più decisori in parallelo, con pesi diversi del tono space (0,5…2), ognuno con il suo anello di
/// clock, NRZI e HDLC: è il metodo dei «multi-slicer» di Dire Wolf, scritto qui da zero. La stessa trama
/// trovata da più decisori si pubblica una volta sola.</item>
/// <item>Clock: fase da 0 a 1 per bit, il bit si legge a 1; a ogni cambio di tono la fase si tira verso
/// 0,5 (più forte finché non c'è aggancio).</item>
/// </list>
/// </summary>
public sealed class Afsk1200Decoder : IAudioDecoder, IEyeSource
{
    private const double Baud = 1200, Mark = 1200, Space = 2200;
    private static readonly float[] SpaceGains = [0.5f, 0.71f, 1f, 1.41f, 2f];

    private readonly double _fs;
    private readonly float[] _bp;              // passa-banda
    private readonly float[] _hist;
    private int _hpos;
    private readonly int _len;                 // campioni in un bit (correlatori)
    private readonly float[] _mI, _mQ, _sI, _sQ;
    private float _smI, _smQ, _ssI, _ssQ;
    private int _cpos;
    private double _phM, _phS;
    private readonly double _dM, _dS;
    private float _envM = 1e-6f, _envS = 1e-6f;
    private readonly float _att, _rel;
    private readonly Slicer[] _slicers;
    private readonly Dictionary<string, DateTime> _recent = new();
    private long _n;

    // occhio: ultimi valori del decisore centrale con la fase del clock
    private readonly float[] _eyeV = new float[4096];
    private readonly float[] _eyeP = new float[4096];
    private int _eyePos;

    private readonly bool _raw;
    public string Name { get; }
    public double SampleRate => _fs;
    public double SamplesPerBit => _fs / Baud;
    public DecoderStats Stats { get; } = new();
    public event Action<DecodedFrame>? Frame;

    public Afsk1200Decoder(double sampleRate, string name = DecoderCatalog.Ax25Afsk1200)
    {
        Name = name;
        _raw = DecoderCatalog.IsRaw(name);
        _fs = sampleRate;
        int nbp = ((int)(sampleRate / 1200 * 4)) | 1;                   // ~4 bit di risposta
        var lp = Decimator.LowPass(nbp, 1100 / sampleRate);             // ±1100 Hz attorno a 1700 Hz
        _bp = new float[nbp];
        double m = (nbp - 1) / 2.0, w0 = 2 * Math.PI * 1700 / sampleRate;
        for (int i = 0; i < nbp; i++) _bp[i] = (float)(2 * lp[i] * Math.Cos(w0 * (i - m)));
        _hist = new float[2 * nbp];
        _len = Math.Max(4, (int)Math.Round(sampleRate / Baud));
        _mI = new float[_len]; _mQ = new float[_len]; _sI = new float[_len]; _sQ = new float[_len];
        _dM = 2 * Math.PI * Mark / sampleRate;
        _dS = 2 * Math.PI * Space / sampleRate;
        _att = (float)(1 - Math.Exp(-1 / (sampleRate * 0.002)));       // 2 ms
        _rel = (float)(1 - Math.Exp(-1 / (sampleRate * 0.5)));         // 0,5 s
        _slicers = SpaceGains.Select(g => new Slicer(this, g, Baud / sampleRate)).ToArray();
    }

    public void Process(ReadOnlySpan<float> audio)
    {
        int nbp = _bp.Length;
        var taps = new ReadOnlySpan<float>(_bp);
        float levelAcc = 0;
        for (int k = 0; k < audio.Length; k++)
        {
            float x0 = audio[k];
            levelAcc += x0 * x0;
            _hist[_hpos] = _hist[_hpos + nbp] = x0;
            if (++_hpos == nbp) _hpos = 0;
            float x = System.Numerics.Tensors.TensorPrimitives.Dot(taps, new ReadOnlySpan<float>(_hist, _hpos, nbp));

            // correlatori a somma mobile lunga un bit
            float cm = (float)Math.Cos(_phM), sm = (float)Math.Sin(_phM);
            float cs = (float)Math.Cos(_phS), ss = (float)Math.Sin(_phS);
            _phM += _dM; if (_phM > Math.PI) _phM -= 2 * Math.PI;
            _phS += _dS; if (_phS > Math.PI) _phS -= 2 * Math.PI;
            float mi = x * cm, mq = -x * sm, si = x * cs, sq = -x * ss;
            _smI += mi - _mI[_cpos]; _smQ += mq - _mQ[_cpos];
            _ssI += si - _sI[_cpos]; _ssQ += sq - _sQ[_cpos];
            _mI[_cpos] = mi; _mQ[_cpos] = mq; _sI[_cpos] = si; _sQ[_cpos] = sq;
            if (++_cpos == _len) _cpos = 0;
            if ((++_n & 0xFFFF) == 0)
            {
                // ricalcolo esatto delle somme: niente deriva d'arrotondamento
                _smI = _mI.Sum(); _smQ = _mQ.Sum(); _ssI = _sI.Sum(); _ssQ = _sQ.Sum();
            }
            float am = MathF.Sqrt(_smI * _smI + _smQ * _smQ);
            float asp = MathF.Sqrt(_ssI * _ssI + _ssQ * _ssQ);
            _envM += (am > _envM ? _att : _rel) * (am - _envM);
            _envS += (asp > _envS ? _att : _rel) * (asp - _envS);
            float nm = am / MathF.Max(_envM, 1e-9f), ns = asp / MathF.Max(_envS, 1e-9f);

            foreach (var s in _slicers) s.Sample(nm - s.Gain * ns);

            var c = _slicers[_slicers.Length / 2];
            _eyeV[_eyePos] = nm - ns;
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
            // una trama sbagliata conta solo se c'era un segnale dati (clock agganciato: il rumore da solo
            // produce qualche «trama» al minuto) e nessun decisore l'ha presa giusta nello stesso momento
            if (from == _slicers[_slicers.Length / 2] && from.Locked) Stats.PendingBad(now);
            return;
        }
        if (_raw && frame.Length < Ax25.MinFrame && !from.Locked) return;      // cortissima: potrebbe uscire dal rumore
        string key = Convert.ToHexString(frame);
        foreach (var old in _recent.Where(kv => (now - kv.Value).TotalSeconds > 2).Select(kv => kv.Key).ToList())
            _recent.Remove(old);
        if (_recent.ContainsKey(key)) return;
        _recent[key] = now;
        Stats.Good(now);
        Frame?.Invoke(new DecodedFrame(now, true, Name, frame, _raw ? Ax25.RawText(frame) : Ax25.ToText(frame), from.SnrDb));
    }

    /// <summary>Un decisore: soglia con peso del tono space, anello del clock, NRZI e HDLC.</summary>
    private sealed class Slicer
    {
        private readonly Afsk1200Decoder _owner;
        private readonly double _step;
        private readonly HdlcDeframer _hdlc;
        private bool _last, _lastTone;
        private int _transitions, _goodTransitions;
        // medie di d e d² negli istanti di lettura, separate per mark (+) e space (−)
        private double _mp = 1, _mp2 = 1, _mn = -1, _mn2 = 1;

        public float Gain { get; }
        public double Phase { get; private set; }
        public bool Locked { get; private set; }
        /// <summary>
        /// SNR dell'occhio all'ultima trama (dB): (semidistanza fra i livelli medi di mark e space)² sulla
        /// varianza media dei due livelli, negli istanti di lettura degli ultimi ~50 bit. È il rapporto che
        /// decide gli errori, non quello in RF; i livelli sono separati perché con il peso del tono space
        /// diverso da 1 mark e space non hanno la stessa ampiezza.
        /// </summary>
        public double SnrDb { get; private set; }

        public Slicer(Afsk1200Decoder owner, float gain, double step)
        {
            _owner = owner;
            Gain = gain;
            _step = step;
            _hdlc = new HdlcDeframer(owner._raw);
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
            bool tone = d > 0;
            if (tone != _last)
            {
                // cambio di tono: dovrebbe cadere a metà fra due istanti di lettura (fase 0,5)
                double err = Phase - 0.5;
                _transitions++;
                if (Math.Abs(err) < 0.2) _goodTransitions++;
                Phase -= err * (Locked ? 0.25 : 0.5);
                if (_transitions >= 32)
                {
                    Locked = _goodTransitions >= 24;
                    _transitions = _goodTransitions = 0;
                }
            }
            _last = tone;
            Phase += _step;
            if (Phase >= 1)
            {
                Phase -= 1;
                const double a = 0.04;                         // ~25 bit per livello, ~50 in tutto
                if (tone) { _mp += (d - _mp) * a; _mp2 += (d * d - _mp2) * a; }
                else { _mn += (d - _mn) * a; _mn2 += (d * d - _mn2) * a; }
                int bit = tone == _lastTone ? 1 : 0;          // NRZI: nessun cambio = 1
                _lastTone = tone;
                _hdlc.Bit(bit);
            }
        }
    }
}

/// <summary>Generatore AFSK 1200 a fase continua (per le prove e per la sorgente simulata).</summary>
public sealed class Afsk1200Modulator(double sampleRate)
{
    private double _phase, _bitPos;

    /// <summary>Audio (±1) per una sequenza di toni (true = mark 1200 Hz).</summary>
    public float[] Modulate(IReadOnlyList<bool> tones, float amplitude = 0.5f)
    {
        double spb = sampleRate / 1200;
        int n = (int)Math.Ceiling(tones.Count * spb);
        var y = new float[n];
        for (int k = 0; k < n; k++)
        {
            int b = Math.Min(tones.Count - 1, (int)(_bitPos));
            double f = tones[b] ? 1200 : 2200;
            y[k] = (float)(amplitude * Math.Sin(_phase));
            _phase += 2 * Math.PI * f / sampleRate;
            if (_phase > Math.PI) _phase -= 2 * Math.PI;
            _bitPos += 1 / spb;
        }
        _bitPos = 0;
        return y;
    }
}
