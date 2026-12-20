// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using GroundSat.Core.Sdr;
using Xunit;

namespace GroundSat.Core.Tests;

public class SdrTests
{
    private static float[] Tone(double fs, double hz, int n, double amp = 1, double phase0 = 0)
    {
        var b = new float[2 * n];
        for (int k = 0; k < n; k++)
        {
            double ph = phase0 + 2 * Math.PI * hz * k / fs;
            b[2 * k] = (float)(amp * Math.Cos(ph));
            b[2 * k + 1] = (float)(amp * Math.Sin(ph));
        }
        return b;
    }

    private static double Power(ReadOnlySpan<float> iq)
    {
        double p = 0;
        for (int k = 0; k < iq.Length; k++) p += iq[k] * iq[k];
        return p / (iq.Length / 2);
    }

    [Fact]
    public void Fft_matches_dft()
    {
        const int n = 64;
        var rnd = new Random(3);
        var x = Enumerable.Range(0, n).Select(_ => new Complex(rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5)).ToArray();
        var y = (Complex[])x.Clone();
        new Fft(n).Transform(y);
        for (int k = 0; k < n; k++)
        {
            Complex s = 0;
            for (int t = 0; t < n; t++) s += x[t] * Complex.FromPolarCoordinates(1, -2 * Math.PI * k * t / n);
            Assert.True((s - y[k]).Magnitude < 1e-9, $"bin {k}");
        }
    }

    [Fact]
    public void Shifter_brings_tone_to_dc_across_blocks()
    {
        const double fs = 48000;
        var sh = new FrequencyShifter(fs) { OffsetHz = 7000 };
        var a = Tone(fs, 7000, 1000);
        var b = Tone(fs, 7000, 1000, phase0: 2 * Math.PI * 7000 * 1000 / fs);
        sh.Process(a);
        sh.Process(b);
        // in uscita una costante: I≈1, Q≈0, anche a cavallo dei due blocchi
        foreach (var blk in new[] { a, b })
            for (int k = 0; k < blk.Length; k += 2)
            {
                Assert.InRange(blk[k], 0.999f, 1.001f);
                Assert.InRange(blk[k + 1], -0.002f, 0.002f);
            }
    }

    [Fact]
    public void Decimator_passes_band_and_rejects_aliases()
    {
        const double fs = 480000;
        const int d = 10;                       // uscita 48 kHz, banda utile ±~19 kHz
        double In(double hz)
        {
            var dec = new Decimator(d);
            var x = Tone(fs, hz, 40000);
            var y = new float[x.Length / d + 4];
            int n = dec.Process(x, y);
            return Power(y.AsSpan(2 * 1000, 2 * (n - 1000)));   // dopo il transitorio
        }
        Assert.InRange(10 * Math.Log10(In(5000)), -0.1, 0.1);
        // transizione larga della finestra di Blackman-Harris: piatto entro ±10 kHz, −1 dB a 15 kHz
        Assert.InRange(10 * Math.Log10(In(-10000)), -0.5, 0.1);
        Assert.True(10 * Math.Log10(In(53000)) < -70, "alias a 53 kHz → 5 kHz");
        Assert.True(10 * Math.Log10(In(-100000)) < -70, "fuori banda −100 kHz");
    }

    [Fact]
    public void Spectrum_puts_full_scale_tone_at_0_dbfs_in_right_bin()
    {
        const double fs = 1024000;
        var sa = new SpectrumAnalyzer(1024, fs, maxRate: 1e9) { Smoothing = 0 };
        float[]? row = null;
        sa.Row += r => row = r;
        sa.Process(Tone(fs, 100000, 1024));       // esattamente sulla riga +100
        Assert.NotNull(row);
        int peak = Array.IndexOf(row!, row!.Max());
        Assert.Equal(512 + 100, peak);
        Assert.Equal(100000, sa.BinHz(peak), 6);
        Assert.InRange(row![peak], -0.1f, 0.1f);
        Assert.True(row!.Where((_, i) => Math.Abs(i - peak) > 4).Max() < -90, "lobi laterali");
    }

