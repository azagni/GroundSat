// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Measure;

namespace GroundSat.Core.Tests;

public class NoiseMeterTests
{
    private const double Fs = 2_400_000;
    private const long If = 145_000_000;
    private readonly Random _rnd = new(7);
    private double _phase;

    /// <summary>Rumore gaussiano di data deviazione per componente, con una portante facoltativa.</summary>
    private void Feed(NoiseMeter m, double seconds, double sigma, double carrier = 0, double offsetHz = 300_000)
    {
        const int block = 16384;
        var iq = new float[2 * block];
        double step = 2 * Math.PI * offsetHz / Fs;
        for (long left = (long)(seconds * Fs); left > 0; left -= block)
        {
            for (int k = 0; k < block; k++)
            {
                double r = sigma * Math.Sqrt(-2 * Math.Log(1 - _rnd.NextDouble())), a = 2 * Math.PI * _rnd.NextDouble();
                iq[2 * k] = (float)(r * Math.Cos(a) + carrier * Math.Cos(_phase));
                iq[2 * k + 1] = (float)(r * Math.Sin(a) + carrier * Math.Sin(_phase));
                _phase = Math.IEEERemainder(_phase + step, 2 * Math.PI);
            }
            m.Process(iq, If);
        }
    }

    private static List<NoiseReading> Take(NoiseMeter m)
    {
        var l = new List<NoiseReading>();
        while (m.Readings.TryDequeue(out var r)) l.Add(r);
        return l;
    }

    private static double MeanDb(IEnumerable<NoiseReading> l) => 10 * Math.Log10(l.Average(r => Math.Pow(10, r.Db / 10)));

    [Fact]
    public void SmallStep_IsMeasuredWithinHundredths()
    {
        var m = new NoiseMeter(Fs);
        Feed(m, 3, 0.02);
        double cold = MeanDb(Take(m));
        Feed(m, 1.5, 0.02 * Math.Pow(10, 0.2 / 20));           // +0,2 dB: la Luna
        double moon = MeanDb(Take(m).Skip(1));
        Assert.Equal(0.2, moon - cold, 0.03);
        // potenza in banda: 2σ² per la parte di banda misurata
        Assert.Equal(10 * Math.Log10(2 * 0.02 * 0.02 * m.BandHz / Fs), cold, 0.25);
    }

    [Fact]
    public void Carrier_DoesNotMoveTheReading()
    {
        var m = new NoiseMeter(Fs);
        Feed(m, 3, 0.02);
        double quiet = MeanDb(Take(m));
        Feed(m, 1.5, 0.02, carrier: 0.05);                     // più forte di tutto il rumore della banda
        var with = Take(m).Skip(1).ToList();
        Assert.Equal(quiet, MeanDb(with), 0.03);
        Assert.All(with, r => Assert.InRange(r.Excluded, 0.0005, 0.03));
    }

    [Fact]
    public void WeakSteadyCarrier_IsFoundByTheSlowAverage()
    {
        var m = new NoiseMeter(Fs);
        Feed(m, 1.5, 0.02);
        Take(m);
        Feed(m, 3, 0.02, carrier: 0.0004);                     // poco sopra il rumore di una riga
        Assert.True(Take(m)[^1].Excluded > 0);
    }

    [Fact]
    public void Restart_LearnsAgainAndDropsOldReadings()
    {
        var m = new NoiseMeter(Fs);
        Feed(m, 2, 0.02);
        Assert.NotEmpty(m.Readings);
        m.Restart();
        Feed(m, 1, 0.05);
        Assert.Empty(m.Readings);
        Feed(m, 0.8, 0.05);
        Assert.NotEmpty(m.Readings);
    }

    [Fact]
    public void Overload_IsReported()
    {
        var m = new NoiseMeter(Fs);
        Feed(m, 1.7, 0.5);
        var r = Take(m)[^1];
        Assert.True(r.Clipped > 0.01);
        Assert.True(r.InputDb > -6);
    }

    private static void Add(NoiseTrace t, double seconds, double db)
    {
        for (int i = 0; i < Math.Round(seconds / 0.1); i++) t.Add(new(DateTime.UnixEpoch, db + 0.004 * (i % 2 * 2 - 1), 0.1, 0, -30, 0));
    }

    [Fact]
    public void Trace_ZeroMaximumAndTrend()
    {
        var t = new NoiseTrace();
        Add(t, 3, -40);
        Assert.Equal(0, t.DeltaDb, 0.01);
        Assert.Equal(0, t.Trend);
        Add(t, 0.8, -39);
        Assert.Equal(1, t.Trend);
        Add(t, 8, -39);
        Assert.Equal(0, t.Trend);
        Assert.Equal(1, t.DeltaDb, 0.01);
        Add(t, 0.8, -39.5);
        Assert.Equal(-1, t.Trend);
        Add(t, 8, -39.5);
        Assert.Equal(0.5, t.DeltaDb, 0.01);
        Assert.Equal(1, t.MaxDb - t.ZeroDb, 0.01);
        t.Zero();
        Assert.Equal(0, t.DeltaDb, 1e-9);
        Assert.Equal(t.LevelDb, t.MaxDb, 1e-9);
    }

    [Fact]
    public void Trace_AveragesPowersNotDecibels()
    {
        var t = new NoiseTrace { Speed = NoiseSpeed.All[2] };
        for (int i = 0; i < 400; i++) t.Add(new(DateTime.UnixEpoch, i % 2 == 0 ? -40 : -30, 0.1, 0, -30, 0));
        Assert.Equal(10 * Math.Log10((1e-4 + 1e-3) / 2), t.LevelDb, 0.1);
    }
}
