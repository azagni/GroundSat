// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics;
using GroundSat.Core.Sdr;
using GroundSat.Core.Tracking;
using Xunit;
using Xunit.Abstractions;

namespace GroundSat.Core.Tests;

public class ListenTurnsTests(ITestOutputHelper log)
{
    private const double Fs = 2_500_000;
    private static readonly DateTime T0 = new(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc);

    private static AutoPass P(string name, double mhz, double aos, double los, double el = 40, double? tca = null) =>
        new(new SatPass(null!, T0.AddMinutes(aos), 0, T0.AddMinutes(tca ?? (aos + los) / 2), el, 0, T0.AddMinutes(los), 0),
            new Transmitter { Uuid = name, DownlinkLow = (long)Math.Round(mhz * 1e6) });

    private static string Names(IEnumerable<AutoPass>? l) => string.Join(",", (l ?? []).Select(p => p.Tx.Uuid));
    private static string Groups(params AutoPass[] l) => string.Join(" ", ListenWindow.Groups(l, Fs).Select(Names));

    [Fact]
    public void Window_KeepsEverySignalInTheFlatBand_AwayFromTheCentre()
    {
        foreach (double[] hz in new double[][] { [435.2e6], [435.2e6, 436.0e6], [145.8e6, 145.825e6, 145.99e6], [435.0e6, 435.6e6, 436.15e6] })
        {
            long c = Assert.NotNull(ListenWindow.Centre(hz, Fs));
            foreach (double f in hz) Assert.InRange(Math.Abs(f - c), 50e3, 0.27 * Fs - 30e3);
        }
        Assert.Null(ListenWindow.Centre([435.2e6, 437.8e6], Fs));
        Assert.NotNull(ListenWindow.Centre([435.2e6, 437.8e6], 10e6));
    }

    [Fact]
    public void Groups_ByFrequency()
    {
        Assert.Equal("v,w a,b c", Groups(P("a", 435.2, 0, 9), P("c", 437.8, 0, 9), P("b", 436.0, 0, 9), P("v", 145.8, 0, 9), P("w", 145.99, 0, 9)));
        Assert.Equal(2, ListenWindow.Groups(Enumerable.Range(0, ListenWindow.MaxChannels + 8).Select(i => P($"{i}", 145.8 + i * 0.004, 0, 9)), Fs).Count);
    }

    [Fact]
    public void SameWindow_IsHeardWithoutInterruptions()
    {
        var a = P("a", 435.2, 0, 10);
        var b = P("b", 436.0, 3, 14);
        var s = new TurnScheduler(Fs);
        var centres = new HashSet<long>();
        for (double m = 0; m < 14; m += 0.25)
        {
            var live = new[] { a, b }.Where(p => p.Pass.Aos <= T0.AddMinutes(m) && p.Pass.Los > T0.AddMinutes(m)).ToList();
            var turn = s.Update(live, T0.AddMinutes(m))!;
            Assert.Equal(Names(live), Names(turn.Passes));
            centres.Add(turn.CentreHz);
        }
        Assert.InRange(centres.Count, 1, 2);                       // al più una risintonia, quando arriva il secondo
        Assert.Null(s.Update([], T0.AddMinutes(20)));
    }

    /// <summary>Minuti ascoltati di ogni passaggio, a passi di mezzo secondo come nel programma.</summary>
    private Dictionary<string, List<double>> Run(AutoPass[] all, double minutes)
    {
        var s = new TurnScheduler(Fs);
        var heard = all.ToDictionary(p => p.Tx.Uuid, _ => new List<double>());
        string last = "";
        for (double sec = 0; sec < minutes * 60; sec += 0.5)
        {
            var t = T0.AddSeconds(sec);
            var turn = s.Update(all.Where(p => p.Pass.Aos <= t && p.Pass.Los > t).ToList(), t);
            foreach (var p in turn?.Passes ?? []) heard[p.Tx.Uuid].Add(sec / 60);
            string n = Names(turn?.Passes);
            if (n != last) log.WriteLine($"{sec / 60:0.00} {n}");
            last = n;
        }
        return heard;
    }

