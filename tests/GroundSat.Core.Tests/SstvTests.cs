// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Decoders;
using Xunit;
using Xunit.Abstractions;

namespace GroundSat.Core.Tests;

public class SstvTests(ITestOutputHelper log)
{
    private static double Gauss(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

    /// <summary>Aggiunge rumore bianco con SNR riferito a 3 kHz (ampiezza del segnale 0,5).</summary>
    private static float[] Noisy(float[] y, double snr3k, double fs, int seed)
    {
        var rnd = new Random(seed);
        double ps = 0.5 * 0.5 / 2;
        double sigma = Math.Sqrt(ps / Math.Pow(10, snr3k / 10) * (fs / 2) / 3000);
        var r = new float[y.Length];
        for (int i = 0; i < y.Length; i++) r[i] = (float)(y[i] + sigma * Gauss(rnd));
        return r;
    }

    private static (List<DecodedFrame> Frames, SstvDecoder Dec) Decode(float[] y, double fs = 48000,
                                                                      Action<SstvDecoder>? setup = null, Action<SstvDecoder, int>? step = null)
    {
        var dec = new SstvDecoder(fs);
        setup?.Invoke(dec);
        var got = new List<DecodedFrame>();
        dec.Frame += got.Add;
        for (int i = 0; i < y.Length; i += 960)
        {
            step?.Invoke(dec, i);
            dec.Process(y.AsSpan(i, Math.Min(960, y.Length - i)));
        }
        return (got, dec);
    }

    /// <summary>PSNR (dB) fra due immagini RGB, senza le 6 colonne ai bordi (fronti del filtro).</summary>
    private static double Psnr(byte[] a, byte[] b, int w, int h, int rows = int.MaxValue)
    {
        double se = 0;
        long n = 0;
        for (int y = 0; y < Math.Min(h, rows); y++)
            for (int x = 6; x < w - 6; x++)
                for (int c = 0; c < 3; c++)
                {
                    int i = 3 * (y * w + x) + c;
                    double d = a[i] - b[i];
                    se += d * d;
                    n++;
                }
        return 10 * Math.Log10(255.0 * 255 / Math.Max(se / n, 1e-9));
    }

    /// <summary>
    /// Immagine che il modo può rendere al meglio: nei PD e nel Robot 36 la crominanza è una per coppia di
    /// righe, nel Robot 72 è piena. Il PSNR rispetto a questa misura il solo decoder.
    /// </summary>
    private static byte[] Reference(SstvMode m, byte[] card)
    {
        if (m.Color is SstvColor.Rgb or SstvColor.Robot72) return card;
        int w = m.Width;
        var r = new byte[card.Length];
        for (int y = 0; y < m.Height; y += 2)
            for (int x = 0; x < w; x++)
            {
                int i0 = 3 * (y * w + x), i1 = 3 * (Math.Min(y + 1, m.Height - 1) * w + x);
                var a = SstvModes.ToYcc(card[i0], card[i0 + 1], card[i0 + 2]);
                var b = SstvModes.ToYcc(card[i1], card[i1 + 1], card[i1 + 2]);
                double cb = (a.Cb + b.Cb) / 2, cr = (a.Cr + b.Cr) / 2;
                (r[i0], r[i0 + 1], r[i0 + 2]) = SstvModes.ToRgb(a.Y, cb, cr);
                if (y + 1 < m.Height) (r[i1], r[i1 + 1], r[i1 + 2]) = SstvModes.ToRgb(b.Y, cb, cr);
            }
        return r;
    }

    [Fact]
    public void Modes_Timing()
    {
        // durate note dei modi (s)
        var expect = new Dictionary<string, double>
        {
            ["Robot 36"] = 36, ["Robot 72"] = 72, ["Martin M1"] = 114.3, ["Martin M2"] = 58.1, ["Scottie S1"] = 109.6,
            ["Scottie S2"] = 71.1, ["Scottie DX"] = 268.9, ["PD50"] = 49.7, ["PD90"] = 90.0, ["PD120"] = 126.1,
            ["PD160"] = 160.9, ["PD180"] = 187.1, ["PD240"] = 248.0, ["PD290"] = 288.7,
        };
        foreach (var m in SstvModes.All)
        {
            log.WriteLine($"{m.Name,-11} VIS {m.Vis,3} {m.Width}×{m.Height} riga {m.LineMs:0.000} ms, {m.Seconds:0.0} s");
            Assert.InRange(m.Seconds, expect[m.Name] - 0.3, expect[m.Name] + 1.0);   // Scottie: + sincronismo iniziale e mezza riga
        }
        Assert.Equal(SstvModes.All.Length, SstvModes.All.Select(m => m.Vis).Distinct().Count());
    }

    [Fact]
    public void Png_Signature()
    {
        var png = Png.Encode(SstvEncoder.TestCard(64, 32), 64, 32);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        Assert.Equal("IHDR", System.Text.Encoding.ASCII.GetString(png, 12, 4));
        Assert.Equal("IEND", System.Text.Encoding.ASCII.GetString(png, png.Length - 8, 4));
    }

    [Theory]
    [InlineData("Robot 36", 23)]
    [InlineData("Robot 72", 28)]
    [InlineData("Martin M1", 31)]
    [InlineData("Martin M2", 25)]
    [InlineData("Scottie S1", 32)]
    [InlineData("Scottie S2", 27)]
    [InlineData("Scottie DX", 40)]
    [InlineData("PD50", 28)]
    [InlineData("PD90", 34)]
    [InlineData("PD120", 28)]
    [InlineData("PD160", 33)]
    [InlineData("PD180", 30)]
    [InlineData("PD240", 34)]
    [InlineData("PD290", 31)]
    public void Clean_AllModes(string name, double minPsnr)
    {
        var m = SstvModes.ByName(name)!;
        var card = SstvEncoder.TestCard(m.Width, m.Height);
        var refImg = Reference(m, card);
        var (got, dec) = Decode(Noisy(SstvEncoder.Audio(m, card, 48000), 40, 48000, 1));
        Assert.Single(got);
        var img = dec.Image!;
        double p = Psnr(refImg, img.Rgb, m.Width, m.Height);
        log.WriteLine($"{name}: {got[0].Text} · PSNR {p:0.0} dB · SNR video {got[0].SnrDb:0.0} dB");
        Assert.Equal(m, img.Mode);
        Assert.Equal(m.Height, img.Rows);
        Assert.InRange(p, minPsnr, 99);
    }

    /// <summary>Clock del trasmettitore sbagliato di ±500 ppm: senza correzione l'immagine sarebbe inclinata.</summary>
    [Theory]
    [InlineData("PD120", 500)]
    [InlineData("PD120", -500)]
    [InlineData("Martin M1", 400)]
    [InlineData("Scottie S1", -400)]
    [InlineData("Robot 36", 500)]
    public void Clock_Slant(string name, double ppm)
    {
        var m = SstvModes.ByName(name)!;
        var card = SstvEncoder.TestCard(m.Width, m.Height);
        var refImg = Reference(m, card);
        var (got, dec) = Decode(Noisy(SstvEncoder.Audio(m, card, 48000, clockPpm: ppm), 40, 48000, 2));
        Assert.Single(got);
        double p = Psnr(refImg, dec.Image!.Rgb, m.Width, m.Height);
        log.WriteLine($"{name} {ppm:+0;-0} ppm: PSNR {p:0.0} dB");
        Assert.InRange(p, name == "Robot 36" ? 23 : 28, 99);
    }

    /// <summary>Ingresso SDR: canale a 48 076,9 S/s (2,5 MS/s / 52).</summary>
    [Fact]
    public void SdrRate()
    {
        double fs = 2.5e6 / 52;
        var m = SstvModes.ByName("PD120")!;
        var card = SstvEncoder.TestCard(m.Width, m.Height);
        var refImg = Reference(m, card);
        var (got, dec) = Decode(Noisy(SstvEncoder.Audio(m, card, fs), 40, fs, 3), fs);
        Assert.Single(got);
        double p = Psnr(refImg, dec.Image!.Rgb, m.Width, m.Height);
        log.WriteLine($"PSNR {p:0.0} dB");
        Assert.InRange(p, 24, 99);
    }

    [Theory]
    [InlineData(15, 17)]
    [InlineData(10, 12.5)]
    public void Noisy_PD120(double snr3k, double minPsnr)
    {
        var m = SstvModes.ByName("PD120")!;
        var card = SstvEncoder.TestCard(m.Width, m.Height);
        var refImg = Reference(m, card);
        var (got, dec) = Decode(Noisy(SstvEncoder.Audio(m, card, 48000), snr3k, 48000, 4));
        Assert.Single(got);
        double p = Psnr(refImg, dec.Image!.Rgb, m.Width, m.Height);
        log.WriteLine($"SNR {snr3k} dB in 3 kHz: PSNR {p:0.0} dB · SNR video {got[0].SnrDb:0.0} dB");
        Assert.InRange(p, minPsnr, 99);
    }

    /// <summary>Il segnale sparisce a metà immagine: si pubblica la parte ricevuta.</summary>
    [Fact]
    public void Lost_Partial()
    {
        var m = SstvModes.ByName("Martin M2")!;
        var card = SstvEncoder.TestCard(m.Width, m.Height);
        var refImg = Reference(m, card);
        var y = SstvEncoder.Audio(m, card, 48000, tailSec: 0);
        int cut = (int)(48000 * (0.5 + 0.91 + m.Seconds / 2));
        var z = new float[cut + 48000 * 20];
        Array.Copy(y, z, cut);
        var (got, dec) = Decode(Noisy(z, 30, 48000, 5));
        Assert.Single(got);
        log.WriteLine(got[0].Text);
        Assert.InRange(dec.Image!.Rows, m.Height / 2 - 6, m.Height / 2 + 2);
        Assert.InRange(Psnr(refImg, dec.Image.Rgb, m.Width, m.Height, dec.Image.Rows - 2), 25, 99);   // l'ultima riga è tagliata a metà
    }

    /// <summary>
    /// Modo scelto a mano, ricezione presa a metà (niente VIS, primo 30 % dell'immagine perso): l'immagine
    /// parte dai sincronismi e le righe ricevute sono quelle giuste.
    /// </summary>
    [Theory]
    [InlineData("PD120", 27)]
    [InlineData("Martin M1", 28)]
    [InlineData("Scottie S1", 28)]
    [InlineData("Robot 36", 21)]
    public void Forced_NoVis_Midway(string name, double minPsnr)
    {
        var m = SstvModes.ByName(name)!;
        var card = SstvEncoder.TestCard(m.Width, m.Height);
        var refImg = Reference(m, card);
        var y = SstvEncoder.Audio(m, card, 48000, tailSec: 0);
        int from = (int)(48000 * (0.5 + 0.91 + 0.3 * m.Seconds));
        var z = new float[y.Length - from + (int)(48000 * (40 * m.LineMs / 1000 + 2))];
        Array.Copy(y, from, z, 0, y.Length - from);
        var (got, dec) = Decode(Noisy(z, 30, 48000, 7), setup: d => d.ForcedMode = m);
        log.WriteLine($"immagine: {(dec.Image is { } im ? $"{im.Rows} righe, finita {im.Done}" : "nessuna")}");
        Assert.Single(got);
        log.WriteLine(got[0].Text);
        var img = dec.Image!;
        int per = m.Color == SstvColor.Pd ? 2 : 1;
        Assert.InRange(img.Rows, (int)(0.7 * m.Height) - 6 * per, (int)(0.7 * m.Height) + 2 * per);
        // le righe ricevute sono le ultime dell'immagine: confronto con la parte bassa del riferimento
        int skip = 2 * per, off = m.Height - img.Rows, w = m.Width;
        int n = img.Rows - skip;
        var a = new byte[3 * w * n];
        var b = new byte[3 * w * n];
        Array.Copy(refImg, 3 * w * (off + skip), a, 0, a.Length);
        Array.Copy(img.Rgb, 3 * w * skip, b, 0, b.Length);
        double psnr = Psnr(a, b, w, n);
        log.WriteLine($"{name}: {img.Rows} righe, PSNR {psnr:0.0} dB");
        Assert.InRange(psnr, minPsnr, 99);
    }

    /// <summary>Senza modo scelto, la stessa ricezione presa a metà non dà nulla (serve il VIS).</summary>
    [Fact]
    public void NotForced_NoVis_Nothing()
    {
        var m = SstvModes.ByName("PD120")!;
        var y = SstvEncoder.Audio(m, SstvEncoder.TestCard(m.Width, m.Height), 48000);
        int from = (int)(48000 * (0.5 + 0.91 + 0.3 * m.Seconds));
        var (got, dec) = Decode(y[from..]);
        Assert.Empty(got);
        Assert.Null(dec.Image);
    }

    /// <summary>Modo scelto a mano e solo rumore: nessuna falsa partenza sui sincronismi.</summary>
    [Theory]
    [InlineData("Robot 36")]
    [InlineData("Martin M1")]
    [InlineData("PD120")]
    public void Forced_NoiseOnly_Nothing(string name)
    {
        var rnd = new Random(8);
        var y = new float[48000 * 60];
        for (int i = 0; i < y.Length; i++) y[i] = (float)(0.1 * Gauss(rnd));
        var (got, dec) = Decode(y, setup: d => d.ForcedMode = SstvModes.ByName(name));
        Assert.Empty(got);
        Assert.Null(dec.Image);
    }

    /// <summary>Correzione dell'inclinazione spenta: a +500 ppm l'immagine peggiora molto (la correzione serve).</summary>
    [Fact]
    public void Slant_Off_Worse()
    {
        var m = SstvModes.ByName("PD120")!;
        var card = SstvEncoder.TestCard(m.Width, m.Height);
        var refImg = Reference(m, card);
        var y = SstvEncoder.Audio(m, card, 48000, clockPpm: 500);
        double on = Psnr(refImg, Decode(y).Dec.Image!.Rgb, m.Width, m.Height);
        double off = Psnr(refImg, Decode(y, setup: d => d.AutoSlant = false).Dec.Image!.Rgb, m.Width, m.Height);
        log.WriteLine($"+500 ppm: correzione {on:0.0} dB, senza {off:0.0} dB");
        Assert.InRange(on, 28, 99);
        Assert.True(off < on - 5);
    }

    /// <summary>FINE a metà immagine: l'immagine si chiude subito e si pubblica con le righe arrivate.</summary>
    [Fact]
    public void RequestFinish_Midway()
    {
        var m = SstvModes.ByName("PD120")!;
        var y = SstvEncoder.Audio(m, SstvEncoder.TestCard(m.Width, m.Height), 48000);
        int at = (int)(48000 * (0.5 + 0.91 + m.Seconds / 2));
        bool asked = false;
        var (got, dec) = Decode(y, step: (d, i) => { if (!asked && i >= at) { asked = true; d.RequestFinish(); } });
        Assert.Single(got);
        log.WriteLine(got[0].Text);
        Assert.InRange(dec.Image!.Rows, m.Height / 2 - 12, m.Height / 2 + 2);
    }

    /// <summary>SALVA ORA con un modo scelto a mano: il resto della stessa trasmissione non riapre un'immagine.</summary>
    [Fact]
    public void RequestFinish_Forced_NoRestart()
    {
        var m = SstvModes.ByName("Robot 36")!;
        var y = SstvEncoder.Audio(m, SstvEncoder.TestCard(m.Width, m.Height), 48000);
        int at = (int)(48000 * (0.5 + 0.91 + m.Seconds / 2));
        bool asked = false;
        var (got, dec) = Decode(y, setup: d => d.ForcedMode = m,
                                step: (d, i) => { if (!asked && i >= at) { asked = true; d.RequestFinish(); } });
        foreach (var f in got) log.WriteLine(f.Text);
        Assert.Single(got);
        Assert.True(dec.Image!.Done);
    }

    [Fact]
    public void NoiseOnly_Nothing()
    {
        var rnd = new Random(6);
        var y = new float[48000 * 60];
        for (int i = 0; i < y.Length; i++) y[i] = (float)(0.1 * Gauss(rnd));
        var (got, dec) = Decode(y);
        Assert.Empty(got);
        Assert.Null(dec.Image);
    }

    [Fact]
    public void Catalog_Sstv()
    {
        Assert.Equal((DecoderCatalog.Sstv, ""), DecoderCatalog.ForMode("SSTV", null));
        Assert.IsType<SstvDecoder>(DecoderCatalog.Create(DecoderCatalog.Sstv, 48000));
    }
}
