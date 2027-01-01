// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text;
using GroundSat.Core.Sdr;

namespace GroundSat.Core.Decoders;

/// <summary>
/// Testo ASCII in AFSK 1200 bit/s senza protocollo, come la telemetria di UO-11 (e di UO-9): toni da 1200 e 2400 Hz, ogni
/// carattere con un bit di start, 7 di dati (prima il meno significativo), parità pari e due di stop; uno solo va bene lo stesso.
/// <list type="bullet">
/// <item>Due correlatori lunghi un bit, a 1200 e 2400 Hz (ortogonali), ognuno normalizzato sul proprio inviluppo; la soglia sta a metà
/// fra i livelli medi dei due toni, così la deenfasi della radio non conta.</item>
/// <item>Quale tono sia l'«1» cambia da satellite a satellite, e le fonti su UO-11 non concordano: si provano tutti e due i versi.</item>
/// <item>L'inizio dei caratteri si trova cercando sei caratteri validi di fila; poi la cadenza si mantiene, e un carattere con la parità
/// sbagliata diventa «·». Persa la cadenza, o sul solo rumore, non esce testo.</item>
/// </list>
/// </summary>
public sealed class AfskTextDecoder : IAudioDecoder, IEyeSource
{
    private const double Baud = 1200, Low = 1200, High = 2400;

    private readonly double _fs, _step, _dL, _dH;
    private readonly float[] _bp, _hist;
    private int _hpos, _cpos;
    private readonly int _len;
    private readonly float[] _lI, _lQ, _hI, _hQ;
    private float _slI, _slQ, _shI, _shQ;
    private double _phL, _phH;
    private float _envL = 1e-6f, _envH = 1e-6f;
    private readonly float _att, _rel;
    private long _n;

    private double _phase;
    private bool _tone;
    private int _transitions, _goodTransitions;
    private bool _clock;
    private double _mp = 1, _mp2 = 1, _mn = -1, _mn2 = 1;

    private readonly AsciiFramer _direct, _inverse;      // «1» = 1200 Hz, «1» = 2400 Hz

    private readonly float[] _eyeV = new float[4096];
    private readonly float[] _eyeP = new float[4096];
    private int _eyePos;

    public string Name => DecoderCatalog.AfskText;
    public double SampleRate => _fs;
    public double SamplesPerBit => _fs / Baud;
    public DecoderStats Stats { get; } = new();
    public event Action<DecodedFrame>? Frame;

    public AfskTextDecoder(double sampleRate)
    {
        _fs = sampleRate;
        _step = Baud / sampleRate;
        int nbp = ((int)(sampleRate / 1200 * 4)) | 1;
        var lp = Decimator.LowPass(nbp, 1300 / sampleRate);             // ±1300 Hz attorno a 1800 Hz
        _bp = new float[nbp];
        double m = (nbp - 1) / 2.0, w0 = 2 * Math.PI * 1800 / sampleRate;
        for (int i = 0; i < nbp; i++) _bp[i] = (float)(2 * lp[i] * Math.Cos(w0 * (i - m)));
        _hist = new float[2 * nbp];
        _len = Math.Max(4, (int)Math.Round(sampleRate / Baud));
        _lI = new float[_len]; _lQ = new float[_len]; _hI = new float[_len]; _hQ = new float[_len];
        _dL = 2 * Math.PI * Low / sampleRate;
        _dH = 2 * Math.PI * High / sampleRate;
        _att = (float)(1 - Math.Exp(-1 / (sampleRate * 0.002)));
        _rel = (float)(1 - Math.Exp(-1 / (sampleRate * 0.5)));
        _direct = new AsciiFramer(Publish);
        _inverse = new AsciiFramer(Publish);
    }

