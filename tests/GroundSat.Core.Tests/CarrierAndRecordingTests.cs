// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;
using GroundSat.Core.Tracking;
using Xunit;

namespace GroundSat.Core.Tests;

public class CarrierAndRecordingTests
{
    private const double Fs = 48000;
    private static readonly DateTime T0 = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

    /// <summary>Segnale a <paramref name="hz"/>(t) assoluti, visto da un canale centrato su <paramref name="refHz"/>(t).</summary>
    private static List<CarrierReading> Run(CarrierMeter m, double seconds, Func<double, double> hz, Func<double, double> refHz,
                                            double amp, Func<double, double>? dphi = null, Func<int, double>? sign = null)
    {
        var rnd = new Random(3);
        const int block = 960;
        double ph = 0;
        long n = 0;
        while (n < seconds * Fs)
        {
            var b = new float[2 * block];
            double r = refHz(n / Fs);
            for (int k = 0; k < block; k++, n++)
            {
                double t = n / Fs, a = amp * (sign?.Invoke((int)n) ?? 1);
                ph += 2 * Math.PI * (hz(t) - r + (dphi?.Invoke(t) ?? 0)) / Fs;
                b[2 * k] = (float)(a * Math.Cos(ph) + 0.01 * (rnd.NextDouble() + rnd.NextDouble() + rnd.NextDouble() - 1.5) * 2);
                b[2 * k + 1] = (float)(a * Math.Sin(ph) + 0.01 * (rnd.NextDouble() + rnd.NextDouble() + rnd.NextDouble() - 1.5) * 2);
            }
            m.Process(b, r, T0.AddSeconds(n / Fs));
        }
        return m.Readings.ToList();
    }

    [Fact]
    public void Carrier_FollowsFastDoppler()
    {
        // 100 Hz/s come al culmine in 70 cm, canale che segue la previsione, segnale 1.234 Hz più in alto
        double Pred(double t) => 435_600_000 - 100 * t;
        var r = Run(new CarrierMeter(Fs), 12, t => Pred(t) + 1234, Pred, 0.002);
        Assert.InRange(r.Count, 10, 12);
        foreach (var x in r) Assert.Equal(Pred((x.Utc - T0).TotalSeconds) + 1234, x.Hz, 5.0);
    }

    [Fact]
    public void NoiseOnly_GivesNothing()
    {
        Assert.Empty(Run(new CarrierMeter(Fs), 20, _ => 0, _ => 0, 0));
        Assert.Empty(Run(new CarrierMeter(Fs) { HalfBandHz = 6000 }, 20, _ => 0, _ => 0, 0));
        Assert.Empty(Run(new CarrierMeter(Fs) { HalfBandHz = 1200 }, 20, _ => 0, _ => 0, 0));
    }

    [Fact]
    public void WeakCarrier_IsFollowedOnceLockedAndNoiseIsNot()
    {
        // canale fermo (TERRA), deriva 25 Hz/s: 8 s forte, 20 s debole, poi sparisce
        static double Hz(double t) => 435_773_000 - 25 * t;
        const double weak = 0.0005;                    // 17,8 dBHz: meno del tratto più debole di ITAMSAT (19,5)
        double phase = 0;
        List<CarrierReading> Go(Func<double, double> amp)
        {
            var m = new CarrierMeter(Fs);
            var rnd = new Random(3);
            for (long n = 0; n < 50 * Fs;)
            {
                var b = new float[1920];
                for (int k = 0; k < 960; k++, n++)
                {
                    phase += 2 * Math.PI * (Hz(n / Fs) - 435_772_000) / Fs;
                    double a = amp(n / Fs);
                    double G() => 0.01 * (rnd.NextDouble() + rnd.NextDouble() + rnd.NextDouble() - 1.5) * 2;
                    b[2 * k] = (float)(a * Math.Cos(phase) + G());
                    b[2 * k + 1] = (float)(a * Math.Sin(phase) + G());
                }
                m.Process(b, 435_772_000, T0.AddSeconds(n / Fs));
            }
            return m.Readings.ToList();
        }
        var r = Go(t => t < 8 ? 0.002 : t < 28 ? weak : 0);
        double At(CarrierReading x) => (x.Utc - T0).TotalSeconds;
        Assert.InRange(r.Count(x => At(x) is > 9 and < 27), 14, 18);
        Assert.All(r, x => Assert.Equal(Hz(At(x)), x.Hz, 25.0));
        Assert.DoesNotContain(r, x => At(x) > 29);
        // agganciato un disturbo fermo, un segnale nettamente più forte altrove lo sostituisce
        var m2 = new CarrierMeter(Fs);
        var s = Run(m2, 20, t => t < 6 ? 435_770_000 : 435_773_000, _ => 435_772_000, 0.002);
        Assert.Equal(435_770_000, s[2].Hz, 5.0);
        Assert.Equal(435_773_000, s[^1].Hz, 5.0);
    }

