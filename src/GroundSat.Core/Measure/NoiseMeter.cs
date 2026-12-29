// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Concurrent;
using System.Numerics;
using GroundSat.Core.Sdr;

namespace GroundSat.Core.Measure;

/// <summary>Una lettura della potenza di rumore.</summary>
/// <param name="Db">Potenza nella banda misurata (dB rispetto al fondo scala dell'SDR); NaN se non resta banda libera.</param>
/// <param name="Seconds">Tempo di misura.</param>
/// <param name="Excluded">Parte della banda scartata perché occupata da segnali (0…1).</param>
/// <param name="InputDb">Livello all'ingresso dell'ADC, su tutta la banda dell'SDR (dBFS).</param>
/// <param name="Clipped">Parte dei campioni al fondo scala.</param>
public readonly record struct NoiseReading(DateTime Utc, double Db, double Seconds, double Excluded, double InputDb, double Clipped);

/// <summary>
/// Potenza del rumore in una banda centrata sulla sintonia dell'SDR, per misurare Sole, Luna, cielo e terra dalla IF di un
/// transverter. Si sommano le potenze lineari delle righe della FFT, tolte quelle occupate da segnali.
/// <para>All'inizio si impara la forma della banda (<see cref="LearnS"/>): il livello è poi il rapporto fra la potenza ricevuta e
/// quella forma, sulle sole righe libere. Così scartare una riga non sposta la lettura, anche se la banda non è piatta.</para>
/// <see cref="Process"/> si chiama dal thread dei campioni; le letture si prendono da <see cref="Readings"/>.
/// </summary>
public sealed class NoiseMeter
{
    public const double BlockS = 0.1, LearnS = 1, SettleS = 0.3;
    /// <summary>Banda voluta; con una sorgente lenta è la parte piatta che c'è.</summary>
    public const double WantedBandHz = 1_500_000;
    private const double FlatPart = 0.6, SlowS = 3, DcHz = 3_000;
    /// <summary>Oltre questa velocità si usa solo una parte dei campioni: la precisione basta e il PC non si affatica.</summary>
    private const double MaxRate = 3e6;
    private const int Segment = 64;
    private const float FullScale = 0.985f;

    private readonly double _fs;
    private readonly int _n, _bins, _perBlock, _pause;
    private readonly Fft _fft;
    private readonly float[] _window;
    private readonly double _norm;
    private readonly Complex[] _buf;
    private readonly double[] _acc, _shape, _ratio, _slow;
    private readonly bool[] _out, _busy;
    private readonly double[] _median = new double[Segment + 1];
    private int _fill, _skip, _ffts, _learned;
    private double _learnedFfts, _slowWeight, _input;
    private long _settle, _clip, _raw, _blockSamples, _centre = long.MinValue;
    private volatile bool _restart = true;

    public double BandHz { get; }
    public ConcurrentQueue<NoiseReading> Readings { get; } = new();
    /// <summary>Livello all'ingresso mentre si impara la forma della banda, quando non ci sono ancora letture: serve a regolare il guadagno.</summary>
    public ConcurrentQueue<(double InputDb, double Clipped)> Inputs { get; } = new();

    public static double BandFor(double sampleRate) => Math.Min(WantedBandHz, FlatPart * sampleRate);

