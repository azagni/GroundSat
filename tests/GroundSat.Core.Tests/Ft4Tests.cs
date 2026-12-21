// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Decoders;
using GroundSat.Core.Sdr;
using Xunit;
using Xunit.Abstractions;

namespace GroundSat.Core.Tests;

public class Ft4Tests(ITestOutputHelper log)
{
    private static double Gauss(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
    private static byte[] Bits(string s) => s.Select(c => (byte)(c - '0')).ToArray();
    private static string Str(byte[] b) => string.Concat(b);

    /// <summary>Bit di messaggio, CRC e parità dati da ft8code di WSJT-X (indipendente da questo programma).</summary>
    [Theory]
    [InlineData("CQ I2KBD JN45", "00000000000000000000000000100000010010110010001011101011100100010010001001001", "00110000011110", "10010011111100100001100000111111010110110100101011011110000101010100010111111011110")]
    [InlineData("IZ2AMW I2KBD R-07", "10001100111110001010011111110000010010110010001011101011101111111010101100001", "11111101001011", "10010000101010011001100010010011100010001110100111100100100011100100101000101011010")]
    [InlineData("CQ DX I2KBD JN45", "00000000000000000100011011110000010010110010001011101011100100010010001001001", "11111110010101", "11100110110111101011111110001101010011100011110111101011100100110110100100001111001")]
    [InlineData("CQ TEST K1ABC FN42", "00000000011000010101111110010000010011011110111100011010100010100001100110001", "10000010100110", "01011100000001100101000101001001111111001110000001101100011011010001000010100010110")]
    [InlineData("PA3XYZ/P GM4ABC/P R JO22", "10110111100111011111000000101011111010000110110010101001011100010011010110010", "10011010001110", "11010001000011001000011111111110101111011001100110011101001010010110001111111101101")]
    [InlineData("<PJ4/K1ABC> I2KBD RR73", "00000011010100101011000010100000010010110010001011101011100111111001110101001", "00111001101111", "10010000001011011001000110001101100110110011111000111100110110101010011001110101111")]
    [InlineData("GROUNDSAT 73", "00000001011000000000110100011000011011010011100000100000011001111010100000000", "10110010001110", "11001101100000110001110001011101010001000100000110101010001101010001111101101001100")]
    [InlineData("K1ABC W9XYZ 73", "00001001101111011110001101010000011000010100100111011100000111111010010100001", "10101111000011", "11101000111110001001010010101001100010010001011101000110110111001100101011101011111")]
    [InlineData("K1ABC W9XYZ RRR", "00001001101111011110001101010000011000010100100111011100000111111010010010001", "01011111000000", "11101110111101001011010000010010010101000001110111100010100000010001010010011100101")]
    [InlineData("K1ABC W9XYZ", "00001001101111011110001101010000011000010100100111011100000111111010010001001", "11101001101010", "01100111100000011111100111101001001101111100101100010001100110011110011100001011010")]
    public void Codec_MatchesWsjtx(string text, string bits, string crc, string parity)
    {
        var b = FtxMessage.Encode(text)!;
        Assert.Equal(bits, Str(b));
        Assert.Equal(bits + crc + parity, Str(Ft4Codec.Codeword(b)));
        var m = new FtxMessage();
        m.Remember("PJ4/K1ABC");
        Assert.Equal(text, m.Unpack(b));
    }

    /// <summary>Messaggi solo da leggere (bit di ft8code): nominativo speciale, telemetria, contest RTTY.</summary>
    [Theory]
    [InlineData("CQ PJ4/K1ABC", "01010110101100000000000110100011101000110001000111001010101000000000010001100")]
    [InlineData("PJ4/K1ABC <I2KBD> RR73", "11111110010100000000000110100011101000110001000111001010101000000000011100100")]
    [InlineData("123456789ABCDEF01", "00000010010001101000101011001111000100110101011110011011110111100000001101000")]
    [InlineData("K1ABC W9XYZ R 579 MA", "00000100110111101111000110101000011000010100100111011100011011111101010101011")]
    [InlineData("K1ABC W9XYZ 559 0013", "00000100110111101111000110101000011000010100100111011100000110000000001101011")]
    public void Message_Reads(string text, string bits)
    {
        var m = new FtxMessage();
        m.Remember("I2KBD");
        Assert.Equal(text, m.Unpack(Bits(bits)));
    }

    /// <summary>Audio di un periodo di 7,5 s con più segnali; SNR in 2500 Hz.</summary>
    internal static float[] Slot((string Text, double Hz, double Snr, double Dt)[] sig, int seed, double fs = 48000, double sigma = 0.05, double drift = 0)
    {
        var y = new float[(int)(7.5 * fs)];
        var r = new Random(seed);
        for (int i = 0; i < y.Length; i++) y[i] = (float)(sigma * Gauss(r));
        foreach (var (text, hz, snr, dt) in sig)
        {
            // rumore reale di densità sigma²/(fs/2): in 2500 Hz ce n'è sigma²·5000/fs
            double a = Math.Sqrt(2 * sigma * sigma * 5000 / fs * Math.Pow(10, snr / 10));
            var (ph, am) = Ft4Codec.Waveform(Ft4Codec.Tones(FtxMessage.Encode(text)!), hz, fs);
            int o = (int)((0.5 + dt) * fs);
            double p0 = r.NextDouble() * 6;
            for (int i = 0; i < ph.Length; i++)
                if (o + i >= 0 && o + i < y.Length)
                {
                    double t = i / fs;
                    y[o + i] += (float)(a * am[i] * Math.Cos(ph[i] + p0 + Math.PI * drift * t * t));
                }
        }
        return y;
    }

    internal static List<DecodedFrame> Run(Ft4Decoder dec, float[] y, bool iq = false)
    {
        var got = new List<DecodedFrame>();
        long n = 0;
        var t0 = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
        dec.Clock = () => t0.AddSeconds(n / dec.SampleRate);
        dec.Synchronous = true;
        dec.Frame += got.Add;
        int w = iq ? 2 : 1, block = 960 * w;
        for (int i = 0; i < y.Length; i += block)
        {
            var b = y.AsSpan(i, Math.Min(block, y.Length - i));
            n += b.Length / w;
            if (iq) dec.ProcessIq(b); else dec.Process(b);
        }
        return got;
    }

    [Fact]
    public void Audio_SeveralSignals_TimeFrequencySnr()
    {
        var sig = new[] { ("CQ I2KBD JN45", 600.0, 0.0, 0.0), ("IZ2AMW I2KBD R-07", 1200, -8, 0.4), ("GROUNDSAT 73", 1803, -12, -0.5), ("K1ABC W9XYZ RRR", 2700, 10, 0.8) };
        var got = Run(new Ft4Decoder(48000), Slot(sig, 1));
        foreach (var g in got) log.WriteLine($"{g.SnrDb:0.0} {g.Dt:0.00} {g.FreqHz:0.0} {g.Text}");
        Assert.Equal(4, got.Count);
        foreach (var (text, hz, snr, dt) in sig)
        {
            var g = Assert.Single(got, f => f.Text == text);
            Assert.InRange(g.FreqHz, hz - 2, hz + 2);
            Assert.InRange(g.Dt, dt - 0.03, dt + 0.03);
            Assert.InRange(g.SnrDb, snr - 1.5, snr + 1.5);
            Assert.Equal(new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc), g.Utc);
        }
    }