    /// <summary>FSK 1200 a pacchetti (0,4 s ogni 9 s) con deriva di 60 Hz/s; <paramref name="line"/> è un disturbo fermo.</summary>
    private static (List<CarrierReading> R, double[] Still) Packets(double seconds, bool follow, double line, Func<double, double> hz)
    {
        var m = new CarrierMeter(Fs) { HalfBandHz = 1200, SearchHz = 5000 };
        var rnd = new Random(4);
        double ph = 0, pl = 0, last = hz(0);
        int bit = 1;
        var all = new List<CarrierReading>();
        for (long n = 0; n < seconds * Fs;)
        {
            var b = new float[1920];
            double r = follow ? hz(n / Fs) - 700 : 435_772_000;
            for (int k = 0; k < 960; k++, n++)
            {
                double t = n / Fs;
                double G() => 0.01 * (rnd.NextDouble() + rnd.NextDouble() + rnd.NextDouble() - 1.5) * 2;
                if (n % 40 == 0) bit = rnd.Next(2) * 2 - 1;
                double a = t % 9 is > 3 and < 3.4 ? 0.006 : 0;
                ph += 2 * Math.PI * (hz(t) + 600 * bit - r) / Fs;
                pl += 2 * Math.PI * (435_770_500 - r) / Fs;
                b[2 * k] = (float)(a * Math.Cos(ph) + line * Math.Cos(pl) + G());
                b[2 * k + 1] = (float)(a * Math.Sin(ph) + line * Math.Sin(pl) + G());
            }
            if (!follow) m.TrackHz = last;
            m.Process(b, r, T0.AddSeconds(n / Fs));
            while (m.Readings.TryDequeue(out var x)) { all.Add(x); last = x.Hz; }
        }
        all.RemoveAll(x => m.IsSpoiled(x.Utc, x.Hz));
        return (all, m.Interference.Select(f => f.Hz).ToArray());
    }

    [Fact]
    public void Packets_AreMeasuredOneByOne()
    {
        static double Hz(double t) => 435_774_000 - 60 * t;
        foreach (bool follow in new[] { false, true })
        {
            var (r, still) = Packets(90, follow, 0, Hz);
            Assert.Equal(10, r.Count);                             // uno per pacchetto, niente nelle pause
            Assert.Empty(still);
            for (int i = 0; i < 10; i++)
            {
                double t = (r[i].Utc - T0).TotalSeconds;
                Assert.Equal(9 * i + 3.2, t, 0.06);                // l'ora è quella del pacchetto
                Assert.Equal(Hz(t), r[i].Hz, 100.0);
            }
        }
    }

    [Fact]
    public void Packets_StillInterferenceIsDiscarded()
    {
        static double Hz(double t) => 435_774_000 - 60 * t;
        var (r, still) = Packets(60, true, 0.004, Hz);
        Assert.Equal(435_770_500, Assert.Single(still), 60.0);
        var ok = r.Where(x => Math.Abs(x.Hz - Hz((x.Utc - T0).TotalSeconds)) < 150).ToList();
        Assert.True(ok.Count >= 4 && ok.Count >= r.Count - 2, $"{ok.Count} su {r.Count}");
    }