    public void Process(ReadOnlySpan<float> audio)
    {
        int nbp = _bp.Length;
        var taps = new ReadOnlySpan<float>(_bp);
        float level = 0;
        foreach (float x0 in audio)
        {
            level += x0 * x0;
            _hist[_hpos] = _hist[_hpos + nbp] = x0;
            if (++_hpos == nbp) _hpos = 0;
            float x = System.Numerics.Tensors.TensorPrimitives.Dot(taps, new ReadOnlySpan<float>(_hist, _hpos, nbp));

            float li = x * (float)Math.Cos(_phL), lq = -x * (float)Math.Sin(_phL);
            float hi = x * (float)Math.Cos(_phH), hq = -x * (float)Math.Sin(_phH);
            _phL += _dL; if (_phL > Math.PI) _phL -= 2 * Math.PI;
            _phH += _dH; if (_phH > Math.PI) _phH -= 2 * Math.PI;
            _slI += li - _lI[_cpos]; _slQ += lq - _lQ[_cpos];
            _shI += hi - _hI[_cpos]; _shQ += hq - _hQ[_cpos];
            _lI[_cpos] = li; _lQ[_cpos] = lq; _hI[_cpos] = hi; _hQ[_cpos] = hq;
            if (++_cpos == _len) _cpos = 0;
            if ((++_n & 0xFFFF) == 0) { _slI = _lI.Sum(); _slQ = _lQ.Sum(); _shI = _hI.Sum(); _shQ = _hQ.Sum(); }
            float al = MathF.Sqrt(_slI * _slI + _slQ * _slQ), ah = MathF.Sqrt(_shI * _shI + _shQ * _shQ);
            _envL += (al > _envL ? _att : _rel) * (al - _envL);
            _envH += (ah > _envH ? _att : _rel) * (ah - _envH);
            Sample(al / MathF.Max(_envL, 1e-9f) - ah / MathF.Max(_envH, 1e-9f));
        }
        if (audio.Length > 0) Stats.Level = MathF.Sqrt(level / audio.Length);
        Stats.Locked = _direct.Locked || _inverse.Locked;
    }

    private void Sample(float d)
    {
        double mid = Math.Clamp(0.5 * (_mp + _mn), -0.5, 0.5);
        bool tone = d > mid;
        if (tone != _tone)
        {
            double err = _phase - 0.5;
            _transitions++;
            if (Math.Abs(err) < 0.2) _goodTransitions++;
            _phase -= err * (_clock ? 0.15 : 0.5);
            if (_transitions >= 32)
            {
                _clock = _goodTransitions >= 24;
                _transitions = _goodTransitions = 0;
            }
        }
        _tone = tone;
        _eyeV[_eyePos] = d;
        _eyeP[_eyePos] = (float)_phase;
        _eyePos = (_eyePos + 1) & (_eyeV.Length - 1);
        _phase += _step;
        if (_phase < 1) return;
        _phase -= 1;
        const double a = 0.04;
        if (tone) { _mp += (d - _mp) * a; _mp2 += (d * d - _mp2) * a; }
        else { _mn += (d - _mn) * a; _mn2 += (d * d - _mn2) * a; }
        // agganciato un verso, l'altro tace: lo stesso segnale non può dare due testi
        if (!_inverse.Locked) _direct.Bit(tone);
        if (!_direct.Locked) _inverse.Bit(!tone);
        else _inverse.Reset();
        if (_inverse.Locked) _direct.Reset();
    }

    private void Publish(string line)
    {
        double v = 0.5 * (Math.Max(0, _mp2 - _mp * _mp) + Math.Max(0, _mn2 - _mn * _mn)), half = 0.5 * (_mp - _mn);
        double snr = Math.Min(40, 10 * Math.Log10(half * half / Math.Max(v, 1e-12)));
        var now = DateTime.UtcNow;
        Stats.Good(now);
        Frame?.Invoke(new DecodedFrame(now, true, Name, Encoding.Latin1.GetBytes(line), line, snr));
    }

    public (float[] Value, float[] Phase) Eye()
    {
        int n = _eyeV.Length, p = _eyePos;
        var v = new float[n];
        var ph = new float[n];
        for (int i = 0; i < n; i++) { v[i] = _eyeV[(p + i) & (n - 1)]; ph[i] = _eyeP[(p + i) & (n - 1)]; }
        return (v, ph);
    }
}

/// <summary>Dai bit ai caratteri (start, 7 dati, parità pari, 1 o 2 stop) e dai caratteri alle righe.</summary>
public sealed class AsciiFramer(Action<string> line)
{
    private const int Hunt = 6, MaxLine = 120;
    public const char BadChar = '·';

    private readonly List<bool> _b = [];
    private readonly StringBuilder _line = new();
    private int _period, _idle;         // _period 0: cadenza non trovata
    private uint _last;                 // esito degli ultimi 16 caratteri (1 = sbagliato)

    public bool Locked => _period > 0;

    public void Reset()
    {
        _b.Clear();
        _line.Clear();
        _period = _idle = 0;
        _last = 0;
    }

