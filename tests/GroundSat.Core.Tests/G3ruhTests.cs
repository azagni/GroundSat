// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Decoders;
using Xunit;
using Xunit.Abstractions;

namespace GroundSat.Core.Tests;

public class G3ruhTests(ITestOutputHelper log)
{
    [Fact]
    public void Scrambler_RoundTrip_AndSelfSync()
    {
        var rnd = new Random(2);
        var data = Enumerable.Range(0, 2000).Select(_ => rnd.Next(2)).ToArray();
        var tx = new G3ruhScrambler();
        var line = data.Select(tx.Scramble).ToArray();
        // il descrambler parte senza conoscere lo stato: dal 18° bit in poi i dati tornano esatti
        var rx = new G3ruhScrambler();
        var back = line.Select(rx.Descramble).ToArray();
        Assert.Equal(data.Skip(17), back.Skip(17));
        // un bit sbagliato sulla linea ne guasta esattamente tre (n, n+12, n+17)
        line[500] ^= 1;
        var rx2 = new G3ruhScrambler();
        var back2 = line.Select(rx2.Descramble).ToArray();
        var wrong = Enumerable.Range(17, data.Length - 17).Where(i => back2[i] != data[i]).ToArray();
        Assert.Equal([500, 512, 517], wrong);
    }

    [Fact]
    public void Scrambler_Polynomial()
    {
        // risposta all'impulso del descrambler: 1 nella posizione 0, 12 e 17 (1 + x¹² + x¹⁷)
        var rx = new G3ruhScrambler();
        var y = Enumerable.Range(0, 30).Select(i => rx.Descramble(i == 0 ? 1 : 0)).ToArray();
        Assert.Equal([0, 12, 17], Enumerable.Range(0, 30).Where(i => y[i] == 1));
    }

    internal static List<byte[]> Frames(int n) =>
        Enumerable.Range(0, n)
            .Select(i => Ax25.BuildUi("I2KBD-9", "CQ", ["ARISS"], $">Prova {i:00} G3RUH 9600 bit/s GroundSat, IO-26 ITAMSAT 1993"))
            .ToList();

    /// <summary>Banda base G3RUH con rumore gaussiano; <paramref name="ebN0Db"/>: Eb/N0 rispetto al livello ±0,9.</summary>
    internal static float[] Signal(double fs, IEnumerable<byte[]> frames, double ebN0Db, int seed,
                                   double dc = 0, bool invert = false, double gain = 1)
    {
        var mod = new G3ruhModulator(fs);
        var y = new List<float>(new float[(int)(fs * 0.05)]);
        foreach (var f in frames)
        {
            y.AddRange(mod.Modulate(HdlcEncoder.Tones(f, 32, 4)));
            y.AddRange(new float[(int)(fs * 0.02)]);
        }
        var a = y.ToArray();
        var rnd = new Random(seed);
        // N0 = σ²/(fs/2); Eb = A²/baud  →  σ² = A²·(fs/2)/(baud·Eb/N0)
        double sigma = Math.Sqrt(0.81 * (fs / 2) / (9600 * Math.Pow(10, ebN0Db / 10)));
        for (int i = 0; i < a.Length; i++)
        {
            double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
            double v = (invert ? -a[i] : a[i]) + sigma * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
            a[i] = (float)(gain * (v + dc));
        }
        return a;
    }

    internal static List<DecodedFrame> Decode(double fs, float[] y, G3ruh9600Decoder? dec = null)
    {
        dec ??= new G3ruh9600Decoder(fs);
        var got = new List<DecodedFrame>();
        dec.Frame += got.Add;
        for (int i = 0; i < y.Length; i += 1000)
            dec.Process(y.AsSpan(i, Math.Min(1000, y.Length - i)));
        return got;
    }

    [Theory]
    [InlineData(48000.0)]
    [InlineData(48076.923)]
    [InlineData(44100.0)]
    [InlineData(96000.0)]
    public void Clean_AllFrames(double fs)
    {
        var frames = Frames(5);
        var got = Decode(fs, Signal(fs, frames, 40, 1));
        Assert.Equal(frames.Count, got.Count);
        for (int i = 0; i < frames.Count; i++) Assert.Equal(frames[i], got[i].Bytes);
        Assert.StartsWith("I2KBD-9>CQ,ARISS:>Prova 00", got[0].Text);
        log.WriteLine(string.Join(" ", got.Select(g => g.SnrDb.ToString("0.0"))));
        Assert.All(got, g => Assert.True(g.SnrDb > 12, $"SNR {g.SnrDb:0.0}"));
    }