    /// <summary>Un disturbo appena oltre la zona di ricerca entra nella banda FM: non va misurato, e i pacchetti sì.</summary>
    [Fact]
    public void Packets_StrongSignalOutsideTheSearchIsIgnored()
    {
        const double centre = 435_772_000;
        var m = new CarrierMeter(Fs) { HalfBandHz = 6000, SearchHz = 5000, TrackHz = centre };
        var rnd = new Random(6);
        double ph = 0, pl = 0;
        var all = new List<CarrierReading>();
        for (long n = 0; n < 40 * Fs;)
        {
            var b = new float[1920];
            for (int k = 0; k < 960; k++, n++)
            {
                double t = n / Fs, a = t % 5 is > 3 and < 3.6 ? 0.02 : 0;
                ph += 2 * Math.PI * 2400 * Math.Sign(Math.Sin(2 * Math.PI * 1200 * t)) / Fs;
                pl += 2 * Math.PI * 9000 / Fs;
                b[2 * k] = (float)(a * Math.Cos(ph) + 0.02 * Math.Cos(pl) + 0.01 * (rnd.NextDouble() - 0.5));
                b[2 * k + 1] = (float)(a * Math.Sin(ph) + 0.02 * Math.Sin(pl) + 0.01 * (rnd.NextDouble() - 0.5));
            }
            m.Process(b, centre, T0.AddSeconds(n / Fs));
            while (m.Readings.TryDequeue(out var x)) { all.Add(x); m.TrackHz = x.Hz; }
        }
        Assert.Equal(8, all.Count);
        Assert.All(all, x => Assert.Equal(centre, x.Hz, 200.0));
    }

    /// <summary>
    /// Senza Doppler calcolato (TERRA): un segnale fermo è un disturbo dopo tre minuti, ma un satellite sui 2 m a inizio
    /// passaggio, che si sposta di 0,3 Hz al secondo, non va scartato.
    /// </summary>
    [Theory]
    [InlineData(0.0, 1)]
    [InlineData(-0.3, 0)]
    public void SlowSatellite_IsNotTakenForInterference(double rate, int still)
    {
        const double fs = 12000;
        var m = new CarrierMeter(fs) { HalfBandHz = 1200, SearchHz = 1500, TrackHz = 145_900_000 };
        var rnd = new Random(5);
        double ph = 0;
        int bit = 1, count = 0;
        for (long n = 0; n < 230 * fs;)
        {
            var b = new float[960];
            for (int k = 0; k < 480; k++, n++)
            {
                if (n % 10 == 0) bit = rnd.Next(2) * 2 - 1;
                ph += 2 * Math.PI * (rate * n / fs + 600 * bit) / fs;
                b[2 * k] = (float)(0.01 * Math.Cos(ph) + 0.01 * (rnd.NextDouble() - 0.5));
                b[2 * k + 1] = (float)(0.01 * Math.Sin(ph) + 0.01 * (rnd.NextDouble() - 0.5));
            }
            m.Process(b, 145_900_000, T0.AddSeconds(n / fs));
            while (m.Readings.TryDequeue(out var x)) { count++; m.TrackHz = x.Hz; }
            if (n < 175 * fs) Assert.Empty(m.Interference);
        }
        Assert.True(count > 50, $"{count} letture");
        Assert.Equal(still, m.Interference.Length);
    }

    [Fact]
    public void FmAndBpsk_CentroidIsTheCarrier()
    {
        var fm = Run(new CarrierMeter(Fs) { HalfBandHz = 6000 }, 8, _ => 145_900_800, _ => 145_900_000, 0.02,
                     dphi: t => 3000 * Math.Sin(2 * Math.PI * 1700 * t));
        Assert.InRange(fm.Count, 6, 8);
        Assert.All(fm, x => Assert.Equal(145_900_800, x.Hz, 60.0));
        var bits = Enumerable.Range(0, 20000).Select(i => new Random(i * 7919).Next(2) * 2 - 1).ToArray();
        var psk = Run(new CarrierMeter(Fs) { HalfBandHz = 1200 }, 8, _ => 145_934_300, _ => 145_935_000, 0.02, sign: n => bits[n / 40]);
        Assert.InRange(psk.Count, 6, 8);
        Assert.All(psk, x => Assert.Equal(145_934_300, x.Hz, 60.0));
    }

