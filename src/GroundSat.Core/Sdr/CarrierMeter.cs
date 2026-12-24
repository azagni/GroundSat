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
/// quando la deriva è rapida. Con <see cref="HalfBandHz"/> zero (CW, portante) si cerca la riga più alta; altrimenti
/// il baricentro della potenza sopra il rumore, che per FM, FSK e PSK cade sulla portante anche se è soppressa.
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

    public double SampleRate { get; }
    /// <summary>Metà banda del segnale modulato (Hz); 0 = portante o CW.</summary>
    public double HalfBandHz { get; set; }
    /// <summary>Quanto può distare il segnale dalla frequenza prevista (Hz).</summary>
    public double SearchHz { get; set; } = 5000;
    /// <summary>Frequenza assoluta attorno a cui cercare; NaN: quella portata a zero nel canale.</summary>
    public double TrackHz { get; set; } = double.NaN;
    /// <summary>Letture pronte, da svuotare con TryDequeue.</summary>
    public ConcurrentQueue<CarrierReading> Readings { get; } = new();

    public CarrierMeter(double sampleRate)
    {
        SampleRate = sampleRate;
        _need = Math.Max(2, (int)Math.Round(sampleRate / (Size / 2)));     // finestre a metà sovrapposizione in 1 s
        for (int k = 0; k < Size; k++) _win[k] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * k / Size));
    }

    /// <param name="iq">Canale complesso.</param>
    /// <param name="refHz">Frequenza assoluta portata a zero in questo blocco.</param>
    /// <param name="utc">Ora della fine del blocco.</param>
    public void Process(ReadOnlySpan<float> iq, double refHz, DateTime utc)
    {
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
            if (Measure() is var (off, snr))
            {
                double seconds = (_count + 1) * (Size / 2) / SampleRate;
                Readings.Enqueue(new CarrierReading(utc.AddSeconds(-seconds / 2), _refSum / _refBlocks + off, snr));
                while (Readings.Count > 600) Readings.TryDequeue(out _);
            }
            Array.Clear(_sum);
            _count = 0;
            _refSum = refHz;
            _refBlocks = 1;
            _refFirst = refHz;
        }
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
            int a = Bin(about - SearchHz), b = Bin(about + SearchHz), m = a;
            for (int k = a; k <= b; k++) if (_sum[k] > _sum[m]) m = k;
            double snr = 10 * Math.Log10(_sum[m] / floor);
            if (snr < 10 || m == a || m == b) return null;        // il massimo del solo rumore resta sotto 7 dB
            double l = Math.Log(_sum[m - 1]), c = Math.Log(_sum[m]), r = Math.Log(_sum[m + 1]);
            double d = l - 2 * c + r;
            return ((m - Size / 2 + (d < 0 ? 0.5 * (l - r) / d : 0)) * bin, snr);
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
}
