// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;
using GroundSat.Core.Tracking;
using Xunit;

namespace GroundSat.Core.Tests;

public class AutoListenTests
{
    private static readonly DateTime T0 = new(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc);

    private static AutoPass P(string name, double aosMin, double losMin, double el) =>
        new(new SatPass(null!, T0.AddMinutes(aosMin), 0, T0.AddMinutes((aosMin + losMin) / 2), el, 0, T0.AddMinutes(losMin), 0),
            new Transmitter { Uuid = name });

    private static string Names(IEnumerable<AutoPass> l) => string.Join(",", l.Select(p => p.Tx.Uuid));

    [Fact]
    public void HighestPassWins_LowOnesAreSkipped()
    {
        var all = new[] { P("a", 0, 10, 30), P("b", 8, 18, 70), P("c", 17, 27, 40), P("d", 19, 29, 25), P("e", 40, 50, 12), P("f", -20, -10, 80) };
        Assert.Equal("b,d", Names(AutoPlan.Build(all, T0, 20)));
        Assert.Equal("b,d,e", Names(AutoPlan.Build(all, T0, 0)));
    }

    [Fact]
    public void PassAboutToEnd_DoesNotBlockTheOthers() =>
        Assert.Equal("b", Names(AutoPlan.Build([P("a", -10, 0.5, 80), P("b", -5, 9, 30)], T0, 20)));

    [Fact]
    public void RunningPassIsNeverInterrupted()
    {
        var run = P("a", 0, 10, 30);
        Assert.Equal("c", Names(AutoPlan.Build([run, P("b", 8, 18, 70), P("c", 17, 27, 40)], T0.AddMinutes(1), 20, run.Pass)));
    }

    [Fact]
    public void Transmitter_ChosenOne_ButTheBeaconInsteadOfAWideTransponder()
    {
        var tp = new Transmitter { Uuid = "tp", Type = "Transponder", DownlinkLow = 435_610_000, DownlinkHigh = 435_670_000 };
        var beacon = new Transmitter { Uuid = "bcn", DownlinkLow = 435_605_000 };
        var s = new Transmitter { Uuid = "s", DownlinkLow = 2_400_000_000 };
        var off = new Transmitter { Uuid = "off", DownlinkLow = 145_900_000, Status = "inactive" };
        var fm = new Transmitter { Uuid = "fm", DownlinkLow = 145_800_000 };
        string? Pick(string? u, params Transmitter[] all) => AutoPlan.PickTx(all, u, 24e6, 1.75e9)?.Uuid;
        Assert.Equal("bcn", Pick("tp", tp, beacon));
        Assert.Equal("tp", Pick("tp", tp, s));
        Assert.Equal("fm", Pick("fm", beacon, fm));
        Assert.Equal("bcn", Pick("off", off, tp, beacon));
        Assert.Null(Pick(null, s, off));
    }

    /// <summary>RS-44: il beacon è quello accanto al transponder, non i trasmettitori di servizio più in basso.</summary>
    [Fact]
    public void WideTransponder_IsHeardOnItsOwnCwBeacon()
    {
        Transmitter[] all = [new() { Uuid = "doka", DownlinkLow = 435_215_000, Mode = "DOKA" }, new() { Uuid = "fsk", DownlinkLow = 435_315_000, Mode = "FSK" },
                             new() { Uuid = "bcn", DownlinkLow = 435_605_000, Mode = "CW" },
                             new() { Uuid = "tp", Type = "Transponder", DownlinkLow = 435_610_000, DownlinkHigh = 435_670_000, Mode = "USB" },
                             new() { Uuid = "bpsk", DownlinkLow = 435_660_000, Mode = "BPSK" }];
        foreach (string? u in new[] { null, "tp", "bcn" }) Assert.Equal("bcn", AutoPlan.PickTx(all, u, 24e6, 1.75e9)?.Uuid);
        Assert.Equal("doka", AutoPlan.PickTx(all, "doka", 24e6, 1.75e9)?.Uuid);
    }

