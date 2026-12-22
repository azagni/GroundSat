// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Decoders;
using GroundSat.Core.Sdr;
using Xunit;
using Xunit.Abstractions;

namespace GroundSat.Core.Tests;

public class CwTests(ITestOutputHelper log)
{
    private const string Beacon = "CQ CQ DE IO26 IO26 TLM 1234 5678 9012 + K";

    private static double Gauss(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

    /// <summary>Audio: nota a <paramref name="fc"/> Hz manipolata, rumore bianco; SNR del tono acceso in 500 Hz.</summary>
    internal static float[] Audio(string text, double wpm, double fc, double snrDb500, int seed, double fs = 48000, double jitter = 0, double driftHzS = 0)
    {
        var env = Morse.Keying(text, wpm, fs, 1.5, 4, jitter, seed);
        var rnd = new Random(seed);
        double a = 0.3, ph = 0;
        double sigma = Math.Sqrt(a * a / 2 / Math.Pow(10, snrDb500 / 10) / 500 * fs / 2);
        var y = new float[env.Length];
        for (int k = 0; k < y.Length; k++)
        {
            ph += 2 * Math.PI * (fc + driftHzS * k / fs) / fs;
            y[k] = (float)(a * env[k] * Math.Cos(ph) + sigma * Gauss(rnd));
        }
        return y;
    }

    internal static (List<DecodedFrame> Got, CwDecoder Dec) Decode(float[] y, double fs = 48000)
    {
        var dec = new CwDecoder(fs);
        var got = new List<DecodedFrame>();
        dec.Frame += got.Add;
        for (int i = 0; i < y.Length; i += 960) dec.Process(y.AsSpan(i, Math.Min(960, y.Length - i)));
        return (got, dec);
    }

    private static string Text(List<DecodedFrame> got) =>
        string.Join(" ", got.Select(g => g.Text[(g.Text.IndexOf(']') + 2)..]));

    [Fact]
    public void Pending_ShowsLettersWhileArriving()
    {
        var y = Audio(Beacon, 20, 700, 30, 1);
        var dec = new CwDecoder(48000);
        var got = new List<DecodedFrame>();
        dec.Frame += got.Add;
        var seen = new List<string>();
        for (int i = 0; i < y.Length; i += 960)
        {
            dec.Process(y.AsSpan(i, Math.Min(960, y.Length - i)));
            if (seen.Count == 0 || seen[^1] != dec.Pending) seen.Add(dec.Pending);
        }
        Assert.Contains(seen, t => t.StartsWith("CQ CQ DE IO") && t.Length < Beacon.Length);
        Assert.Contains(seen, t => t.Contains('·') || t.Contains('−'));           // lettera a metà
        Assert.Equal("", dec.Pending);                                              // riga chiusa
        Assert.Single(got);
    }

    /// <summary>Portante che sfarfalla (QSB rapido, impulsi di 10–40 ms): non è CW, niente testo.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Chatter_Nothing(int seed)
    {
        const int fs = 48000;
        var rnd = new Random(seed);
        var env = new float[fs * 40];
        int k = 0;
        bool on = false;
        while (k < env.Length)
        {
            int burst = k + (int)(fs * (2 + 4 * rnd.NextDouble()));
            while (k < burst && k < env.Length)
            {
                int len = (int)(fs * (0.010 + 0.030 * rnd.NextDouble()));
                for (int i = 0; i < len && k < env.Length; i++, k++) env[k] = on ? 1 : 0;
                on = !on;
            }
            k += 2 * fs;                                                   // 2 s di silenzio: la riga si chiude
        }
        var y = new float[env.Length];
        for (int i = 0; i < y.Length; i++)
            y[i] = (float)(0.3 * env[i] * Math.Sin(2 * Math.PI * 700 * i / fs) + 0.003 * Gauss(rnd));
        var (got, _) = Decode(y);
        foreach (var f in got) log.WriteLine(f.Text);
        Assert.Empty(got);
    }

    [Fact]
    public void Morse_Table()
    {
        Assert.Equal("-.-.", Morse.Encode('c'));
        Assert.Equal("K", Morse.Decode("-.-"));
        Assert.Equal("+", Morse.Decode(".-.-."));          // AR
        Assert.Equal("<SK>", Morse.Decode("...-.-"));
        Assert.Equal("*", Morse.Decode(".-.-.-.-"));
    }

    [Theory]
    [InlineData(12.0, 700.0)]
    [InlineData(20.0, 600.0)]
    [InlineData(20.0, 1250.0)]
    [InlineData(28.0, 800.0)]
    [InlineData(40.0, 900.0)]
    public void Audio_Clean(double wpm, double fc)
    {
        var (got, dec) = Decode(Audio(Beacon, wpm, fc, 30, 1));
        log.WriteLine($"{Text(got)} | {dec.Wpm:0.0} wpm, nota {dec.ToneHz:0} Hz");
        Assert.Equal(Beacon, Text(got));
        Assert.InRange(dec.Wpm, wpm * 0.95, wpm * 1.05);
        Assert.InRange(dec.ToneHz, fc - 3, fc + 3);
    }

    [Fact]
    public void Audio_Fist_Jitter()
    {
        // tempi irregolari del ±20 %, come un tasto a mano
        var (got, _) = Decode(Audio(Beacon, 18, 750, 25, 2, jitter: 0.2));
        log.WriteLine(Text(got));
        Assert.Equal(Beacon, Text(got));
    }

    [Fact]
    public void Audio_Drift_Follows()
    {
        // 15 Hz/s di Doppler residuo: in 25 s la nota si sposta di quasi 400 Hz
        var (got, dec) = Decode(Audio(Beacon + " " + Beacon, 20, 600, 25, 3, driftHzS: 15));
        log.WriteLine($"{Text(got)} | nota finale {dec.ToneHz:0} Hz");
        Assert.Equal((Beacon + " " + Beacon), Text(got));
    }

    [Fact]
    public void Audio_Noisy()
    {
        // 6 dB di SNR in 500 Hz (circa 14 dB nel filtro di 80 Hz): al massimo pochi caratteri sbagliati
        var (got, _) = Decode(Audio(Beacon, 20, 700, 6, 4));
        string t = Text(got), want = Beacon;
        int dist = Levenshtein(t, want);
        log.WriteLine($"{t} | distanza {dist}");
        Assert.True(dist <= 3, $"«{t}» (distanza {dist})");
    }

    [Fact]
    public void NoiseOnly_Nothing()
    {
        var rnd = new Random(8);
        var y = new float[48000 * 30];
        for (int i = 0; i < y.Length; i++) y[i] = (float)(0.2 * Gauss(rnd));
        var (got, dec) = Decode(y);
        Assert.Empty(got);
        Assert.False(dec.Stats.Locked);
    }

    [Fact]
    public void Iq_OffsetCarrier()
    {
        double fs = 48076.923;
        var env = Morse.Keying(Beacon, 22, fs, 1.5, 4);
        var rnd = new Random(5);
        var iq = new float[2 * env.Length];
        double ph = 0, df = -430;
        for (int k = 0; k < env.Length; k++)
        {
            ph += 2 * Math.PI * df / fs;
            iq[2 * k] = (float)(0.1 * env[k] * Math.Cos(ph) + 0.01 * Gauss(rnd));
            iq[2 * k + 1] = (float)(0.1 * env[k] * Math.Sin(ph) + 0.01 * Gauss(rnd));
        }
        var dec = new CwDecoder(fs);
        var got = new List<DecodedFrame>();
        dec.Frame += got.Add;
        for (int i = 0; i < iq.Length; i += 1920) dec.ProcessIq(iq.AsSpan(i, Math.Min(1920, iq.Length - i)));
        Assert.Equal(Beacon, Text(got));
        Assert.InRange(dec.ToneHz, df - 3, df + 3);
    }

    /// <summary>
    /// SDR in USB o LSB: il cursore è sulla portante soppressa e il beacon si sente come nota nella banda passante.
    /// Si deve leggere in tutta la banda udibile, e anche con il cursore messo sopra la traccia (0 Hz).
    /// </summary>
    [Theory]
    [InlineData(DemodMode.Usb, 0)]
    [InlineData(DemodMode.Usb, 600)]
    [InlineData(DemodMode.Usb, 1000)]
    [InlineData(DemodMode.Usb, 1500)]
    [InlineData(DemodMode.Usb, 2500)]
    [InlineData(DemodMode.Lsb, -1000)]
    [InlineData(DemodMode.Lsb, -2500)]
    [InlineData(DemodMode.Cw, -700)]
    [InlineData(DemodMode.Cw, 700)]
    public void Iq_SidebandTone(DemodMode mode, double df)
    {
        double fs = 48076.923;
        var env = Morse.Keying(Beacon, 20, fs, 1.5, 4);
        var rnd = new Random(9);
        var iq = new float[2 * env.Length];
        double ph = 0;
        // SNR del tono acceso 10 dB in 500 Hz
        double sigma = Math.Sqrt(0.01 / 10 / 500 * fs / 2);
        for (int k = 0; k < env.Length; k++)
        {
            ph += 2 * Math.PI * df / fs;
            iq[2 * k] = (float)(0.1 * env[k] * Math.Cos(ph) + sigma * Gauss(rnd));
            iq[2 * k + 1] = (float)(0.1 * env[k] * Math.Sin(ph) + sigma * Gauss(rnd));
        }
        var dec = new CwDecoder(fs);
        dec.SetIqMode(mode);
        var got = new List<DecodedFrame>();
        dec.Frame += got.Add;
        for (int i = 0; i < iq.Length; i += 1920) dec.ProcessIq(iq.AsSpan(i, Math.Min(1920, iq.Length - i)));
        // a 10 dB la prima lettera può sbagliare (pochi casi su 100, in qualunque punto della banda)
        Assert.InRange(Levenshtein(Text(got), Beacon), 0, 1);
        Assert.InRange(dec.LastToneHz, df - 3, df + 3);
        double heard = mode == DemodMode.Cw ? df + Demodulator.CwPitchHz : Math.Abs(df);     // come il demodulatore
        Assert.InRange(dec.HeardHz(dec.LastToneHz), heard - 3, heard + 3);
    }

    /// <summary>Pannello: la cascata e l'onda quadra sono in fase, e la riga più forte sta alla frequenza della nota.</summary>
    [Fact]
    public void Monitor_AlignedWithScope()
    {
        var (_, dec) = Decode(Audio(Beacon, 12, 700, 25, 3)[..(48000 * 9)]);
        var (cols, scope) = dec.Monitor(250);
        var (lo, hi) = dec.SearchRange;
        Assert.Equal((400, 1400), (lo, hi));
        Assert.Equal(250 * CwDecoder.ScopePerColumn, scope.Length);
        int agree = 0, on = 0;
        for (int i = 0; i < cols.Length; i++)
        {
            var c = cols[i]!;
            int peak = Array.IndexOf(c, c.Max());
            bool tone = c[peak] > 18, key = scope[i * CwDecoder.ScopePerColumn + CwDecoder.ScopePerColumn - 1] > 0;
            if (tone == key) agree++;
            if (!key) continue;
            on++;
            Assert.InRange(lo + (hi - lo) * peak / (c.Length - 1), 680, 720);
        }
        Assert.InRange(on, 60, 190);
        Assert.True(agree > 220, $"concordi {agree} su 250");
    }

    [Fact(Skip = "misura: si lancia a mano")]
    public void Sensitivity_Table()
    {
        string want = Beacon;
        foreach (double snr in new[] { -2.0, 0, 2, 4, 6, 8 })
        {
            int err = 0, chars = 0;
            for (int s = 0; s < 5; s++)
            {
                var (got, _) = Decode(Audio(Beacon, 20, 650 + 23 * s, snr, 20 + s));
                err += Levenshtein(Text(got), want);
                chars += want.Length;
            }
            log.WriteLine($"SNR {snr,3:0} dB in 500 Hz: errori {100.0 * err / chars:0.0} %");
        }
    }

    [Fact]
    public void Catalog_Cw()
    {
        Assert.Equal(DecoderCatalog.Cw, DecoderCatalog.ForMode("CW", 20).Name);
        Assert.IsAssignableFrom<IIqDecoder>(DecoderCatalog.Create(DecoderCatalog.Cw, 48000));
    }

    private static int Levenshtein(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}
