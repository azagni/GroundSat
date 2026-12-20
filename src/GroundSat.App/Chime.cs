// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Runtime.Versioning;
using NAudio.Wave;

namespace GroundSat.App;

/// <summary>
/// «Plin plon» dell'acquisizione: due note di campanello (Mi6 poi Do6) con decadimento esponenziale e
/// un po' di parziali, sintetizzate una volta sola e suonate sull'uscita audio scelta per l'SDR.
/// </summary>
[SupportedOSPlatform("windows")]
public static class Chime
{
    private const int Rate = 48000;
    private static byte[]? _pcm;

    private static byte[] Pcm => _pcm ??= Build();

    private static byte[] Build()
    {
        (double f, double start)[] notes = [(1318.51, 0.0), (1046.50, 0.28)];
        double len = 1.6;
        int n = (int)(len * Rate);
        var s = new double[n];
        foreach (var (f, start) in notes)
        {
            int i0 = (int)(start * Rate);
            for (int i = i0; i < n; i++)
            {
                double t = (i - i0) / (double)Rate;
                double attack = Math.Min(1, t / 0.004);                 // niente clic d'attacco
                double body = Math.Sin(2 * Math.PI * f * t) * Math.Exp(-t / 0.45)
                            + 0.30 * Math.Sin(2 * Math.PI * 2.0 * f * t) * Math.Exp(-t / 0.20)
                            + 0.12 * Math.Sin(2 * Math.PI * 3.0 * f * t) * Math.Exp(-t / 0.10);
                s[i] += attack * body;
            }
        }
        double peak = s.Max(Math.Abs);
        var pcm = new byte[2 * n];
        for (int i = 0; i < n; i++)
        {
            double fade = Math.Min(1, (n - i) / (0.05 * Rate));           // coda senza scalino
            short v = (short)(s[i] / peak * 0.5 * fade * 32767);
            pcm[2 * i] = (byte)v;
            pcm[2 * i + 1] = (byte)(v >> 8);
        }
        return pcm;
    }

    /// <summary>Suona il segnale; errori di scheda ignorati (al massimo non si sente).</summary>
    /// <param name="device">Nome dell'uscita (come in <see cref="AudioOut.Devices"/>); vuoto = predefinita.</param>
    public static void Play(string? device)
    {
        try
        {
            var names = AudioOut.Devices();
            int dev = string.IsNullOrEmpty(device) ? -1 : names.ToList().IndexOf(device);
            var stream = new RawSourceWaveStream(new MemoryStream(Pcm), new WaveFormat(Rate, 16, 1));
            var wo = new WaveOut { DeviceNumber = dev };
            wo.PlaybackStopped += (_, _) => { wo.Dispose(); stream.Dispose(); };
            wo.Init(stream);
            wo.Play();
        }
        catch
        {
            // nessuna uscita audio: il segnale è solo una cortesia
        }
    }
}
