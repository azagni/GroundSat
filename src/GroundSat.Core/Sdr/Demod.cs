// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics.Tensors;

namespace GroundSat.Core.Sdr;

/// <summary>Modi del demodulatore.</summary>
public enum DemodMode { Usb, Lsb, Cw, Fm }

/// <summary>
/// Demodulatore audio sul canale complesso già portato a zero sulla frequenza di sintonia (la portante
/// soppressa in SSB, la portante in CW e FM), a circa 48 kS/s.
/// <list type="bullet">
/// <item><b>USB/LSB/CW</b>: filtro complesso passa-banda (passa-basso di Blackman-Harris traslato) che tiene
/// una sola banda laterale, poi la parte reale. USB 300…2700 Hz, LSB −2700…−300 Hz; in CW il canale è
/// prima traslato di +700 Hz (nota del BFO) e filtrato ±250 Hz attorno alla nota. AGC di picco.</item>
/// <item><b>FM</b>: passa-basso ±8 kHz, discriminatore a quadratura (arg z[n]·z*[n−1]), deenfasi a un polo,
/// scala fissa per 5 kHz di deviazione.</item>
/// </list>
/// Un ricampionatore lineare porta l'audio alla frequenza dell'uscita. Tutto gira nel thread dei campioni.
/// </summary>
public sealed class Demodulator
{
    private const int Taps = 255;
    private readonly double _fsIn, _fsOut;
    private readonly float[] _hr = new float[Taps], _hi = new float[Taps];   // risposta complessa del filtro
    private readonly float[] _xr = new float[2 * Taps], _xi = new float[2 * Taps];
    private int _pos;
    private DemodMode _mode;
    private volatile int _pendingMode = -1;

    /// <summary>CW: nota che si sente con il segnale esattamente sul cursore.</summary>
    public const double CwPitchHz = 700;
    // BFO del CW
    private double _bfoPhase;
    // FM
    private float _lastI = 1, _lastQ;
    private float _deemph;
    // AGC
    private float _peak = 1e-3f;
    // ricampionatore
    private double _resPos;
    private float _resPrev;
    private float[] _audio = [];

    /// <summary>Frequenza dell'uscita audio.</summary>
    public double OutputRate => _fsOut;
    /// <summary>Volume 0…1 (si può cambiare da un altro thread).</summary>
    public float Volume { get; set; } = 0.5f;
    public DemodMode Mode => _mode;

    /// <summary>Audio pronto: blocco di campioni ±1 (il buffer si riusa, va copiato).</summary>
    public event Action<ReadOnlyMemory<float>>? Audio;

    public Demodulator(double inputRate, double outputRate = 48000, DemodMode mode = DemodMode.Usb)
    {
        _fsIn = inputRate;
        _fsOut = outputRate;
        Design(mode);
    }

    /// <summary>Cambia modo; vale dal blocco successivo (si può chiamare da un altro thread).</summary>
    public void SetMode(DemodMode mode) => _pendingMode = (int)mode;

    private void Design(DemodMode mode)
    {
        _mode = mode;
        (double center, double half) = mode switch
        {
            DemodMode.Usb => (1500.0, 1200.0),
            DemodMode.Lsb => (-1500.0, 1200.0),
            DemodMode.Cw => (CwPitchHz, 250.0),
            _ => (0.0, 8000.0),
        };
        var lp = Decimator.LowPass(Taps, half / _fsIn);
        double w = 2 * Math.PI * center / _fsIn, m = (Taps - 1) / 2.0;
        for (int i = 0; i < Taps; i++)
        {
            // taps dal più vecchio al più nuovo: il ritardo del campione i è d = Taps − 1 − i;
            // h_bp[d] = lp[d]·e^{jω(d−m)} sposta la banda passante su +ω (la fase costante non conta)
            double ph = w * ((Taps - 1 - i) - m);
            _hr[i] = (float)(lp[i] * Math.Cos(ph));
            _hi[i] = (float)(lp[i] * Math.Sin(ph));
        }
        Array.Clear(_xr);
        Array.Clear(_xi);
        _peak = 1e-3f;
    }

    /// <summary>Elabora un blocco I,Q interlacciato del canale e pubblica l'audio.</summary>
    public void Process(ReadOnlySpan<float> iq)
    {
        int pm = _pendingMode;
        if (pm >= 0 && pm != (int)_mode) Design((DemodMode)pm);
        _pendingMode = -1;

        int nIn = iq.Length / 2;
        int maxOut = (int)Math.Ceiling(nIn * _fsOut / _fsIn) + 2;
        if (_audio.Length < maxOut) _audio = new float[maxOut];
        int nOut = 0;
        double step = _fsIn / _fsOut;
        double bfoStep = 2 * Math.PI * 700 / _fsIn;
        float vol = Math.Clamp(Volume, 0, 1);
        // deenfasi FM: polo a ~1 kHz; il guadagno riporta 5 kHz di deviazione a circa 0,5
        float a = (float)Math.Exp(-2 * Math.PI * 1000 / _fsIn);
        float fmGain = (float)(_fsIn / (2 * Math.PI * 5000) * 0.5);
        var hr = new ReadOnlySpan<float>(_hr);
        var hi = new ReadOnlySpan<float>(_hi);

        for (int k = 0; k < nIn; k++)
        {
            float i = iq[2 * k], q = iq[2 * k + 1];
            if (_mode == DemodMode.Cw)
            {
                float c = (float)Math.Cos(_bfoPhase), s = (float)Math.Sin(_bfoPhase);
                (i, q) = (i * c - q * s, i * s + q * c);
                _bfoPhase += bfoStep;
                if (_bfoPhase > Math.PI) _bfoPhase -= 2 * Math.PI;
            }
            _xr[_pos] = _xr[_pos + Taps] = i;
            _xi[_pos] = _xi[_pos + Taps] = q;
            if (++_pos == Taps) _pos = 0;
            var xr = new ReadOnlySpan<float>(_xr, _pos, Taps);
            var xi = new ReadOnlySpan<float>(_xi, _pos, Taps);

            float y;
            if (_mode == DemodMode.Fm)
            {
                float fi = TensorPrimitives.Dot(hr, xr), fq = TensorPrimitives.Dot(hr, xi);
                float re = fi * _lastI + fq * _lastQ, im = fq * _lastI - fi * _lastQ;
                _lastI = fi;
                _lastQ = fq;
                float d = MathF.Atan2(im, re) * fmGain;
                _deemph = a * _deemph + (1 - a) * d;
                y = _deemph * 2;
            }
            else
            {
                // parte reale della convoluzione complessa: Σ (hr·xr − hi·xi)
                y = TensorPrimitives.Dot(hr, xr) - TensorPrimitives.Dot(hi, xi);
                float mag = MathF.Abs(y);
                _peak = mag > _peak ? _peak + (mag - _peak) * 0.01f : _peak * 0.99998f;   // attacco ~2 ms, rilascio ~1 s
                _peak = MathF.Max(_peak, 1e-6f);
                y *= 0.3f / _peak;
            }

            // ricampionamento lineare: le uscite cadono fra il campione precedente e questo
            while (_resPos <= 1)
            {
                float v = (float)(_resPrev + (y - _resPrev) * _resPos) * vol;
                _audio[nOut++] = Math.Clamp(v, -1f, 1f);
                _resPos += step;
            }
            _resPos -= 1;
            _resPrev = y;
        }
        if (nOut > 0) Audio?.Invoke(new ReadOnlyMemory<float>(_audio, 0, nOut));
    }
}