    [Fact]
    public void DifferentBands_TakeTurns_AndEachHasItsMinuteAtTheTca()
    {
        var h = Run([P("u", 437.8, 0, 12, 70, 6.2), P("v", 145.9, 0, 12, 30, 8.7)], 12);
        Assert.InRange(h["u"].Count / 120.0, 4.5, 7.5);
        Assert.Equal(12, (h["u"].Count + h["v"].Count) / 120.0, 2);
        Assert.Equal(119, h["u"].Count(m => Math.Abs(m - 6.2) < 0.4999), 2.0);
        Assert.Equal(119, h["v"].Count(m => Math.Abs(m - 8.7) < 0.4999), 2.0);
        // nessuno aspetta più di due turni
        foreach (var l in h.Values) Assert.True(l.Zip(l.Skip(1), (x, y) => y - x).Max() < 2.1);
    }

    [Fact]
    public void NoUselessTurns_JustBeforeATca()
    {
        // il TCA di v è a 5,51: il turno cominciato a 5,00 durerebbe un secondo
        var h = Run([P("u", 437.8, 0, 12, 70, 9), P("v", 145.9, 0, 12, 30, 5.51), P("w", 29.5, 0, 12, 20, 11)], 12);
        foreach (var l in h.Values)
        {
            double start = l[0];
            for (int i = 1; i <= l.Count; i++)
            {
                if (i < l.Count && l[i] - l[i - 1] < 0.02) continue;
                if (l[i - 1] < 11.9) Assert.True(l[i - 1] - start > 0.25, $"turno di {60 * (l[i - 1] - start):0} s a {start:0.00}");
                if (i < l.Count) start = l[i];
            }
        }
    }

    [Fact]
    public void ThreeGroups_ShareTheTime_AndTheParallelOnesStayTogether()
    {
        var h = Run([P("u", 437.8, 0, 12, 70), P("v", 145.9, 0, 12, 30), P("a", 435.2, 0, 12, 50), P("b", 435.9, 0, 12, 20)], 12);
        Assert.Equal(h["a"], h["b"]);
        foreach (var l in h.Values) Assert.InRange(l.Count / 120.0, 3, 5.5);
    }

    [Fact]
    public void SharedPlan_KeepsOverlaps_DropsTheLowestOverFourGroups()
    {
        AutoPass[] all = [P("a", 435.2, 0, 10, 30), P("b", 436, 0, 10, 80), P("c", 437.8, 0, 10, 50), P("d", 145.9, 0, 10, 40),
                          P("e", 29.5, 0, 10, 25), P("f", 1200, 0, 10, 22), P("g", 1200, 20, 30, 22), P("h", 435, 5, 15, 10)];
        Assert.Equal("a,b,c,d,e,g", string.Join(",", AutoPlan.BuildShared(all, T0, 20, Fs, []).Select(p => p.Tx.Uuid).Order()));
        Assert.Equal("a,c,d,e,g", string.Join(",", AutoPlan.BuildShared(all, T0, 20, Fs, [all[1]]).Select(p => p.Tx.Uuid).Order()));
    }