    /// <summary>Un segnale 15 dB sotto e sulla stessa frequenza esce solo dopo aver sottratto quello forte.</summary>
    [Fact]
    public void Overlapping_Subtraction()
    {
        var got = Run(new Ft4Decoder(48000), Slot([("CQ I2KBD JN45", 1000, 10, 0), ("CQ IZ2AMW JN45", 1025, -5, 0.2)], 3));
        Assert.Equal(["CQ I2KBD JN45", "CQ IZ2AMW JN45"], got.Select(g => g.Text).Order());
    }

    [Theory]
    [InlineData(DemodMode.Usb)]
    [InlineData(DemodMode.Lsb)]
    public void Iq_Sideband(DemodMode mode)
    {
        const double fs = 48076.923;
        var (ph, am) = Ft4Codec.Waveform(Ft4Codec.Tones(FtxMessage.Encode("CQ I2KBD JN45")!), 1700, fs);
        var iq = new float[2 * (int)(7.5 * fs)];
        var r = new Random(2);
        for (int i = 0; i < iq.Length; i++) iq[i] = (float)(0.03 * Gauss(r));
        int o = (int)(0.5 * fs), s = mode == DemodMode.Lsb ? -1 : 1;
        for (int i = 0; i < ph.Length; i++)
        {
            iq[2 * (o + i)] += (float)(0.02 * am[i] * Math.Cos(ph[i]));
            iq[2 * (o + i) + 1] += (float)(s * 0.02 * am[i] * Math.Sin(ph[i]));
        }
        var dec = new Ft4Decoder(fs);
        dec.SetIqMode(mode);
        var g = Assert.Single(Run(dec, iq, iq: true));
        Assert.Equal("CQ I2KBD JN45", g.Text);
        Assert.InRange(g.FreqHz, 1698, 1702);
    }