    [Fact]
    public void Noisy_MostFrames()
    {
        var frames = Frames(20);
        var got = Decode(48000, Signal(48000, frames, 11, 7));
        log.WriteLine($"11 dB Eb/N0: {got.Count}/20");
        Assert.True(got.Count >= 18, $"decodificate {got.Count} di 20");
    }

    [Theory]
    [InlineData(0.5, false, 1.0)]    // continua: errore di frequenza di metà deviazione
    [InlineData(-0.7, false, 1.0)]
    [InlineData(0.0, true, 1.0)]     // polarità invertita (discriminatore o radio rovesciati)
    [InlineData(0.2, true, 0.05)]    // livello basso
    [InlineData(0.0, false, 8.0)]    // livello alto
    public void Offset_Polarity_Level(double dc, bool invert, double gain)
    {
        var frames = Frames(5);
        var got = Decode(48000, Signal(48000, frames, 20, 4, dc, invert, gain));
        Assert.Equal(5, got.Count);
    }

    [Fact]
    public void NoiseOnly_NoFramesNoDiscarded()
    {
        var rnd = new Random(9);
        var y = new float[48000 * 60];
        for (int i = 0; i < y.Length; i++) y[i] = (float)(0.5 * (rnd.NextDouble() * 2 - 1));
        var dec = new G3ruh9600Decoder(48000);
        var got = Decode(48000, y, dec);
        Assert.Empty(got);
        Assert.Equal(0, dec.Stats.BadFrames);
    }

    [Fact(Skip = "misura: si lancia a mano")]
    public void Sensitivity_Table()
    {
        foreach (double eb in new[] { 6.0, 7, 8, 9, 10, 11, 12 })
        {
            int ok = 0;
            for (int s = 0; s < 5; s++) ok += Decode(48076.923, Signal(48076.923, Frames(10), eb, 100 + s)).Count;
            log.WriteLine($"Eb/N0 {eb,4:0} dB: {ok}/50");
        }
    }

    [Fact]
    public void Catalog_AutoFromMode()
    {
        Assert.Equal(DecoderCatalog.Ax25G3ruh9600, DecoderCatalog.ForMode("GMSK", 9600).Name);
        Assert.Equal(DecoderCatalog.Ax25G3ruh9600, DecoderCatalog.ForMode("FSK", 9600).Name);
        Assert.Equal(DecoderCatalog.Ax25G3ruh9600, DecoderCatalog.ForMode("FSK", null).Name);
        Assert.Equal("", DecoderCatalog.ForMode("GMSK", 4800).Name);
        Assert.Equal(12000, DecoderCatalog.ChannelHalfBandHz(DecoderCatalog.Ax25G3ruh9600));
    }

    [Fact]
    public void ThroughSimSdr_FmChannel()
    {
        // banda base G3RUH modulata in FM (±3 kHz) sulla portante simulata, presa del canale, discriminatore
        var frames = Frames(3);
        var mod = new G3ruhModulator(48000);
        var audio = new List<float>(new float[4800]);
        foreach (var f in frames) { audio.AddRange(mod.Modulate(HdlcEncoder.Tones(f, 32, 4))); audio.AddRange(new float[4800]); }

        var src = new GroundSat.Core.Sdr.SimSource(2_500_000) { NoiseLevel = 0.002 };
        src.SetCenter(435_000_000);
        src.SetSignal("sat", 435_225_000, 0.05);
        src.SetFmAudio("sat", audio.ToArray(), 48000, 3000);
        var rx = new GroundSat.Core.Sdr.SdrReceiver(src) { DemodOffsetHz = 225_000 };
        var disc = new FmDiscriminator(rx.ZoomRate, DecoderCatalog.ChannelHalfBandHz(DecoderCatalog.Ax25G3ruh9600));
        var dec = new G3ruh9600Decoder(rx.ZoomRate);
        var got = new List<DecodedFrame>();
        dec.Frame += got.Add;
        rx.ChannelTap = iq => dec.Process(disc.Process(iq));
        int need = (int)(audio.Count / 48000.0 * 2_500_000) / 16384 + 2, blocks = 0;
        src.Start((iq, d) =>
        {
            rx.OnIq(iq, d);
            if (++blocks >= need) src.Stop();
        });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (src.Running && sw.Elapsed.TotalSeconds < 30) Thread.Sleep(50);
        Assert.Equal(3, got.Count);
        Assert.Equal(frames[2], got[2].Bytes);
        Assert.True(got[0].SnrDb > 10, $"SNR {got[0].SnrDb:0.0} dB");
    }
}
