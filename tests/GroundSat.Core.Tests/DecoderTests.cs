// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Decoders;
using Xunit;

namespace GroundSat.Core.Tests;

public class DecoderTests
{
    [Fact]
    public void Fcs_StandardCheckValue()
    {
        // CRC-16/X-25 di "123456789" = 0x906E
        Assert.Equal(0x906E, Ax25.Fcs("123456789"u8));
    }

    [Fact]
    public void Ui_RoundTripText()
    {
        var f = Ax25.BuildUi("RS0ISS", "CQ", ["WIDE1-1*", "ARISS"], "=4530.00N/00910.00E-Test");
        Assert.True(Ax25.CheckFcs(f));
        Assert.Equal("RS0ISS>CQ,WIDE1-1*,ARISS:=4530.00N/00910.00E-Test", Ax25.ToText(f));
        f[20] ^= 1;
        Assert.False(Ax25.CheckFcs(f));
    }

    /// <summary>Trama IQ2LB&gt;IW2OHX-4 con controllo, PID (−1: assente) e informazione dati; comando o risposta.</summary>
    private static byte[] Connected(int ctrl, int pid, byte[] info, bool command = true)
    {
        var ui = Ax25.BuildUi("IQ2LB", "IW2OHX-4", [], "");
        var body = ui[..14].ToList();
        body[6] = (byte)(body[6] | (command ? 0x80 : 0));             // bit C della destinazione
        body[13] = (byte)(body[13] | (command ? 0 : 0x80));            // bit C della sorgente
        body.Add((byte)ctrl);
        if (pid >= 0) body.Add((byte)pid);
        body.AddRange(info);
        ushort fcs = Ax25.Fcs(body.ToArray());
        body.Add((byte)(fcs & 0xFF));
        body.Add((byte)(fcs >> 8));
        return body.ToArray();
    }

    [Fact]
    public void Connected_FlexNetFrames_ReadableText()
    {
        // trame ricevute da Alberto il 21/12/2026 su 144,824 MHz
        Assert.Equal("IQ2LB>IW2OHX-4:<I S4 R4 FlexNet>3IW2OHX112302 ⏎",
                     Ax25.ToText(Connected(0x88, 0xCE, "3IW2OHX112302 \r"u8.ToArray())));
        Assert.Equal("IQ2LB>IW2OHX-4:<I S6 R5 FlexNet>156⏎", Ax25.ToText(Connected(0xAC, 0xCE, "156\r"u8.ToArray())));
        Assert.Equal("IQ2LB>IW2OHX-4:<RR R6 P>", Ax25.ToText(Connected(0xD1, -1, [])));
        Assert.Equal("IQ2LB>IW2OHX-4:<RR R6 F>", Ax25.ToText(Connected(0xD1, -1, [], command: false)));
        Assert.Equal("IQ2LB>IW2OHX-4:<SABM P>", Ax25.ToText(Connected(0x3F, -1, [])));
        Assert.Equal("IQ2LB>IW2OHX-4:<UA F>", Ax25.ToText(Connected(0x73, -1, [], command: false)));
        Assert.Equal("IQ2LB>IW2OHX-4:<REJ R2>", Ax25.ToText(Connected(0x49, -1, [])));
        // binario: esadecimale; UI con un altro protocollo: nome del protocollo
        Assert.Equal("IQ2LB>IW2OHX-4:<I S0 R0 NET/ROM> 01 02 FF 00", Ax25.ToText(Connected(0x00, 0xCF, [1, 2, 0xFF, 0])));
        Assert.Equal("IQ2LB>IW2OHX-4:<UI IP> 45 00 00 14", Ax25.ToText(Connected(0x03, 0xCC, [0x45, 0, 0, 0x14])));
    }

    [Fact]
    public void Hdlc_ExtractsFrameWithStuffing()
    {
        // 0x7E e 0x7F (sei e sette 1) nelle informazioni obbligano al riempimento
        var f = Ax25.BuildUi("I2KBD", "APRS", [], "~\u007f~~\u007f");
        var tones = HdlcEncoder.Tones(f, 4, 2);
        var d = new HdlcDeframer();
        var got = new List<(byte[] F, bool Ok)>();
        d.Frame += (b, ok) => got.Add((b, ok));
        bool last = true;
        foreach (bool t in tones)
        {
            d.Bit(t == last ? 1 : 0);
            last = t;
        }
        Assert.Single(got);
        Assert.True(got[0].Ok);
        Assert.Equal(f, got[0].F);
    }