    /// <summary>
    /// Sensibilità: a −16 dB devono uscire quasi tutti (jt9 di WSJT-X: 36 su 36, questo decoder 35). A 12 kHz il
    /// ricampionatore ha passo frazionario: un errore nelle sue fasi costava 1,5 dB.
    /// </summary>
    [Fact]
    public void Weak_Minus16dB()
    {
        int ok = 0;
        for (int s = 0; s < 3; s++)
        {
            var sig = Enumerable.Range(0, 6).Select(k => ($"W1XYZ {(char)('A' + k)}A{s}ABC JN{k}{s}", 420 + 450.0 * k, -16.0, 0.1 * (k - 2))).ToArray();
            var got = Run(new Ft4Decoder(12000), Slot(sig, 200 + s, fs: 12000));
            ok += sig.Count(x => got.Any(g => g.Text == x.Item1));
        }
        log.WriteLine($"{ok} su 18");
        Assert.InRange(ok, 15, 18);
    }

    [Fact]
    public void NoiseOnly_Nothing()
    {
        for (int s = 0; s < 6; s++) Assert.Empty(Run(new Ft4Decoder(48000), Slot([], 50 + s)));
    }

    [Fact]
    public void Doppler_Residual()
    {
        var g = Assert.Single(Run(new Ft4Decoder(48000), Slot([("CQ I2KBD JN45", 1500, -5, 0)], 4, drift: 1.5)));
        Assert.Equal("CQ I2KBD JN45", g.Text);
    }

    [Fact]
    public void Row_ShowsTone()
    {
        var dec = new Ft4Decoder(48000);
        float[]? row = null;
        dec.Row += r => row = r;
        var y = new float[48000];
        for (int i = 0; i < y.Length; i++) y[i] = (float)(0.1 * Math.Cos(2 * Math.PI * 750 * i / 48000.0));
        Run(dec, y);
        Assert.NotNull(row);
        Assert.InRange(Array.IndexOf(row, row.Max()) * Ft4Decoder.WaterfallHz / row.Length, 745, 755);
    }

    [Fact]
    public void Catalog_Ft4()
    {
        Assert.Contains(DecoderCatalog.Ft4, DecoderCatalog.Available);
        Assert.IsType<Ft4Decoder>(DecoderCatalog.Create(DecoderCatalog.Ft4, 48000));
        Assert.Equal(DecoderCatalog.Ft4, DecoderCatalog.ForMode("FT4", null).Name);
    }
}
