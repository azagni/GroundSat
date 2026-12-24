// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Decoders;
using Xunit;
using Xunit.Abstractions;

namespace GroundSat.Core.Tests;

public class Ao40Tests(ITestOutputHelper log)
{
    internal static byte[] Payload(int seed)
    {
        var d = new byte[256];
        new Random(seed).NextBytes(d);
        d[0] = 0x81;
        return d;
    }

    [Fact]
    public void Rs_GeneratorMatchesSpec()
    {
        // potenze di α dei coefficienti G0…G16 nella specifica di Karn (simmetrici)
        int[] spec = [0, 249, 59, 66, 4, 43, 126, 251, 97, 30, 3, 213, 50, 66, 170, 5, 24];
        for (int i = 0; i <= 16; i++)
        {
            Assert.Equal(spec[i], Ao40Fec.Rs.LogOf(Ao40Fec.Rs.Generator[i]));
            Assert.Equal(spec[i], Ao40Fec.Rs.LogOf(Ao40Fec.Rs.Generator[32 - i]));
        }
    }

    [Fact]
    public void Pn_IsCcsds()
    {
        Assert.Equal(new byte[] { 0xFF, 0x48, 0x0E, 0xC0, 0x9A, 0x0D, 0x70, 0xBC }, Ao40Fec.Pn[..8]);
        Assert.Equal(Ao40Fec.Pn[0], Ao40Fec.Pn[255]);          // periodo 255
    }

    [Fact]
    public void Rs_Corrects16_Rejects17()
    {
        var rnd = new Random(3);
        for (int trial = 0; trial < 50; trial++)
        {
            var cw = new byte[160];
            rnd.NextBytes(cw.AsSpan(0, 128));
            Ao40Fec.Rs.Encode(cw);
            var orig = (byte[])cw.Clone();
            Assert.Equal(0, Ao40Fec.Rs.Decode(cw));
            int ne = 1 + trial % 16;
            foreach (int p in Enumerable.Range(0, 160).OrderBy(_ => rnd.Next()).Take(ne)) cw[p] ^= (byte)rnd.Next(1, 256);
            Assert.Equal(ne, Ao40Fec.Rs.Decode(cw));
            Assert.Equal(orig, cw);
        }
        int wrong = 0;
        for (int trial = 0; trial < 50; trial++)
        {
            var cw = new byte[160];
            rnd.NextBytes(cw.AsSpan(0, 128));
            Ao40Fec.Rs.Encode(cw);
            foreach (int p in Enumerable.Range(0, 160).OrderBy(_ => rnd.Next()).Take(17)) cw[p] ^= (byte)rnd.Next(1, 256);
            if (Ao40Fec.Rs.Decode(cw) >= 0) wrong++;
        }
        Assert.True(wrong <= 1, $"{wrong} parole con 17 errori accettate");
    }

    [Fact]
    public void Codec_RoundTrip_SyncAndLength()
    {
        var d = Payload(1);
        var ch = Ao40Fec.Encode(d);
        Assert.Equal(5200, ch.Length);
        for (int j = 0; j < 65; j++) Assert.Equal(Ao40Fec.Sync[j], ch[j * 80]);
        var soft = ch.Select(b => b == 1 ? 1f : -1f).ToArray();
        var r = Ao40Fec.Decode(soft);
        Assert.NotNull(r);
        Assert.Equal(d, r!.Value.Data);
        Assert.Equal(0, r.Value.Corrected);
    }

    [Fact]
    public void Codec_SoftNoise_Decodes()
    {
        // Es/N0 = 1 dB per simbolo di canale: il Viterbi soffice e il RS devono bastare
        var d = Payload(2);
        var ch = Ao40Fec.Encode(d);
        var rnd = new Random(5);
        double sigma = Math.Sqrt(1 / (2 * Math.Pow(10, 1 / 10.0)));
        int ok = 0;
        for (int t = 0; t < 10; t++)
        {
            var soft = ch.Select(b => (float)((b == 1 ? 1 : -1) + sigma * Gauss(rnd))).ToArray();
            if (Ao40Fec.Decode(soft) is { } r && r.Data.SequenceEqual(d)) ok++;
        }
        log.WriteLine($"{ok}/10");
        Assert.True(ok >= 9);
    }

    /// <summary>Inviluppo DBPSK continuo: 1 s di bit casuali per l'aggancio, poi <paramref name="frames"/> trame.</summary>
    internal static (float[] Env, List<byte[]> Data) Funcube(double fs, int frames, int seed)
    {
        var rnd = new Random(seed);
        var bits = new List<byte>();
        for (int i = 0; i < 1200; i++) bits.Add((byte)rnd.Next(2));
        var data = new List<byte[]>();
        for (int f = 0; f < frames; f++)
        {
            var d = Payload(seed * 100 + f);
            data.Add(d);
            bits.AddRange(Ao40Fec.Encode(d));
        }
        for (int i = 0; i < 600; i++) bits.Add((byte)rnd.Next(2));
        return (new BpskModulator(fs).Baseband(BpskModulator.Differential(bits)), data);
    }

