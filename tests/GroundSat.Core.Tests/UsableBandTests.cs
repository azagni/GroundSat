// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;

namespace GroundSat.Core.Tests;

public class UsableBandTests
{
    /// <summary>Rumore piatto entro ±flat, poi in discesa di slope dB per centesimo di banda, sopra un fondo piatto a −90 dB.</summary>
    private static double[] Shape(double topDb, double lo, double hi, double slope, int seed, bool carriers = false)
    {
        var rnd = new Random(seed);
        var u = new UsableBand();
        for (int r = 0; r < 60; r++)
        {
            var row = new float[8192];
            for (int i = 0; i < row.Length; i++)
            {
                double x = (i - 4096) / 8192.0, over = Math.Max(0, Math.Max(lo - x, x - hi)) * 100;
                double p = Math.Pow(10, (topDb - slope * over) / 10) + 1e-9;
                row[i] = (float)(10 * Math.Log10(p) + 3 * (rnd.NextDouble() - 0.5));
                if (carriers && i % 700 < 8 || Math.Abs(i - 4096) < 6) row[i] = -30;
            }
            u.Add(row);
        }
        Assert.Equal(60, u.Rows);
        return u.Profile();
    }

    [Fact]
    public void FilterSlopeEndsTheBand()
    {
        // 25 dB sopra il fondo: 1 dB di perdita quando ne restano circa 6, cioè 19 dB più giù
        var r = UsableBand.Evaluate(Shape(-65, -0.30, 0.25, 3, 1, true), Shape(-120, -0.3, 0.25, 3, 2))!.Value;
        Assert.InRange(r.Below, 0.33, 0.39);
        Assert.InRange(r.Above, 0.28, 0.34);
    }

    [Fact]
    public void FlatBandStopsAtTheAliasLimit()
    {
        var r = UsableBand.Evaluate(Shape(-65, -0.5, 0.5, 0, 3), Shape(-120, -0.5, 0.5, 0, 4))!.Value;
        Assert.InRange(r.Below, 0.4199, 0.4201);
        Assert.InRange(r.Above, 0.4199, 0.4201);
    }

    [Fact]
    public void ResidualNoiseAtMinimumGainIsNotTheFloor()
    {
        var r = UsableBand.Evaluate(Shape(-65, -0.30, 0.25, 3, 5), Shape(-84, -0.30, 0.25, 3, 6))!.Value;
        Assert.InRange(r.Below, 0.32, 0.39);
        Assert.InRange(r.Above, 0.27, 0.34);
    }

    [Fact]
    public void TooLittleGainGivesNoAnswer()
    {
        Assert.True(UsableBand.Evaluate(Shape(-91, -0.3, 0.3, 3, 7), Shape(-120, -0.3, 0.3, 3, 8)) is null);
        Assert.True(UsableBand.Evaluate([], []) is null);
    }
}
