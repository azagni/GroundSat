// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Runtime.Versioning;
using NAudio.Wave;

namespace GroundSat.App;

/// <summary>
/// Ingresso audio (WinMM, tramite NAudio): per i decoder che ascoltano l'uscita della radio, di solito il
/// codec USB. Mono, 16 bit, 48 kHz; i blocchi arrivano a ~50 ms nel thread di NAudio, già in float ±1.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class AudioIn : IDisposable
{
    private readonly WaveIn _in;
    private readonly Action<float[]> _sink;
    private float[] _buf = [];

    /// <summary>Ingressi WinMM (nomi troncati a 31 caratteri dal sistema).</summary>
    public static IReadOnlyList<string> Devices() =>
        Enumerable.Range(0, WaveIn.DeviceCount).Select(i => WaveIn.GetCapabilities(i).ProductName).ToList();

    public string DeviceName { get; }
    public int SampleRate { get; }

    /// <param name="device">Nome dell'ingresso (come in <see cref="Devices"/>); non trovato = errore.</param>
    /// <param name="sink">Riceve ogni blocco (il buffer si riusa).</param>
    public AudioIn(string device, Action<float[]> sink, int sampleRate = 48000)
    {
        var names = Devices();
        int dev = names.ToList().IndexOf(device);
        if (dev < 0) throw new InvalidOperationException($"ingresso audio «{device}» non trovato");
        DeviceName = names[dev];
        SampleRate = sampleRate;
        _sink = sink;
        _in = new WaveIn
        {
            DeviceNumber = dev,
            WaveFormat = new WaveFormat(sampleRate, 16, 1),
            BufferMilliseconds = 50,
            NumberOfBuffers = 4,
        };
        _in.DataAvailable += OnData;
        _in.StartRecording();
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        int n = e.BytesRecorded / 2;
        if (_buf.Length != n) _buf = new float[n];
        for (int i = 0; i < n; i++)
            _buf[i] = (short)(e.Buffer[2 * i] | e.Buffer[2 * i + 1] << 8) / 32768f;
        try { _sink(_buf); }
        catch (Exception) { /* un errore del decoder non deve fermare la cattura */ }
    }

    public void Dispose()
    {
        _in.DataAvailable -= OnData;
        try { _in.StopRecording(); } catch (Exception) { }
        _in.Dispose();
    }
}
