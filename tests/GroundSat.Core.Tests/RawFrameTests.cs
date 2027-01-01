// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text;
using GroundSat.Core.Decoders;
using Xunit;

namespace GroundSat.Core.Tests;

public class RawFrameTests
{
    private static byte[] Frame(byte[] data)
    {
        ushort fcs = Ax25.Fcs(data);
        return [.. data, (byte)(fcs & 0xFF), (byte)(fcs >> 8)];
    }

    private static List<DecodedFrame> Decode(string name, params byte[][] frames)
    {
        var y = new List<float>();
        foreach (var f in frames)
        {
            var tones = HdlcEncoder.Tones(f, 64, 4);
            y.AddRange(name.Contains("9600") ? new G3ruhModulator(48000).Modulate(tones) : new Afsk1200Modulator(48000).Modulate(tones));
            y.AddRange(new float[4800]);
        }
        var d = DecoderCatalog.Create(name, 48000)!;
        var got = new List<DecodedFrame>();
        d.Frame += got.Add;
        d.Process(y.ToArray());
        return got;
    }

    [Theory]
    [InlineData("KISS AFSK 1200")]
    [InlineData("KISS G3RUH 9600")]
    public void Any_content_comes_out_as_it_is(string name)
    {
        byte[] small = [1, 2, 3, 4], bin = [0xC0, 0x00, 0xFF, 0x7E, 0xDB, 0x10, 0x80, 0x41, 0x42, 0x99];
        var big = new byte[1000];
        new Random(5).NextBytes(big);
        byte[] text = Encoding.ASCII.GetBytes("BATTERIA 8.1V TEMP 12C");
        var got = Decode(name, Frame(bin), Frame(small), Frame(big), Frame(text));
        Assert.True(got.Count == 4, $"{got.Count} trame");
        Assert.True(got[0].Bytes.AsSpan(0, bin.Length).SequenceEqual(bin));
        Assert.True(got[0].Text == "C0 00 FF 7E DB 10 80 41 42 99 │ ...~...AB.", got[0].Text);
        Assert.True(got[1].Bytes.Length == 6);
        Assert.True(got[2].Bytes.AsSpan(0, 1000).SequenceEqual(big));
        Assert.True(got[3].Text == "BATTERIA 8.1V TEMP 12C");
    }

    [Fact]
    public void The_ax25_decoder_still_wants_ax25_lengths()
    {
        Assert.True(Decode(DecoderCatalog.Ax25Afsk1200, Frame([1, 2, 3, 4]), Frame(new byte[1000])).Count == 0);
        Assert.True(DecodeLog.FileName(DecoderCatalog.KissG3ruh9600, "x") == "KISS.txt");
    }

    [Theory]
    [InlineData("KISS AFSK 1200")]
    [InlineData("KISS G3RUH 9600")]
    public void Noise_gives_no_frames(string name)
    {
        var r = new Random(9);
        var y = new float[48000 * 60];
        for (int i = 0; i < y.Length; i++) y[i] = (float)(0.3 * Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble()));
        var d = DecoderCatalog.Create(name, 48000)!;
        int n = 0;
        d.Frame += _ => n++;
        d.Process(y);
        Assert.True(n == 0, $"{n} trame dal rumore");
    }
}
