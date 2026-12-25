// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;
using Xunit;

namespace GroundSat.Core.Tests;

public class FixedSignalFilterTests
{
    private const int N = 8192;
    private const double Bin = 38.147, Centre = 436.5e6;
    private const float Noise = -100;
    private readonly Random _rnd = new(3);

    /// <summary>Riga di rumore con portanti larghe come il lobo della finestra (±4 righe).</summary>
    private float[] Row(params (double Bin, float Db)[] signals)
    {
        var r = new float[N];
        for (int i = 0; i < N; i++) r[i] = Noise + (float)(_rnd.NextDouble() * 6 - 3);
        foreach (var (bin, db) in signals)
            for (int d = -4; d <= 4; d++)
            {
                int i = (int)Math.Round(bin) + d;
                if (i >= 0 && i < N) r[i] = Math.Max(r[i], Noise + db - 2.5f * d * d + (float)_rnd.NextDouble());
            }
        return r;
    }

    private static float Peak(float[] r, double bin)
    {
        float m = float.MinValue;
        for (int i = (int)bin - 5; i <= (int)bin + 5; i++) m = Math.Max(m, r[i]);
        return m - Noise;
    }

    [Fact]
    public void FixedCarrierDisappears_DriftingOneAndPacketStay()
    {
        var f = new FixedSignalFilter();
        float[] y = [];
        double sat = 0;
        for (int k = 0; k < 25 * 90; k++)
        {
            sat = 6000 - 30.0 * k / 25 / Bin;                               // 30 Hz/s verso il basso
            bool packet = k % 250 < 25 || k == 25 * 90 - 1;                 // 1 s ogni 10
            y = f.Process(Row((1000, 40), (1500, 8), (sat, 15), (packet ? 2500 : -100, 20)), Centre, Bin);
        }
        Assert.InRange(Peak(y, 1000), -5, 8);
        Assert.InRange(Peak(y, 1500), -5, 8);
        Assert.InRange(Peak(y, sat), 14, 18);
        Assert.InRange(Peak(y, 2500), 19, 23);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(1, false)]
    public void SlowDrift_LimitIsSomeHertzPerSecond(double hzPerS, bool seen)
    {
        var f = new FixedSignalFilter();
        float[] y = [];
        double bin = 0;
        for (int k = 0; k < 25 * 80; k++) y = f.Process(Row((bin = 4000 - hzPerS * k / 25 / Bin, 15)), Centre, Bin);
        Assert.Equal(seen, Peak(y, bin) > 12);
    }

    [Fact]
    public void StrongerSignalOnAFixedCarrier_IsStillSeen()
    {
        var f = new FixedSignalFilter();
        for (int k = 0; k < 25 * 30; k++) f.Process(Row((1000, 15)), Centre, Bin);
        Assert.True(Peak(f.Process(Row((1000, 35)), Centre, Bin), 1000) > 12);
    }

    [Fact]
    public void BeforeWarmup_RowsPassUnchanged()
    {
        var f = new FixedSignalFilter();
        var r = Row((1000, 40));
        Assert.Same(r, f.Process(r, Centre, Bin));
        Assert.False(f.Ready);
    }

    [Fact]
    public void Retune_KeepsTheBackgroundOnItsFrequency()
    {
        var f = new FixedSignalFilter();
        for (int k = 0; k < 25 * 30; k++) f.Process(Row((3000, 40), (6000, 40)), Centre, Bin);
        var y = f.Process(Row((1000, 40), (4000, 40), (7900, 40)), Centre + 2000 * Bin, Bin);
        Assert.InRange(Peak(y, 1000), -5, 8);
        Assert.InRange(Peak(y, 4000), -5, 8);
        Assert.True(Peak(y, 7900) > 35);                                    // frequenza mai vista prima: ancora senza sfondo
        for (int k = 0; k < 25 * 30; k++) y = f.Process(Row((7900, 40)), Centre + 2000 * Bin, Bin);
        Assert.InRange(Peak(y, 7900), -5, 8);
    }

    [Fact]
    public void Averager_GivesOneRowEveryN_AndRestartsOnANewCentre()
    {
        var a = new RowAverager(3);
        Assert.Null(a.Add([0, -10], 1));
        Assert.Null(a.Add([0, -10], 1));
        Assert.Equal(0, a.Add([0, -10], 1)![0], 3);
        Assert.Null(a.Add([0, float.NaN], 1));
        Assert.Null(a.Add([5, 5], 2));
        Assert.Null(a.Add([5, 5], 2));
        Assert.Equal(5, a.Add([5, 5], 2)![1], 3);
    }
}