    [Fact]
    public void FixedWindow_StartsAtTheChosenSatellite()
    {
        // i preferiti di I2KBD in 70 cm, con RS-44 (beacon) al bordo inferiore
        double[][] others = [[435.772e6], [435.795e6], [436.68e6], [436.775e6], [436.785e6], [436.795e6], [436.925e6], [435.0e6], [437.625e6], [435.4e6, 437.55e6, 437.8e6]];
        var w = FixedWindow.From(435.605e6, others, Fs);
        Assert.True(w.Hears(435.605e6));
        Assert.Equal(7, others.Count(o => o.Any(w.Hears)));
        Assert.InRange(435.605e6 - w.LowHz, 14_000, 15_000);          // Doppler e canale, niente di più
        Assert.Equal(1.8e6, w.WidthHz, 1.0);
        // a 10 MS/s ci stanno tutti quelli più in alto
        var wide = FixedWindow.From(435.605e6, others, 10e6);
        Assert.Equal(10, others.Count(o => o.Any(wide.Hears)));
        Assert.Equal((434.985e6, 438.015e6), (wide.LowHz, wide.HighHz));   // tutto il segmento, qualunque sia il satellite scelto
        Assert.True(wide.CentreHz > wide.HighHz && wide.CentreHz - wide.LowHz <= 4.5e6);
        Assert.True(wide.Hears(435.0e6) && wide.Hears(438.0e6) && !wide.Hears(438.1e6));
        Assert.Equal(145.9e6, FixedWindow.From(145.9e6, [], 10e6).LowHz, 10_000.0);     // fuori dal segmento: dal satellite in su
        var six = FixedWindow.From(435.605e6, others, 6e6);             // Mini: il centro resta dentro, ma non su un satellite
        Assert.Equal(wide.WidthHz, six.WidthHz, 1.0);
        Assert.All(others, o => Assert.Contains(o, six.Hears));
        Assert.True(others.SelectMany(o => o).Min(hz => Math.Abs(hz - wide.CentreHz)) >= 99_000);
        // da TIGRISAT: tutta la banda, con ogni preferito
        Assert.All(others, o => Assert.Contains(o, FixedWindow.From(435.0e6, others, 10e6).Hears));
        // velocità non misurata: solo la banda piatta
        Assert.Equal(1.62e6, FixedWindow.From(435.605e6, others, 3e6).WidthHz, 1.0);
    }

    [Fact]
    public void FixedWindow_ViewStaysInside()
    {
        var w = FixedWindow.From(435.772e6, [], Fs);
        Assert.Equal(436.5e6, w.ViewCentre(436.5e6, 250e3));
        Assert.Equal(w.LowHz + 250e3, w.ViewCentre(435.772e6, 500e3), 1.0);
        Assert.Equal(w.HighHz - 20e3, w.ViewCentre(439e6, 40e3), 1.0);
        Assert.Equal(w.MiddleHz, w.ViewCentre(435.772e6, 1.8e6), 1.0);
        Assert.Equal(w.MiddleHz, w.ViewCentre(435.772e6, 2.5e6), 1.0);
    }

    [Theory]
    [InlineData(2.5e6), InlineData(10e6)]
    public void FixedWindow_WideView_StartsAtTheChosenSatellite(double fs)
    {
        // 26/12/2026: con Span 1 MHz e ITAMSAT scelto la vista stava su SO-50, da 436,3 MHz
        var w = FixedWindow.From(435.772e6, [[436.795e6], [437.8e6]], fs);
        foreach (double span in new[] { 100e3, 250e3, 500e3, 1e6 })
        {
            double low = w.ViewFromStart(span) - span / 2;
            Assert.InRange(435.772e6 - low, 10_000, 20_000);        // ITAMSAT al bordo, con il suo Doppler
        }
        Assert.InRange(w.ViewFromStart(w.WidthHz - 1) , w.LowHz, w.HighHz);
    }

    [Fact]
    public void FixedWindow_MovesDown_ToKeepASatelliteOffTheCentre()
    {
        double top = FixedWindow.From(435.605e6, [], Fs).CentreHz;
        double[][] others = [[top + 10_000]];
        var w = FixedWindow.From(435.605e6, others, Fs);
        Assert.True(w.CentreHz < top && w.Hears(top + 10_000) && w.Hears(435.605e6));
    }