    public NoiseMeter(double sampleRate)
    {
        _fs = sampleRate;
        _n = 1 << Math.Clamp((int)Math.Round(Math.Log2(sampleRate / 600)), 9, 15);
        BandHz = BandFor(sampleRate);
        _bins = (int)(BandHz / sampleRate * _n) / Segment * Segment;
        _pause = sampleRate > MaxRate ? (int)(_n * (sampleRate / MaxRate - 1)) : 0;
        _perBlock = Math.Max(1, (int)Math.Round(BlockS * sampleRate / (_n + _pause)));
        _fft = new Fft(_n);
        _window = new float[_n];
        double p = 0;
        for (int i = 0; i < _n; i++)
        {
            _window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / _n));
            p += _window[i] * _window[i];
        }
        _norm = 1 / (p * _n);
        _buf = new Complex[_n];
        _acc = new double[_bins];
        _shape = new double[_bins];
        _ratio = new double[_bins];
        _slow = new double[_bins];
        _out = new bool[_bins];
        _busy = new bool[_bins];
    }

    /// <summary>Guadagno o catena cambiati: ciò che si è misurato prima non è più confrontabile.</summary>
    public void Restart() => _restart = true;

    private void Reset()
    {
        _restart = false;
        _settle = (long)(SettleS * _fs);                     // campioni ancora in viaggio con le impostazioni di prima
        _fill = _skip = _ffts = _learned = 0;
        _learnedFfts = _slowWeight = _input = 0;
        _clip = _raw = _blockSamples = 0;
        Array.Clear(_acc);
        Array.Clear(_shape);
        Array.Fill(_slow, 1);
        Readings.Clear();
        Inputs.Clear();
    }

    /// <summary>Campioni I,Q interlacciati della sorgente, sintonizzata su <paramref name="centreHz"/>.</summary>
    public void Process(ReadOnlySpan<float> iq, long centreHz)
    {
        if (_restart || centreHz != _centre)
        {
            _centre = centreHz;
            Reset();
        }
        int k = 0, pairs = iq.Length / 2;
        if (_settle > 0)
        {
            k = (int)Math.Min(_settle, pairs);
            _settle -= k;
        }
        while (k < pairs)
        {
            if (_skip > 0)
            {
                int s = Math.Min(_skip, pairs - k);
                _skip -= s;
                k += s;
                _blockSamples += s;
                continue;
            }
            int take = Math.Min(_n - _fill, pairs - k);
            for (int j = 0; j < take; j++, k++, _fill++)
            {
                float i = iq[2 * k], q = iq[2 * k + 1], w = _window[_fill];
                _input += i * i + q * q;
                if (Math.Abs(i) >= FullScale || Math.Abs(q) >= FullScale) _clip++;
                _buf[_fill] = new Complex(i * w, q * w);
            }
            _raw += take;
            _blockSamples += take;
            if (_fill < _n) break;
            _fill = 0;
            _skip = _pause;
            _fft.Transform(_buf);
            int first = _n - _bins / 2;
            for (int b = 0; b < _bins; b++)
            {
                var x = _buf[(first + b) % _n];
                _acc[b] += (x.Real * x.Real + x.Imaginary * x.Imaginary) * _norm;
            }
            if (++_ffts >= _perBlock) EndBlock();
        }
    }

    private void EndBlock()
    {
        double input = 10 * Math.Log10(Math.Max(1e-20, _input / _raw)), clipped = _clip / (double)_raw, seconds = _blockSamples / _fs;
        bool learning = _learned < (int)Math.Round(LearnS / BlockS);
        if (learning)
        {
            Inputs.Enqueue((input, clipped));
            for (int b = 0; b < _bins; b++) _shape[b] += _acc[b];
            _learnedFfts += _ffts;
            if (++_learned == (int)Math.Round(LearnS / BlockS)) Learn();
        }
        else Readings.Enqueue(Measure(seconds, input, clipped));
        Array.Clear(_acc);
        _ffts = 0;
        _input = 0;
        _clip = _raw = _blockSamples = 0;
    }

    /// <summary>Forma della banda: mediana mobile, che ignora le righe sottili dei segnali.</summary>
    private void Learn()
    {
        const int half = 16;
        var raw = (double[])_shape.Clone();
        var near = new double[2 * half + 1];
        for (int b = 0; b < _bins; b++)
        {
            int lo = Math.Max(0, b - half), n = Math.Min(_bins - 1, b + half) - lo + 1;
            Array.Copy(raw, lo, near, 0, n);
            Array.Sort(near, 0, n);
            _shape[b] = Math.Max(near[n / 2] / _learnedFfts, 1e-30);
        }
    }

    private NoiseReading Measure(double seconds, double input, double clipped)
    {
        // quanto può sporgere per caso una riga di solo rumore: in un blocco, e nella media lenta che scopre i segnali deboli
        double once = 1 + 6.5 / Math.Sqrt(_ffts);
        _slowWeight = Math.Min(_slowWeight + seconds, SlowS);
        double a = Math.Min(1, seconds / _slowWeight);
        double always = 1 + Math.Max(0.15, 6 / Math.Sqrt(_ffts * _slowWeight / seconds));
        for (int s = 0; s < _bins; s += Segment)
        {
            for (int j = 0; j < Segment; j++) _median[j] = _ratio[s + j] = _acc[s + j] / (_ffts * _shape[s + j]);
            Array.Sort(_median, 0, Segment);
            // mediana del tratto: se la banda si inclina un po' non si scambia per segnali
            double m = Math.Max(1e-30, _median[Segment / 2]);
            for (int j = s; j < s + Segment; j++)
            {
                double r = _ratio[j] / m;
                _slow[j] += (Math.Min(r, 10) - _slow[j]) * a;
                _busy[j] = r > once || _slow[j] > always;
            }
        }
        // la finestra allarga ogni segnale di qualche riga
        Array.Clear(_out);
        for (int b = 0; b < _bins; b++)
            if (_busy[b])
                for (int j = Math.Max(0, b - 2); j <= Math.Min(_bins - 1, b + 2); j++) _out[j] = true;
        int dc = (int)Math.Ceiling(DcHz / (_fs / _n));       // riga in continua: non si conta fra i segnali
        double power = 0, shape = 0, total = 0;
        int lost = 0;
        for (int b = 0; b < _bins; b++)
        {
            total += _shape[b];
            if (Math.Abs(b - _bins / 2) <= dc) continue;
            if (_out[b]) { lost++; continue; }
            power += _acc[b] / _ffts;
            shape += _shape[b];
        }
        double excluded = lost / (double)(_bins - 2 * dc - 1);
        double db = excluded > 0.75 ? double.NaN : 10 * Math.Log10(Math.Max(1e-30, power / shape * total));
        return new(DateTime.UtcNow, db, seconds, excluded, input, clipped);
    }
}
