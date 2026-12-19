// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;
using Xunit;

namespace GroundSat.Core.Tests;

public class DemodTests
{
    private const double Fs = 48000;

    private static float[] Mix(int n, params (double Hz, double Amp)[] tones)
    {
        var b = new float[2 * n];
        foreach (var (hz, amp) in tones)
            for (int k = 0; k < n; k++)
            {
                double ph = 2 * Math.PI * hz * k / Fs;
                b[2 * k] += (float)(amp * Math.Cos(ph));
                b[2 * k + 1] += (float)(amp * Math.Sin(ph));
            }
        return b;
    }

    /// <summary>Audio del demodulatore, senza il primo mezzo secondo (filtro e AGC a regime).</summary>
    private static float[] Run(Demodulator d, float[] iq)
    {
        var audio = new List<float>();
        d.Audio += m => audio.AddRange(m.ToArray());
        for (int k = 0; k < iq.Length; k += 4800) d.Process(iq.AsSpan(k, Math.Min(4800, iq.Length - k)));
        return audio.Skip((int)(d.OutputRate / 2)).ToArray();
    }

    /// <summary>Potenza di una nota (Goertzel), in dB relativi.</summary>
    private static double ToneDb(float[] x, double hz, double fs = Fs)
    {
        double w = 2 * Math.PI * hz / fs, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
        foreach (var v in x) { double s0 = v + c * s1 - s2; s2 = s1; s1 = s0; }
        double p = s1 * s1 + s2 * s2 - c * s1 * s2;
        return 10 * Math.Log10(p / x.Length / x.Length + 1e-30);
    }

    [Fact]
    public void Usb_keeps_upper_sideband_and_rejects_lower()
    {
        // stesso livello a +1000 Hz (banda buona) e a −1300 Hz (banda opposta)
        var d = new Demodulator(Fs, Fs, DemodMode.Usb) { Volume = 1 };
        var a = Run(d, Mix(48000, (1000, 0.1), (-1300, 0.1)));
        Assert.True(ToneDb(a, 1000) - ToneDb(a, 1300) > 50, "reiezione della banda opposta");
        Assert.InRange(a.Max(), 0.1f, 1f);
    }

    [Fact]
    public void Lsb_is_the_mirror_of_usb()
    {
        var d = new Demodulator(Fs, Fs, DemodMode.Lsb) { Volume = 1 };
        var a = Run(d, Mix(48000, (-1000, 0.1), (1300, 0.1)));
        Assert.True(ToneDb(a, 1000) - ToneDb(a, 1300) > 50);
    }

    [Fact]
    public void Cw_carrier_at_tuning_gives_700_hz_note_and_filters_neighbours()
    {
        var d = new Demodulator(Fs, Fs, DemodMode.Cw) { Volume = 1 };
        var a = Run(d, Mix(48000, (0, 0.1), (800, 0.1)));     // il vicino a +800 Hz suonerebbe a 1500 Hz
        Assert.True(ToneDb(a, 700) - ToneDb(a, 1500) > 50);
    }

    [Fact]
    public void Fm_recovers_the_modulating_tone()
    {
        // portante FM con 3 kHz di deviazione da una nota di 1 kHz
        int n = 48000;
        var iq = new float[2 * n];
        for (int k = 0; k < n; k++)
        {
            double ph = 3000.0 / 1000 * Math.Sin(2 * Math.PI * 1000 * k / Fs);
            iq[2 * k] = (float)(0.2 * Math.Cos(ph));
            iq[2 * k + 1] = (float)(0.2 * Math.Sin(ph));
        }
        var d = new Demodulator(Fs, Fs, DemodMode.Fm) { Volume = 1 };
        var a = Run(d, iq);
        Assert.True(ToneDb(a, 1000) - ToneDb(a, 2000) > 30, "seconda armonica");
        Assert.True(ToneDb(a, 1000) - ToneDb(a, 1500) > 40);
    }

    [Fact]
    public void Resampler_delivers_output_rate()
    {
        var d = new Demodulator(48077, 48000, DemodMode.Usb);
        int count = 0;
        d.Audio += m => count += m.Length;
        var iq = new float[2 * 48077];
        for (int k = 0; k < iq.Length; k += 9600) d.Process(iq.AsSpan(k, Math.Min(9600, iq.Length - k)));
        Assert.InRange(count, 47998, 48002);
    }

    [Fact]
    public void Receiver_audio_channel_follows_demod_offset_not_zoom()
    {
        var src = new SimSource(2_400_000) { NoiseLevel = 0 };
        src.SetCenter(435_000_000);
        using var rx = new SdrReceiver(src, zoomRate: 48000, zoomFft: 1024);
        var d = new Demodulator(rx.ZoomRate, 48000, DemodMode.Usb) { Volume = 1 };
        var audio = new List<float>();
        d.Audio += m => audio.AddRange(m.ToArray());
        rx.Demod = d;
        rx.ZoomOffsetHz = 200_000;                 // la cascata guarda altrove
        rx.DemodOffsetHz = 241_700;                // sintonia: portante soppressa a +241,7 kHz
        // portante a +1 kHz dalla sintonia → nota di 1 kHz in USB
        int n = 2_400_000;
        var x = new float[2 * n];
        for (int k = 0; k < n; k++)
        {
            double ph = 2 * Math.PI * 242_700.0 * k / 2_400_000;
            x[2 * k] = (float)(0.3 * Math.Cos(ph));
            x[2 * k + 1] = (float)(0.3 * Math.Sin(ph));
        }
        for (int k = 0; k < x.Length; k += 32768) rx.OnIq(x.AsSpan(k, Math.Min(32768, x.Length - k)), 0);
        var a = audio.Skip(24000).ToArray();
        Assert.True(a.Length > 20000);
        Assert.True(ToneDb(a, 1000, 48000) - ToneDb(a, 2000, 48000) > 40);
        Assert.InRange(a.Max(), 0.1f, 1f);
    }
}