    [Fact]
    public void Receiver_keeps_doppler_shifted_signal_at_zoom_centre()
    {
        var src = new SimSource(2_400_000) { NoiseLevel = 0 };
        src.SetCenter(435_000_000);
        using var rx = new SdrReceiver(src, zoomRate: 48000, zoomFft: 1024);
        Assert.Equal(48000, rx.ZoomRate);
        float[]? zoom = null, wide = null;
        rx.Zoom.Row += r => zoom = r;
        rx.Wide.Row += r => wide = r;
        // downlink 435,250 MHz con −8,3 kHz di Doppler: lo zoom deve averlo al centro
        double rxHz = 435_250_000 - 8300;
        rx.ZoomOffsetHz = rxHz - 435_000_000;
        var x = Tone(2_400_000, rxHz - 435_000_000, 600_000, amp: 0.5);
        for (int k = 0; k < x.Length; k += 32768) rx.OnIq(x.AsSpan(k, Math.Min(32768, x.Length - k)), 0);
        Assert.NotNull(zoom);
        Assert.NotNull(wide);
        int zp = Array.IndexOf(zoom!, zoom!.Max());
        Assert.InRange(zp, 511, 513);
        int wp = Array.IndexOf(wide!, wide!.Max());
        Assert.InRange(rx.Wide.BinHz(wp), 241_700 - 600, 241_700 + 600);
    }

    [Fact]
    public void Clock_ZeroPpm_TunesUnchanged() =>
        Assert.Equal(435_000_000, ClockCorrection.HardwareHz(435_000_000, 0));

    [Theory]
    [InlineData(1.0)]
    [InlineData(-2.7)]
    [InlineData(25.0)]
    public void Clock_CorrectedOscillatorLandsOnTarget(double ppm)
    {
        long target = 435_850_000;
        long hw = ClockCorrection.HardwareHz(target, ppm);
        double realLo = hw * (1 + ppm * 1e-6);              // l'oscillatore sbagliato di ppm
        Assert.InRange(realLo, target - 1, target + 1);
        Assert.Equal(ppm > 0, hw < target);                 // oscillatore veloce: si chiede meno
    }

    [Fact]
    public void Clock_PpmFromReading_InvertsTheError()
    {
        // oscillatore veloce di +1,5 ppm, nessuna correzione: un segnale vero a f appare a f − f·e
        double f = 435_850_000, e = 1.5e-6;
        double shown = f + (f - f * (1 + e));
        Assert.Equal(1.5, ClockCorrection.PpmFromReading(f, shown), 6);
    }

    [Fact]
    public void Spectrum_overlaps_long_windows_to_keep_row_rate()
    {
        // 8192 punti a 48 kS/s = 170 ms di finestra, ma 25 righe/s: passo 1920, sovrapposizione 77%
        var sa = new SpectrumAnalyzer(8192, 48000, maxRate: 25) { Smoothing = 0 };
        int rows = 0;
        sa.Row += _ => rows++;
        var x = Tone(48000, 1000, 48000);
        for (int k = 0; k < x.Length; k += 2 * 1000) sa.Process(x.AsSpan(k, Math.Min(2 * 1000, x.Length - k)));
        Assert.Equal(1 + (48000 - 8192) / 1920, rows);
    }

    [Fact]
    public void Spectrum_skips_samples_when_window_is_shorter_than_hop()
    {
        var sa = new SpectrumAnalyzer(1024, 1_024_000, maxRate: 25) { Smoothing = 0 };
        int rows = 0;
        sa.Row += _ => rows++;
        var x = Tone(1_024_000, 100000, 409600);            // 0,4 s
        for (int k = 0; k < x.Length; k += 2 * 7000) sa.Process(x.AsSpan(k, Math.Min(2 * 7000, x.Length - k)));
        Assert.Equal(10, rows);
    }

    [Fact]
    public void Spectrum_resizes_on_request_and_keeps_tone_in_right_bin()
    {
        const double fs = 48000;
        var sa = new SpectrumAnalyzer(2048, fs, maxRate: 1e9) { Smoothing = 0 };
        float[]? row = null;
        sa.Row += r => row = r;
        sa.RequestSize(8192);
        sa.Process(Tone(fs, 1500, 8192));
        Assert.NotNull(row);
        Assert.Equal(8192, row!.Length);
        int peak = Array.IndexOf(row, row.Max());
        Assert.InRange(sa.BinHz(peak), 1500 - sa.ResolutionHz, 1500 + sa.ResolutionHz);
    }

    [Theory]
    [InlineData(48077, 3000, 2048, 8192, false, 8192)]
    [InlineData(48077, 6000, 2048, 8192, false, 8192)]
    [InlineData(48077, 12000, 2048, 8192, false, 4096)]
    [InlineData(48077, 24000, 2048, 8192, false, 2048)]
    [InlineData(48077, 40000, 2048, 8192, false, 2048)]
    [InlineData(2_500_000, 100e3, 8192, 65536, true, 32768)]
    [InlineData(2_500_000, 250e3, 8192, 65536, true, 16384)]
    [InlineData(2_500_000, 1e6, 8192, 65536, true, 8192)]
    public void Spectrum_size_for_span(double fs, double span, int min, int max, bool up, int expected) =>
        Assert.Equal(expected, SpectrumAnalyzer.SizeFor(fs, span, 1024, min, max, up));
}