    [Fact]
    public void FixedWindow_NeverRetunes_AndRespectsTheLimit()
    {
        var w = FixedWindow.From(435.605e6, [], Fs);
        var s = new TurnScheduler(Fs) { Fixed = w };
        AutoPass[] all = [P("rs44", 435.605, 0, 20, 30), P("lasarsat", 436.925, 5, 15, 80), P("iss", 437.8, 5, 15, 90),
                          .. Enumerable.Range(0, 6).Select(i => P($"x{i}", 435.7 + i * 0.02, 10, 14, 40 + i))];
        for (double m = 0; m < 20; m += 0.25)
        {
            var t = T0.AddMinutes(m);
            var turn = s.Update(all.Where(p => p.Pass.Aos <= t && p.Pass.Los > t).ToList(), t)!;
            Assert.Equal(w.CentreHz, turn.CentreHz);
            string n = Names(turn.Passes);
            Assert.Contains("rs44", n);                               // chi è già in ascolto non cede il posto
            Assert.Equal(m is >= 5 and < 15, n.Contains("lasarsat"));
            Assert.DoesNotContain("iss", n);
            Assert.InRange(turn.Passes.Count, 1, ListenWindow.MaxChannels);
        }
        Assert.Equal(8, AutoPlan.BuildShared(all, T0, 20, Fs, [], w).Count);
    }

    [Fact]
    public void FixedWindow_TakesTheHighest_WhenTooMany()
    {
        var w = FixedWindow.From(435.605e6, [], 10e6);
        var s = new TurnScheduler(10e6) { Fixed = w };
        var all = Enumerable.Range(0, 40).Select(i => P($"s{i:00}", 435.1 + i * 0.07, 0, 15, 10 + i)).ToList();
        var turn = s.Update(all, T0.AddMinutes(1))!;
        Assert.Equal(ListenWindow.MaxChannels, turn.Passes.Count);
        Assert.DoesNotContain("s07", Names(turn.Passes));
        Assert.Contains("s08", Names(turn.Passes));
    }

    /// <summary>
    /// Il canale con il filtro spostato dà gli stessi campioni di NCO e decimatore, anche con il Doppler che corre e blocchi di
    /// lunghezza qualsiasi.
    /// </summary>
    [Theory]
    [InlineData(2.5e6), InlineData(10e6)]
    public void Channel_EqualsShiftAndDecimate(double fs)
    {
        using var rx = new SdrReceiver(new SimSource(fs));
        int factor = (int)Math.Round(fs / rx.ZoomRate);
        var got = new List<float>();
        var ch = new PassChannel(rx, (iq, _) => got.AddRange(iq.ToArray()));
        rx.Channels = [ch];
        var nco = new FrequencyShifter(fs);
        var dec = new Decimator(factor);
        var want = new List<float>();
        var rnd = new Random(5);
        double hz = -0.31 * fs, phase = 0;
        for (int b = 0; b < 40; b++)
        {
            var x = new float[2 * rnd.Next(3000, 40000)];
            for (int k = 0; k < x.Length / 2; k++)
            {
                phase += 2 * Math.PI * (hz + 700) / fs;
                x[2 * k] = (float)(Math.Cos(phase) + 0.2 * (rnd.NextDouble() - 0.5));
                x[2 * k + 1] = (float)(Math.Sin(phase) + 0.2 * (rnd.NextDouble() - 0.5));
            }
            ch.OffsetHz = nco.OffsetHz = hz;
            rx.OnIq(x, 0);
            var y = (float[])x.Clone();
            nco.Process(y);
            var o = new float[2 * (y.Length / 2 / factor + 2)];
            int n = dec.Process(y, o);
            want.AddRange(o.Take(2 * n));
            hz += 40;                                                  // fino a 1,6 kHz: il filtro si ricalcola più volte
        }
        // le uscite dei due sono sfasate di meno di un campione decimato: si confrontano ampiezza, frequenza e continuità
        Assert.InRange(got.Count - want.Count, -2, 2);
        System.Numerics.Complex Z(List<float> v, int k) => new(v[2 * k], v[2 * k + 1]);
        int m = Math.Min(got.Count, want.Count) / 2;
        for (int k = 60; k < m - 1; k++)
        {
            Assert.InRange(Z(got, k).Magnitude, 0.95, 1.05);
            var a = Z(got, k + 1) / Z(got, k);
            var e = Z(want, k + 1) / Z(want, k);
            Assert.True((a - e).Magnitude < 0.12, $"{k}: {a} {e}");
        }
    }