    [Theory]
    [InlineData(48000.0, 1500.0)]
    [InlineData(48000.0, 2100.0)]
    [InlineData(44100.0, 1200.0)]
    public void Funcube_Audio_Clean(double fs, double fc)
    {
        var (env, data) = Funcube(fs, 3, 1);
        var got = BpskTests.DecodeAudio(fs, BpskTests.Audio(fs, env, fc, 30, 4));
        Assert.Equal(data.Count, got.Count);
        for (int i = 0; i < data.Count; i++)
        {
            Assert.Equal(data[i], got[i].Bytes);
            Assert.StartsWith("[FUNcube-1 · WO2 · RS 0 corr.] ", got[i].Text);
        }
    }

    [Fact]
    public void Funcube_Noisy()
    {
        // 4 dB di Es/N0 per simbolo di canale (circa 7 dB per bit d'informazione): l'AX.25 qui non passerebbe
        var (env, data) = Funcube(48000, 6, 2);
        var got = BpskTests.DecodeAudio(48000, BpskTests.Audio(48000, env, 1500, 4, 6));
        log.WriteLine($"{got.Count}/6 " + string.Join(" ", got.Select(g => g.Text[..40])));
        Assert.True(got.Count >= 5, $"{got.Count} di 6");
    }

    [Fact]
    public void Funcube_Sensitivity()
    {
        foreach (double es in new[] { 0.0, 1, 2, 3, 4, 5 })
        {
            int ok = 0;
            for (int s = 0; s < 4; s++)
            {
                var (env, _) = Funcube(48000, 5, 10 + s);
                ok += BpskTests.DecodeAudio(48000, BpskTests.Audio(48000, env, 1500 + 41 * s, es, 50 + s)).Count;
            }
            log.WriteLine($"Es/N0 {es,3:0} dB: {ok}/20");
        }
    }

    [Fact]
    public void Funcube_NoiseOnly_NoFrames()
    {
        var rnd = new Random(9);
        var y = new float[48000 * 30];
        for (int i = 0; i < y.Length; i++) y[i] = (float)(0.3 * Gauss(rnd));
        var dec = new Bpsk1200Decoder(48000);
        Assert.Empty(BpskTests.DecodeAudio(48000, y, dec));
        Assert.Equal(0, dec.Stats.BadFrames);
    }

    internal static double Gauss(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

    [Fact]
    public void FuncubeTelemetry_FieldsAreWhereTheSpecificationPutsThem()
    {
        // campi scritti a mano nelle posizioni della specifica «as flown» (bit contati dopo il byte di intestazione)
        var d = new byte[256];
        void Put(int bit, int bits, int v)
        {
            for (int k = 0; k < bits; k++)
                if ((v >> (bits - 1 - k) & 1) != 0) d[1 + (bit + k) / 8] |= (byte)(0x80 >> (bit + k) % 8);
        }
        d[0] = 0x8D;                                    // modello di volo, tipo 13 = FM1
        Put(48, 16, 321); Put(64, 16, 8123); Put(80, 16, 210); Put(152, 8, 0xF9);
        Put(222, 10, 700); Put(262, 10, 826); Put(308, 8, 212); Put(340, 8, 14); Put(348, 8, 205); Put(356, 8, 176);
        Put(392, 24, 731455); Put(429, 1, 1); Put(430, 1, 1); Put(435, 1, 1);
        System.Text.Encoding.ASCII.GetBytes("CIAO DA AO-73").CopyTo(d, 56);
        var t = FuncubeTlm.Parse(d)!;
        Assert.Equal("FUNcube-1", t.Satellite);
        Assert.Equal("FM1", t.FrameType);
        Assert.Equal("CIAO DA AO-73", t.Message);
        Assert.Equal(8.123, t.BatteryV, 3);
        Assert.Equal(321, t.SolarMa);
        Assert.Equal(210, t.SystemMa);
        Assert.Equal(-7, t.Celsius("tbat"));
        Assert.Equal(13.13, t.PanelC("txp"), 2);
        Assert.Equal(11.99, t.RfC, 2);
        Assert.Equal(20, t.PaC, 6);
        Assert.InRange(t.ForwardMw, 280, 300);
        Assert.Equal(731455, t.Raw("seq"));
        Assert.True(t.Flag("okeps") && t.Flag("okpa") && t.Flag("eclipse") && !t.Flag("safe") && !t.Flag("okrf"));
        Assert.Contains("8,12 V −7 °C", t.Summary());
        Assert.Contains("eclisse", t.Summary());
        Assert.DoesNotContain("SAFE", t.Summary());
        // altri satelliti della famiglia: altri campi, resta l'esadecimale
        d[0] = 0xC0;
        Assert.Null(FuncubeTlm.Parse(d));
        Assert.StartsWith("[FUNcube AO-40 FEC · 256 byte · RS 2 corr.] C0 ", Bpsk1200Decoder.FuncubeText(d, 2));
    }

    [Fact]
    public void FuncubeTelemetry_BuildAndParseAgree()
    {
        var v = new Dictionary<string, int> { ["pv1"] = 4820, ["tbat"] = 9, ["tym"] = 790, ["v5"] = 836, ["seq"] = 16777215, ["wait"] = 1 };
        var t = FuncubeTlm.Parse(FuncubeTlm.Build(20, v))!;
        Assert.Equal("HR3", t.FrameType);
        foreach (var (k, x) in v) Assert.Equal(x, t.Raw(k));
        Assert.Equal(0, t.Raw("swabf"));
        Assert.Equal("", t.Message);
    }
}