    [Fact]
    public void Transmitter_OnlyInTheBandsTheStationReceives()
    {
        Transmitter[] all = [new() { Uuid = "v", DownlinkLow = 145_800_000 }, new() { Uuid = "u", DownlinkLow = 437_800_000 },
                             new() { Uuid = "m", DownlinkLow = 400_500_000 }];
        string? Pick(string? u, params string[] bands) => AutoPlan.PickTx(all, u, 24e6, 1.75e9, bands)?.Uuid;
        Assert.Equal("v", Pick("v"));
        Assert.Equal("u", Pick("v", "UHF"));                      // quello scelto è in VHF, ma qui c'è solo l'antenna UHF
        Assert.Equal("v", Pick("v", "UHF", "VHF"));
        Assert.Equal("m", Pick("m"));
        Assert.Null(Pick("v", "HF"));
    }

    /// <summary>Canale a 48 kHz: satellite fermo a +500 Hz, terrestre forte che attraversa il canale.</summary>
    private static PassWaterfall Pass(double satAmp, double seconds, Func<double, bool>? on = null)
    {
        const double fs = 48000;
        var w = new PassWaterfall(fs, T0, T0.AddSeconds(seconds));
        var rnd = new Random(5);
        const int block = 2400;                                   // 50 ms
        double ps = 0, pt = 0;
        var iq = new float[2 * block];
        for (int b = 0; b < seconds * 20; b++)
        {
            double t = b / 20.0;
            if (on?.Invoke(t) == false) continue;
            double ft = 9000 - 18000 * t / seconds;
            for (int k = 0; k < block; k++)
            {
                ps += 2 * Math.PI * 500 / fs;
                pt += 2 * Math.PI * ft / fs;
                iq[2 * k] = (float)(satAmp * Math.Cos(ps) + 0.3 * Math.Cos(pt) + 0.01 * (rnd.NextDouble() - 0.5));
                iq[2 * k + 1] = (float)(satAmp * Math.Sin(ps) + 0.3 * Math.Sin(pt) + 0.01 * (rnd.NextDouble() - 0.5));
            }
            w.Process(iq, T0.AddSeconds(t));
        }
        return w;
    }

    [Fact]
    public void SatelliteStaysAtTheCentre_TerrestrialDoesNotCount()
    {
        var w = Pass(0.002, 60);
        var rows = w.Snapshot();
        var (db, hz) = PassWaterfall.CentreTrace(rows, w.BinHz);
        Assert.True(db > 6, $"{db}");
        Assert.InRange(hz, 450, 550);
        Assert.InRange(rows.Length, 239, 241);
        // il terrestre parte a destra e finisce a sinistra
        static int Peak(float[] r) => Array.IndexOf(r, r.Max());
        Assert.InRange((Peak(rows[2]!) - w.Columns / 2) * w.BinHz, 8600, 9100);
        Assert.InRange((Peak(rows[^3]!) - w.Columns / 2) * w.BinHz, -9100, -8600);

        var none = Pass(0, 60);
        Assert.True(PassWaterfall.CentreTrace(none.Snapshot(), none.BinHz).Db < 1);
    }

    /// <summary>Righe finte: rumore, e dove <paramref name="signal"/> non è null una banda di 5 kHz a quella distanza dal centro.</summary>
    private static float[]?[] Fake(Func<int, double?> signal, double widthHz = 5000, double db = 8)
    {
        var rnd = new Random(3);
        return Enumerable.Range(0, 1200).Select(t =>
        {
            var r = new float[819];
            double? at = signal(t);
            for (int c = 0; c < r.Length; c++)
            {
                r[c] = (float)(-60 + 0.8 * (rnd.NextDouble() - 0.5));
                if (at is double hz && Math.Abs((c - 409) * 46.9 - hz) < widthHz / 2) r[c] += (float)db;
            }
            return r;
        }).ToArray();
    }