    /// <summary>Due satelliti e un disturbo nella stessa banda: ogni canale ha il suo, al livello giusto.</summary>
    [Fact]
    public void Channels_ReceiveTogether_EachItsOwnSignal()
    {
        var src = new SimSource(Fs);
        src.SetCenter(435_600_000);
        using var rx = new SdrReceiver(src);
        double[] hz = [435_203_000, 435_998_000];
        var w = hz.Select(_ => new PassWaterfall(rx.ZoomRate, T0, T0.AddSeconds(3))).ToArray();
        var refs = new double[2];
        var now = T0;
        rx.Channels = hz.Select((f, i) => new PassChannel(rx, (iq, r) => { w[i].Process(iq, now); refs[i] = r; }) { OffsetHz = f - src.CenterHz }).ToArray();
        const int n = 65536;
        var iq = new float[2 * n];
        var rnd = new Random(3);
        double t = 0;
        var clock = Stopwatch.StartNew();
        for (int b = 0; b < 60; b++)
        {
            for (int k = 0; k < n; k++, t += 1 / Fs)
            {
                double p1 = 2 * Math.PI * (hz[0] + 400 - 435.6e6) * t, p2 = 2 * Math.PI * (hz[1] - 700 - 435.6e6) * t;
                iq[2 * k] = (float)(0.01 * Math.Cos(p1) + 0.01 * Math.Cos(p2) + 0.005 * (rnd.NextDouble() - 0.5));
                iq[2 * k + 1] = (float)(0.01 * Math.Sin(p1) + 0.01 * Math.Sin(p2) + 0.005 * (rnd.NextDouble() - 0.5));
            }
            now = T0.AddSeconds(t);
            rx.OnIq(iq, 0);
        }
        for (int i = 0; i < 2; i++)
        {
            var (db, off) = PassWaterfall.CentreTrace(w[i].Snapshot(), w[i].BinHz);
            Assert.True(db > 8, $"{db}");
            Assert.InRange(off, i == 0 ? 350 : -750, i == 0 ? 450 : -650);
            Assert.Equal(hz[i], refs[i], 1);
        }
        // costo di un canale in più, rispetto al tempo reale
        rx.Channels = [];
        double Cost() { var c = Stopwatch.StartNew(); for (int b = 0; b < 40; b++) rx.OnIq(iq, 0); return c.Elapsed.TotalSeconds / (40 * n / Fs); }
        double none = Cost();
        rx.Channels = Enumerable.Range(0, 1).Select(_ => new PassChannel(rx, (_, _) => { })).ToArray();
        double one = Cost();
        rx.Channels = Enumerable.Range(0, 6).Select(_ => new PassChannel(rx, (_, _) => { })).ToArray();
        log.WriteLine($"costo: base {none:0.000}, 1 canale {one:0.000}, 6 canali {Cost():0.000}");
    }

    [Fact]
    public void Pauses_AreSilence_SoTheDurationIsTheRealOne()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gs_turni_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string wav = Path.Combine(dir, "iq.wav"), audio = Path.Combine(dir, "a.wav");
            var tone = Enumerable.Repeat(0.01f, 9600).ToArray();
            using (var r = new IqRecorder(new IqRecording { WavPath = wav, SampleRate = 48000, StartUtc = T0 }))
            {
                r.Process(tone, 435e6);
                r.FillTo(48000 * 61);
                r.Process(tone, 435.001e6);
                r.FillTo(100);                                     // già oltre: niente
            }
            var back = IqRecording.Load(wav)!;
            Assert.Equal(48000 * 61 + 4800, back.Samples);
            Assert.Equal([0, 48000 * 61], back.TuneAt);
            using (var m = new MonoWavWriter(audio, 48000)) { m.Write(new float[100]); m.FillTo(480_000); m.Write([1f]); }
            Assert.Equal(44 + 2 * 480_001, new FileInfo(audio).Length);
        }
        finally { Directory.Delete(dir, true); }
    }
}
