// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Runtime.Versioning;
using GroundSat.Core.Decoders;
using NAudio.Wave;

namespace GroundSat.App;

/// <summary>
/// Audio FT4 verso la radio (WinMM): la scheda suona sempre, in silenzio quando non si trasmette, così il messaggio parte
/// all'istante giusto. Il livello si può cambiare mentre suona.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class TxAudio : ITxAudio
{
    private const int Fs = 48000, BufMs = 30, Bufs = 3;

    private sealed class Source(TxAudio o) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = new(Fs, 16, 1);
        public int Read(Span<byte> b)
        {
            lock (o._l)
                for (int i = 0; i + 1 < b.Length; i += 2)
                {
                    float v = 0;
                    if (o._y is { } y)
                    {
                        if (o._pos >= 0) v = y[o._pos] * o._level;
                        if (++o._pos >= y.Length) o._y = null;
                    }
                    short s = (short)(Math.Clamp(v, -1f, 1f) * 32767);
                    b[i] = (byte)s;
                    b[i + 1] = (byte)(s >> 8);
                }
            return b.Length;
        }
    }

    private readonly object _l = new();
    private readonly WaveOut _out;
    private float[]? _y;
    private int _pos;
    private volatile float _level = 0.25f;

    /// <param name="device">Nome dell'uscita; se manca è un errore: mai su un'altra scheda.</param>
    public TxAudio(string device)
    {
        int dev = AudioOut.Devices().ToList().IndexOf(device);
        if (device.Length == 0 || dev < 0) throw new InvalidOperationException($"uscita audio «{device}» non trovata");
        _out = new WaveOut { DeviceNumber = dev, BufferMilliseconds = BufMs, NumberOfBuffers = Bufs };
        _out.Init(new Source(this));
        _out.Play();
    }

    public double Level { set => _level = (float)value; }

    public void Play(float[] samples, double delayS)
    {
        if (_out.PlaybackState != PlaybackState.Playing) throw new InvalidOperationException("l'uscita audio verso la radio si è fermata");
        // quanto si scrive adesso si sente dopo i blocchi già in coda
        double wait = delayS - BufMs * (Bufs - 1) / 1000.0;
        lock (_l) (_y, _pos) = (samples, -(int)(Math.Max(0, wait) * Fs));
    }

    public void Stop() { lock (_l) _y = null; }

    public void Dispose()
    {
        Stop();
        _out.Stop();
        _out.Dispose();
    }
}

/// <summary>Nessuna uscita: trasmissione simulata.</summary>
public sealed class SilentTxAudio : ITxAudio
{
    public double Level { set { } }
    public void Play(float[] samples, double delayS) { }
    public void Stop() { }
    public void Dispose() { }
}