    [Fact]
    public void Packets_AreSeen_NoiseTerrestrialsAndWideBurstsAreNot()
    {
        static int B(float[]?[] r, Func<int, double>? doppler = null) => PassWaterfall.CentrePackets(r, 46.9, doppler);
        Assert.Equal(0, B(Fake(_ => null)));
        // un pacchetto ogni 40 righe: la traccia media non lo vede, il conto sì
        var packets = Fake(t => t % 40 == 7 ? 800 : null);
        Assert.True(PassWaterfall.CentreTrace(packets, 46.9).Db < 1);
        Assert.Equal(30, B(packets));
        Assert.Equal(30, B(packets, t => 9000 - 15.0 * t));            // il Doppler corre, loro restano al centro
        Assert.Equal(0, B(Fake(t => t % 500 == 7 ? 800 : null)));      // troppo pochi
        // impulsi che cadono a caso
        var rnd = new Random(8);
        Assert.Equal(0, B(Fake(t => t % 20 == 7 ? rnd.Next(-9000, 9000) : null)));
        // pacchetti di una stazione a terra in un passaggio basso: nell'immagine si spostano piano, a terra stanno fermi
        Assert.Equal(0, B(Fake(t => t % 10 == 7 ? 1500 - 2.5 * t : null, 3000), t => -1500 + 2.5 * t));
        // terrestre continuo che attraversa il centro, e uno che ci sta accanto
        Assert.Equal(0, B(Fake(t => 10_000 - t * 20_000.0 / 1200)));
        Assert.Equal(0, B(Fake(_ => 12_000)));
        // portante terrestre in un passaggio basso: nella traccia media sembrerebbe un segnale
        var line = Fake(t => -3500 + t * 0.9, 100);
        Assert.True(PassWaterfall.CentreTrace(line, 46.9).Db > 0.5);
        Assert.Equal(0, PassWaterfall.CentreTrace(line, 46.9, dopplerHz: t => 500 - t * 0.9).Db is var d && d >= 1 ? 1 : 0);
        Assert.True(PassWaterfall.CentreTrace(Fake(_ => 500, 100), 46.9, dopplerHz: t => 500 - t * 0.9).Db > 5);
        // disturbo largo quanto il canale
        Assert.Equal(0, B(Fake(t => t % 60 == 7 ? 0 : null, 40_000)));
        Assert.Equal(0, B([]));
    }

    [Fact]
    public void ListenLog_CountsAndRemembers()
    {
        string f = Path.Combine(Path.GetTempPath(), "gs_log_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var log = new ListenLog(f);
            Assert.False(log.Add(1, false, 6, 500, T0));               // troppo basso per dire che è muto
            Assert.False(log.Add(1, false, 40, 60, T0));               // o troppo corto
            for (int k = 0; k < ListenLog.MutePasses; k++) { Assert.False(log.IsMute(1)); Assert.True(log.Add(1, false, 40, 500, T0)); }
            Assert.True(log.IsMute(1));
            Assert.True(log.Add(2, true, 6, 60, T0));                  // un segnale conta sempre
            var again = new ListenLog(f);
            Assert.True(again.IsMute(1));
            Assert.Equal((1, 1, T0), (again.Of(2)!.Heard, again.Of(2)!.Passes, again.Of(2)!.LastHeardUtc));
            again.Add(1, true, 40, 500, T0);
            Assert.False(again.IsMute(1));
            File.WriteAllText(f, "rotto");
            Assert.Null(new ListenLog(f).Of(1));
        }
        finally { File.Delete(f); }
    }

    [Fact]
    public void HoleInTheSamples_LeavesEmptyRows()
    {
        var rows = Pass(0.002, 30, t => t is < 10 or > 20).Snapshot();
        Assert.Null(rows[60]);
        Assert.NotNull(rows[20]);
        Assert.NotNull(rows[100]);
    }

    [Fact]
    public void LongPass_IsLimitedInRows()
    {
        var w = new PassWaterfall(48000, T0, T0.AddHours(6));
        Assert.Equal(18, w.RowS, 6);
        Assert.Equal(0, w.Rows);
        Assert.Equal((0, 0), PassWaterfall.CentreTrace(w.Snapshot(), w.BinHz));
    }

    [Fact]
    public void WavAndRecord_RoundTrip()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gs_auto_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string wav = Path.Combine(dir, "a.wav"), png = Path.Combine(dir, "a.png");
            using (var w = new MonoWavWriter(wav, 48000)) { w.Write(new float[1000]); w.Write([1f, -1f]); }
            var b = File.ReadAllBytes(wav);
            Assert.Equal(44 + 2004, b.Length);
            Assert.Equal(2004, BitConverter.ToInt32(b, 40));
            Assert.Equal(48000, BitConverter.ToInt32(b, 24));
            File.WriteAllBytes(png, [1]);
            new PassRecord { PngPath = png, Satellite = "RS-44", TraceDb = 3.5, StartUtc = T0 }.Save();
            var r = Assert.Single(PassRecord.List(dir));
            Assert.Equal(("RS-44", 3.5, png), (r.Satellite, r.TraceDb, r.PngPath));
        }
        finally { Directory.Delete(dir, true); }
    }
}