    [Fact]
    public void Fit_SeparatesOffsetFromDelay()
    {
        // curva a S di un passaggio in 70 cm; misura = curva(t − 2 s) + 650 Hz, più un disturbo fisso
        static double Curve(double t) => -9000 * Math.Tanh((t - 300) / 120);
        static double Slope(double t) => (Curve(t + 0.5) - Curve(t - 0.5));
        var pts = Enumerable.Range(0, 60).Select(i => i * 10.0).Select(t => (Curve(t - 2) + 650 - Curve(t), Slope(t))).ToList();
        for (int i = 0; i < 8; i++) pts.Add((3000 + 100 * i, -20));
        var f = DriftFit.Solve(pts)!.Value;
        Assert.Equal(650, f.OffsetHz, 15.0);
        Assert.Equal(2, f.DelayS, 0.2);
        // TCA misurato: 2 s dopo quello dei TLE, solo con misure sui due lati
        var tca = f.MeasuredTca(T0.AddSeconds(300), T0, T0.AddSeconds(590))!.Value;
        Assert.Equal(302, (tca - T0).TotalSeconds, 0.2);
        Assert.Null(f.MeasuredTca(T0.AddSeconds(300), T0, T0.AddSeconds(295)));
        // solo l'inizio del passaggio, pendenza quasi costante: lo scarto sì, il ritardo no
        var few = Enumerable.Range(0, 10).Select(i => (650.0 + i % 2, -3.0)).ToList();
        var g = DriftFit.Solve(few)!.Value;
        Assert.True(double.IsNaN(g.DelayS));
        Assert.Null(g.MeasuredTca(T0.AddSeconds(50), T0, T0.AddSeconds(100)));
        Assert.Equal(650.5, g.OffsetHz, 1.0);
        Assert.Null(DriftFit.Solve(few.Take(4).ToList()));
    }

    [Fact]
    public void Recording_ReplaysAtTheOriginalFrequency()
    {
        string dir = Path.Combine(Path.GetTempPath(), "groundsat_rec_" + Guid.NewGuid().ToString("N"));
        try
        {
            string wav = Path.Combine(dir, "prova.wav");
            double Pred(double t) => 435_600_000 - 80 * t;
            using (var rec = new IqRecorder(new IqRecording { WavPath = wav, SampleRate = Fs, StartUtc = T0, Satellite = "PROVA", NominalHz = 435_600_000 }))
            {
                double ph = 0;
                for (int n = 0; n < 4 * Fs;)
                {
                    var b = new float[1920];
                    double r = Pred(n / Fs);
                    for (int k = 0; k < 960; k++, n++)
                    {
                        ph += 2 * Math.PI * 700 / Fs;
                        b[2 * k] = (float)(0.001 * Math.Cos(ph));
                        b[2 * k + 1] = (float)(0.001 * Math.Sin(ph));
                    }
                    rec.Process(b, r);
                    if (n % 9600 == 0) Thread.Sleep(5);
                }
                Assert.Null(rec.Error);
            }
            Assert.Equal(44 + 4 * 4 * 48000, new FileInfo(wav).Length);
            var info = Assert.Single(IqRecording.List(dir));
            Assert.Equal(4, info.Duration.TotalSeconds, 3);
            Assert.Equal(T0, info.StartUtc);

            // riascolto attraverso la catena di ricezione, con il canale sulla previsione come dal vivo
            using var rx = new SdrReceiver(new FileSource(info));
            var src = (FileSource)rx.Source;
            Assert.Equal(192_000, src.SampleRate);
            src.SetCenter(435_580_000);
            var meter = new CarrierMeter(rx.ZoomRate);
            rx.Meter = meter;
            double peak = 0;
            rx.ChannelTap = iq => { foreach (float v in iq) peak = Math.Max(peak, Math.Abs(v)); };
            src.RunAll((iq, d) => { rx.DemodOffsetHz = Pred((src.Played - 512) / Fs) - src.CenterHz; rx.OnIq(iq, d); });
            Assert.True(meter.Readings.Count >= 3);
            foreach (var x in meter.Readings.Skip(1)) Assert.InRange(x.Hz, 435_600_000 - 330 + 690, 435_600_000 + 710);
            Assert.InRange(peak, 0.0009, 0.0012);                // stesso livello di quando si è registrato
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
