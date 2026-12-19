// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Runtime.Versioning;
using NAudio.Wave;

namespace GroundSat.App;

/// <summary>
/// Uscita audio sulla scheda predefinita (WinMM, tramite NAudio): mono a 16 bit. I campioni arrivano dal
/// thread dell'SDR; il buffer tiene al più ~0,5 s, così l'orologio della scheda e quello dell'SDR, che
/// non coincidono, non accumulano ritardo (in eccesso si scarta, in difetto si sente un attimo di silenzio).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class AudioOut : IDisposable
{
    private readonly BufferedWaveProvider _buf;
    private readonly WaveOut _out;
    private byte[] _bytes = [];

    /// <summary>Uscite WinMM (nomi troncati a 31 caratteri dal sistema); la prima è la predefinita.</summary>
    public static IReadOnlyList<string> Devices() =>
        Enumerable.Range(0, WaveOut.DeviceCount).Select(i => WaveOut.GetCapabilities(i).ProductName).ToList();

    /// <summary>Nome dell'uscita effettivamente usata.</summary>
    public string DeviceName { get; }

    /// <param name="device">Nome dell'uscita (come in <see cref="Devices"/>); vuoto o non trovato = predefinita di Windows.</param>
    public AudioOut(string? device, int sampleRate = 48000)
    {
        var fmt = new WaveFormat(sampleRate, 16, 1);
        _buf = new BufferedWaveProvider(fmt, TimeSpan.FromMilliseconds(500)) { DiscardOnBufferOverflow = true };
        var names = Devices();
        int dev = string.IsNullOrEmpty(device) ? -1 : names.ToList().IndexOf(device);
        DeviceName = dev >= 0 ? names[dev] : "predefinita di Windows" + (names.Count > 0 ? $" ({names[0]})" : "");
        _out = new WaveOut { BufferMilliseconds = 40, NumberOfBuffers = 3, DeviceNumber = dev };
        _out.Init(_buf);
        _out.Play();
    }

    /// <summary>Accoda un blocco (±1); chiamabile da qualunque thread.</summary>
    public void Write(ReadOnlyMemory<float> samples)
    {
        var s = samples.Span;
        if (_bytes.Length < 2 * s.Length) _bytes = new byte[2 * s.Length];
        for (int i = 0; i < s.Length; i++)
        {
            short v = (short)Math.Clamp(s[i] * 32767f, -32768f, 32767f);
            _bytes[2 * i] = (byte)v;
            _bytes[2 * i + 1] = (byte)(v >> 8);
        }
        _buf.AddSamples(_bytes, 0, 2 * s.Length);
    }

    public void Dispose()
    {
        _out.Stop();
        _out.Dispose();
    }
}
