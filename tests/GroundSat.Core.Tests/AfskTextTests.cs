// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Decoders;
using Xunit;

namespace GroundSat.Core.Tests;

public class AfskTextTests
{
    private static readonly string[] Lines =
    [
        "UOSAT-2           8701231120345", "00519D01413702676503661604046605034", "10464011298312000513056114045915052",
        "* BULLETIN - 42 *  This is plain ASCII text, no protocol.", "20519D21413722676523661624046625034", "73 de I2KBD",
    ];
    // la prima riga serve solo a tarare i livelli dei due toni: partendo dal silenzio può perdere una lettera
    private static string Text => string.Concat(Lines.Prepend("RIGA DI AVVIO").Select(l => l + "\r\n"));

    private static List<string> Decode(float[] audio, double fs)
    {
        var d = new AfskTextDecoder(fs);
        var got = new List<string>();
        d.Frame += f => got.Add(f.Text);
        for (int i = 0; i < audio.Length; i += 960) d.Process(audio.AsSpan(i, Math.Min(960, audio.Length - i)));
        d.Process(new float[(int)fs / 2]);
        return got;
    }

    private static float[] Noise(int n, double rms, int seed)
    {
        var r = new Random(seed);
        var y = new float[n];
        for (int i = 0; i < n; i++) y[i] = (float)(rms * Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble()));
        return y;
    }

    [Theory]
    [InlineData(48000, false, 2)]
    [InlineData(48000, true, 2)]
    [InlineData(48077, false, 2)]
    [InlineData(48000, false, 1)]
    [InlineData(44100, true, 1)]
    public void Clean_text_comes_back_whole(double fs, bool highIsOne, int stop)
    {
        var got = Decode(AfskTextModulator.Modulate(Text, fs, highIsOne, stop), fs);
        Assert.True(got.Skip(1).SequenceEqual(Lines), string.Join("|", got));
    }

    [Fact]
    public void A_clock_two_per_mille_off_is_followed()
    {
        var got = Decode(AfskTextModulator.Modulate(Text, 48096), 48000);
        Assert.True(got.Skip(1).SequenceEqual(Lines), string.Join("|", got));
    }

    [Fact]
    public void Packet_tones_work_too()
    {
        var got = Decode(AfskTextModulator.Modulate(Text, 48000, highHz: 2200), 48000);
        Assert.True(got.Skip(1).SequenceEqual(Lines), string.Join("|", got));
    }

    [Fact]
    public void De_emphasis_does_not_matter()
    {
        var y = AfskTextModulator.Modulate(Text, 48000);
        float s = 0;
        for (int i = 0; i < y.Length; i++) y[i] = s += 0.07f * (y[i] - s);      // circa −5 dB a 2400 rispetto a 1200 Hz
        var got = Decode(y, 48000);
        Assert.True(got.Skip(1).SequenceEqual(Lines), string.Join("|", got));
    }

    [Fact]
    public void Noisy_text_is_mostly_right()
    {
        string many = string.Concat(Enumerable.Repeat(Text, 6));
        var y = AfskTextModulator.Modulate(many, 48000);
        // tono da 0,35 V efficaci, rumore bianco fino a 24 kHz: 13 dB in 3 kHz
        var n = Noise(y.Length, 0.354 * Math.Pow(10, -13 / 20.0) * Math.Sqrt(24000 / 3000.0), 7);
        for (int i = 0; i < y.Length; i++) y[i] += n[i];
        var got = Decode(y, 48000);
        int right = got.Count(Lines.Contains);
        Assert.True(right >= 30, $"{right} righe giuste su 36");
    }

    [Fact]
    public void Noise_alone_gives_no_text()
    {
        var got = Decode(Noise(48000 * 120, 0.3, 11), 48000);
        Assert.True(got.Count == 0, string.Join("|", got));
    }

    [Fact]
    public void Packet_radio_gives_no_text()
    {
        var mod = new Afsk1200Modulator(48000);
        var y = new List<float>();
        for (int i = 0; i < 20; i++)
            y.AddRange(mod.Modulate(HdlcEncoder.Tones(Ax25.BuildUi("I2KBD", "CQ", [], $">Pacchetto di prova numero {i} con un po' di testo"), 48, 4)));
        var got = Decode(y.ToArray(), 48000);
        Assert.True(got.Count == 0, string.Join("|", got));
    }

    [Fact]
    public void Uo11_gets_this_decoder_by_itself()
    {
        Assert.True(DecoderCatalog.ForMode("AFSK", 1200, 14781).Name == DecoderCatalog.AfskText);
        Assert.True(DecoderCatalog.ForMode("AFSK", 1200, 25544).Name == DecoderCatalog.Ax25Afsk1200);
        Assert.True(DecodeLog.FileName(DecoderCatalog.AfskText, "x") == "AFSK-Text.txt");
    }
}