    private static float[] Signal(double fs, IEnumerable<byte[]> frames, double snrDb, int seed, bool tilt = false)
    {
        var mod = new Afsk1200Modulator(fs);
        var audio = new List<float>();
        audio.AddRange(new float[(int)(fs * 0.2)]);
        foreach (var f in frames)
        {
            audio.AddRange(mod.Modulate(HdlcEncoder.Tones(f, 24, 3)));
            audio.AddRange(new float[(int)(fs * 0.1)]);
        }
        var y = audio.ToArray();
        if (tilt)
        {
            // preenfasi grossolana: il tono a 2200 Hz esce 6 dB più forte (derivata + parte diretta)
            float prev = 0;
            for (int i = 0; i < y.Length; i++)
            {
                float d = (y[i] - prev) * (float)(fs / (2 * Math.PI * 1700));
                prev = y[i];
                y[i] = 0.5f * y[i] + 0.5f * d;
            }
        }
        // rumore gaussiano: potenza del segnale 0,125 (ampiezza 0,5), SNR nella banda di 3 kHz
        var rnd = new Random(seed);
        double sigma = Math.Sqrt(0.125 / Math.Pow(10, snrDb / 10) * (fs / 2) / 3000);
        for (int i = 0; i < y.Length; i++)
        {
            double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
            y[i] += (float)(sigma * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2));
        }
        return y;
    }

    private static List<DecodedFrame> Decode(double fs, float[] y)
    {
        var dec = new Afsk1200Decoder(fs);
        var got = new List<DecodedFrame>();
        dec.Frame += got.Add;
        for (int i = 0; i < y.Length; i += 1024)
            dec.Process(y.AsSpan(i, Math.Min(1024, y.Length - i)));
        return got;
    }

    private static List<byte[]> Frames(int n) =>
        Enumerable.Range(0, n)
            .Select(i => Ax25.BuildUi("RS0ISS", "CQ", ["ARISS"], $">Prova {i:00} GroundSat AFSK 1200 bit/s, IO-26 ITAMSAT"))
            .ToList();

    [Theory]
    [InlineData(48000.0)]
    [InlineData(48076.923)]     // uscita del discriminatore FM dell'SDR (2,5 MS/s / 52)
    [InlineData(44100.0)]
    public void Afsk_CleanSignal_AllFrames(double fs)
    {
        var frames = Frames(5);
        var got = Decode(fs, Signal(fs, frames, 40, 1));
        Assert.Equal(frames.Count, got.Count);
        for (int i = 0; i < frames.Count; i++)
        {
            Assert.Equal(frames[i], got[i].Bytes);
            Assert.StartsWith("RS0ISS>CQ,ARISS:>Prova", got[i].Text);
        }
    }

    [Fact]
    public void Afsk_NoisySignal_MostFrames()
    {
        var frames = Frames(20);
        var got = Decode(48000, Signal(48000, frames, 12, 7));
        Assert.True(got.Count >= 18, $"decodificate {got.Count} di 20 a 12 dB");
        Assert.All(got, g => Assert.True(g.Ok));
    }

    [Fact]
    public void Afsk_PreEmphasis_Decodes()
    {
        var frames = Frames(5);
        var got = Decode(48000, Signal(48000, frames, 25, 3, tilt: true));
        Assert.Equal(5, got.Count);
    }

    [Fact]
    public void Afsk_NoiseOnly_NoFrames()
    {
        var got = Decode(48000, Signal(48000, [], 0, 5).Concat(new float[48000 * 5]).ToArray());
        Assert.Empty(got);
    }

    [Fact]
    public void Afsk_NoiseOnly_NoDiscardedCount()
    {
        // il rumore produce qualche «trama» casuale con la FCS sbagliata: non deve contare come scartata
        var rnd = new Random(3);
        var y = new float[48000 * 60];
        for (int i = 0; i < y.Length; i++) y[i] = (float)(0.3 * (rnd.NextDouble() * 2 - 1));
        var dec = new Afsk1200Decoder(48000);
        for (int i = 0; i < y.Length; i += 1000) dec.Process(y.AsSpan(i, 1000));
        Assert.Equal(0, dec.Stats.BadFrames);
        Assert.Equal(0, dec.Stats.GoodFrames);
    }

    [Fact]
    public void Catalog_AutoFromMode()
    {
        Assert.Equal(DecoderCatalog.Ax25Afsk1200, DecoderCatalog.ForMode("AFSK", 1200).Name);
        Assert.Equal("", DecoderCatalog.ForMode("BPSK", 9600).Name);
        Assert.Contains("in arrivo", DecoderCatalog.ForMode("BPSK", 9600).Why);
    }
}

public class DecoderSdrTests
{
    [Fact]
    public void Afsk_ThroughSimSdr_FmChannel()
    {
        // pacchetti AFSK modulati in FM sulla portante simulata, ripresi dalla presa del canale e
        // demodulati dal discriminatore: la catena completa dell'SDR
        var frames = Enumerable.Range(0, 3).Select(i => Ax25.BuildUi("RS0ISS", "CQ", [], $"FM {i}")).ToList();
        var mod = new Afsk1200Modulator(48000);
        var audio = new List<float>(new float[4800]);
        foreach (var f in frames) { audio.AddRange(mod.Modulate(HdlcEncoder.Tones(f, 24, 3), 0.9f)); audio.AddRange(new float[4800]); }

        var src = new GroundSat.Core.Sdr.SimSource(2_500_000) { NoiseLevel = 0.002 };
        src.SetCenter(145_600_000);
        src.SetSignal("sat", 145_825_000, 0.05);
        src.SetFmAudio("sat", audio.ToArray(), 48000, 3000);
        var rx = new GroundSat.Core.Sdr.SdrReceiver(src) { DemodOffsetHz = 225_000 };
        var disc = new FmDiscriminator(rx.ZoomRate);
        var dec = new Afsk1200Decoder(rx.ZoomRate);
        var got = new List<DecodedFrame>();
        dec.Frame += got.Add;
        rx.ChannelTap = iq => dec.Process(disc.Process(iq));
        // la sorgente simulata gira in tempo reale: si ferma dopo la durata dell'audio
        int need = (int)(audio.Count / 48000.0 * 2_500_000) / 16384 + 2, blocks = 0;
        src.Start((iq, d) =>
        {
            rx.OnIq(iq, d);
            if (++blocks >= need) src.Stop();
        });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (src.Running && sw.Elapsed.TotalSeconds < 30) Thread.Sleep(50);
        Assert.Equal(3, got.Count);
        Assert.Equal("RS0ISS>CQ:FM 2", got[2].Text);
        Assert.True(got[0].SnrDb > 10, $"SNR {got[0].SnrDb:0.0} dB");
    }
}
