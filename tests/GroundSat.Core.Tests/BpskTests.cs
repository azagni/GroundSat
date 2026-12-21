// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Decoders;
using Xunit;
using Xunit.Abstractions;

namespace GroundSat.Core.Tests;

public class BpskTests(ITestOutputHelper log)
{
    internal static List<byte[]> Frames(int n) =>
        Enumerable.Range(0, n)
            .Select(i => Ax25.BuildUi("I2KBD-6", "CQ", [], $">Prova {i:00} BPSK 1200 bit/s GroundSat, telemetria IO-26 ITAMSAT"))
            .ToList();

    private static double Gauss(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

    /// <summary>Inviluppo BPSK di più trame con pause (silenzio = inviluppo nullo).</summary>
    private static float[] Envelope(double fs, IEnumerable<byte[]> frames, bool g3ruh, int flags = 32)
    {
        var mod = new BpskModulator(fs, 1200, g3ruh);
        var y = new List<float>(new float[(int)(fs * 0.3)]);
        foreach (var f in frames)
        {
            y.AddRange(mod.Baseband(HdlcEncoder.Tones(f, flags, 4)));
            y.AddRange(new float[(int)(fs * 0.3)]);
        }
        return y.ToArray();
    }

    /// <summary>
    /// Audio USB: inviluppo × cos(2π·fc·t + φ), fc che può derivare (Hz/s), più rumore bianco; Eb/N0 riferito
    /// alla potenza media durante le trame.
    /// </summary>
    internal static float[] Audio(double fs, float[] env, double fc, double ebN0Db, int seed, double driftHzS = 0, double phase0 = 1)
    {
        var y = new float[env.Length];
        double ph = phase0, ps = 0;
        int on = 0;
        for (int k = 0; k < env.Length; k++)
        {
            y[k] = (float)(env[k] * Math.Cos(ph));
            ph += 2 * Math.PI * (fc + driftHzS * k / fs) / fs;
            if (env[k] != 0) { ps += y[k] * y[k]; on++; }
        }
        double p = ps / Math.Max(1, on);
        double n0 = p / 1200 / Math.Pow(10, ebN0Db / 10);
        double sigma = Math.Sqrt(n0 * fs / 2);
        var rnd = new Random(seed);
        for (int k = 0; k < y.Length; k++) y[k] += (float)(sigma * Gauss(rnd));
        return y;
    }

    /// <summary>Canale complesso: inviluppo × e^(j2πΔf·t), più rumore complesso.</summary>
    internal static float[] Iq(double fs, float[] env, double df, double ebN0Db, int seed)
    {
        var y = new float[2 * env.Length];
        double ph = 0.4, ps = 0;
        int on = 0;
        for (int k = 0; k < env.Length; k++)
        {
            y[2 * k] = (float)(env[k] * Math.Cos(ph));
            y[2 * k + 1] = (float)(env[k] * Math.Sin(ph));
            ph += 2 * Math.PI * df / fs;
            if (env[k] != 0) { ps += env[k] * env[k]; on++; }
        }
        double p = ps / Math.Max(1, on);
        double n0 = p / 1200 / Math.Pow(10, ebN0Db / 10);
        double sigma = Math.Sqrt(n0 * fs / 2);            // per componente
        var rnd = new Random(seed);
        for (int k = 0; k < y.Length; k++) y[k] += (float)(sigma * Gauss(rnd));
        return y;
    }

    internal static List<DecodedFrame> DecodeAudio(double fs, float[] y, Bpsk1200Decoder? dec = null)
    {
        dec ??= new Bpsk1200Decoder(fs);
        var got = new List<DecodedFrame>();
        dec.Frame += got.Add;
        for (int i = 0; i < y.Length; i += 960) dec.Process(y.AsSpan(i, Math.Min(960, y.Length - i)));
        return got;
    }

    private static List<DecodedFrame> DecodeIq(double fs, float[] iq)
    {
        var dec = new Bpsk1200Decoder(fs);
        var got = new List<DecodedFrame>();
        dec.Frame += got.Add;
        for (int i = 0; i < iq.Length; i += 1920) dec.ProcessIq(iq.AsSpan(i, Math.Min(1920, iq.Length - i)));
        return got;
    }

    [Theory]
    [InlineData(48000.0, 1500.0, false)]
    [InlineData(48000.0, 1500.0, true)]     // variante con scrambler G3RUH
    [InlineData(48000.0, 2310.0, false)]    // portante fuori centro di 810 Hz
    [InlineData(48000.0, 700.0, false)]    // portante bassa (sotto ~700 Hz l'audio taglia il segnale)
    [InlineData(44100.0, 1650.0, false)]
    public void Audio_Clean_AllFrames(double fs, double fc, bool g3ruh)
    {
        var frames = Frames(4);
        var got = DecodeAudio(fs, Audio(fs, Envelope(fs, frames, g3ruh), fc, 40, 1));
        Assert.Equal(frames.Count, got.Count);
        for (int i = 0; i < frames.Count; i++) Assert.Equal(frames[i], got[i].Bytes);
        log.WriteLine(string.Join(" ", got.Select(g => g.SnrDb.ToString("0.0"))));
        Assert.All(got, g => Assert.True(g.SnrDb > 10, $"SNR {g.SnrDb:0.0}"));
    }

    [Theory]
    [InlineData(48076.923, 0.0)]
    [InlineData(48076.923, -730.0)]        // errore di frequenza residuo (Doppler, ppm)
    [InlineData(48076.923, 1210.0)]
    public void Iq_Clean_AllFrames(double fs, double df)
    {
        var frames = Frames(4);
        var got = DecodeIq(fs, Iq(fs, Envelope(fs, frames, false), df, 40, 2));
        Assert.Equal(frames.Count, got.Count);
    }

    [Fact]
    public void Audio_Drift_Tracks()
    {
        // 60 Hz/s: più del Doppler di un passaggio in VHF non corretto
        var frames = Frames(6);
        var got = DecodeAudio(48000, Audio(48000, Envelope(48000, frames, false), 1300, 20, 3, driftHzS: 60));
        Assert.Equal(6, got.Count);
    }

    [Fact]
    public void Noisy_MostFrames()
    {
        var frames = Frames(20);
        var got = DecodeAudio(48000, Audio(48000, Envelope(48000, frames, false), 1500, 10, 7));
        log.WriteLine($"10 dB Eb/N0: {got.Count}/20");
        Assert.True(got.Count >= 17, $"decodificate {got.Count} di 20");
    }

    [Fact]
    public void NoiseOnly_NoFramesNoDiscarded()
    {
        var rnd = new Random(11);
        var y = new float[48000 * 60];
        for (int i = 0; i < y.Length; i++) y[i] = (float)(0.3 * Gauss(rnd));
        var dec = new Bpsk1200Decoder(48000);
        Assert.Empty(DecodeAudio(48000, y, dec));
        Assert.Equal(0, dec.Stats.BadFrames);
    }

    [Fact(Skip = "misura: si lancia a mano")]
    public void Sensitivity_Table()
    {
        foreach (double eb in new[] { 5.0, 6, 7, 8, 9, 10, 11 })
        {
            int ok = 0;
            for (int s = 0; s < 5; s++)
                ok += DecodeAudio(48000, Audio(48000, Envelope(48000, Frames(10), false), 1500 + 37 * s, eb, 100 + s)).Count;
            log.WriteLine($"Eb/N0 {eb,4:0} dB: {ok}/50");
        }
    }

    [Fact]
    public void Catalog_AutoFromMode()
    {
        Assert.Equal(DecoderCatalog.Bpsk1200, DecoderCatalog.ForMode("BPSK", 1200).Name);
        Assert.Equal("", DecoderCatalog.ForMode("BPSK", 9600).Name);
        Assert.IsAssignableFrom<IIqDecoder>(DecoderCatalog.Create(DecoderCatalog.Bpsk1200, 48000));
    }

    [Fact]
    public void ThroughSimSdr_IqChannel()
    {
        // inviluppo BPSK sulla portante simulata (con 250 Hz d'errore), presa del canale complesso
        var frames = Frames(3);
        var env = Envelope(48000, frames, false);
        var src = new GroundSat.Core.Sdr.SimSource(2_500_000) { NoiseLevel = 0.002 };
        src.SetCenter(145_700_000);
        src.SetSignal("sat", 145_935_250, 0.05);
        src.SetBaseband("sat", env, 48000);
        var rx = new GroundSat.Core.Sdr.SdrReceiver(src) { DemodOffsetHz = 235_000 };
        var dec = new Bpsk1200Decoder(rx.ZoomRate);
        var got = new List<DecodedFrame>();
        dec.Frame += got.Add;
        rx.ChannelTap = iq => dec.ProcessIq(iq);
        int need = (int)(env.Length / 48000.0 * 2_500_000) / 16384 + 2, blocks = 0;
        src.Start((iq, d) =>
        {
            rx.OnIq(iq, d);
            if (++blocks >= need) src.Stop();
        });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (src.Running && sw.Elapsed.TotalSeconds < 30) Thread.Sleep(50);
        Assert.Equal(3, got.Count);
        Assert.InRange(dec.CarrierOffsetHz, 240, 260);
        Assert.True(got[0].SnrDb > 10, $"SNR {got[0].SnrDb:0.0} dB");
    }
}