    public void Bit(bool one)
    {
        _b.Add(one);
        if (_period == 0) Search();
        if (_period > 0) Read();
    }

    private bool Valid(int i, int period, out int c)
    {
        c = Char(i, out bool ok);
        return ok && !_b[i] && (period == 10 || _b[i + 10]);
    }

    /// <summary>Carattere che comincia al bit i; ok se parità e primo stop sono giusti.</summary>
    private int Char(int i, out bool ok)
    {
        int c = 0, ones = 0;
        for (int k = 0; k < 7; k++) if (_b[i + 1 + k]) { c |= 1 << k; ones++; }
        if (_b[i + 8]) ones++;
        ok = (ones & 1) == 0 && _b[i + 9];
        return c;
    }

    private void Search()
    {
        foreach (int period in (ReadOnlySpan<int>)[11, 10])
        {
            int i = _b.Count - Hunt * period;
            if (i < 0) continue;
            int text = 0, distinct = 0;
            bool all = true;
            for (int k = 0, prev = -1; k < Hunt && all; k++)
            {
                all = Valid(i + k * period, period, out int c);
                if (c is >= 32 and < 127 or 13 or 10) text++;
                if (c != prev) distinct++;
                prev = c;
            }
            if (!all || text < Hunt - 1 || distinct < 2) continue;
            _b.RemoveRange(0, i);
            _period = period;
            _last = 0;
            return;
        }
        if (_b.Count > 4 * Hunt * 11) _b.RemoveRange(0, 2 * Hunt * 11);
    }

    private void Read()
    {
        // servono due caratteri interi, per decidere se un bit di start mancante è un errore o una pausa
        while (_period > 0 && _b.Count >= 2 * _period + 1)
        {
            int c = Char(0, out bool ok);
            if (_b[0] && !(ok && !_b[_period] && c != 127))
            {
                _b.RemoveAt(0);                          // pausa: la linea resta a 1
                if (++_idle > 1200) Drop();
                continue;
            }
            _idle = 0;
            _b.RemoveRange(0, _period);
            _last = (_last << 1 | (ok ? 0u : 1u)) & 0xFFFF;
            if (System.Numerics.BitOperations.PopCount(_last) >= 7) { Drop(); return; }
            if (!ok) _line.Append(BadChar);
            else if (c is 13 or 10) EndLine();
            else if (c == 9) _line.Append(' ');
            else if (c is >= 32 and < 127) _line.Append((char)c);
            if (_line.Length >= MaxLine) EndLine();
        }
    }

    private void Drop()
    {
        // gli ultimi caratteri, quasi tutti sbagliati, sono già rumore
        string s = _line.ToString().TrimEnd(BadChar, ' ');
        _line.Clear();
        _line.Append(s);
        EndLine();
        Reset();
    }

    private void EndLine()
    {
        string s = _line.ToString().TrimEnd();
        int bad = s.Count(ch => ch == BadChar);
        _line.Clear();
        if (s.Length >= 2 && bad * 3 <= s.Length) line(s);
    }
}

/// <summary>Generatore di testo in AFSK (per le prove e per il satellite simulato).</summary>
public static class AfskTextModulator
{
    /// <param name="highIsOne">true: «1» = 2400 Hz; false: «1» = 1200 Hz.</param>
    public static float[] Modulate(string text, double sampleRate, bool highIsOne = false, int stopBits = 2, float amplitude = 0.5f, double highHz = 2400)
    {
        var bits = new List<bool>(Enumerable.Repeat(true, 60));
        foreach (char ch in text)
        {
            int c = ch & 127;
            bits.Add(false);
            for (int k = 0; k < 7; k++) bits.Add((c >> k & 1) != 0);
            bits.Add((System.Numerics.BitOperations.PopCount((uint)c) & 1) != 0);
            for (int k = 0; k < stopBits; k++) bits.Add(true);
        }
        bits.AddRange(Enumerable.Repeat(true, 60));
        double spb = sampleRate / 1200, ph = 0;
        var y = new float[(int)(bits.Count * spb)];
        for (int n = 0; n < y.Length; n++)
        {
            bool one = bits[Math.Min(bits.Count - 1, (int)(n / spb))];
            y[n] = (float)(amplitude * Math.Sin(ph));
            ph += 2 * Math.PI * (one == highIsOne ? highHz : 1200) / sampleRate;
            if (ph > Math.PI) ph -= 2 * Math.PI;
        }
        return y;
    }
}
