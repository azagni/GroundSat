// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Measure;

namespace GroundSat.Core.Tests;

public class AutoLevelTests
{
    private static (int Step, int Changes) Run(int start, Func<int, double> level, double target = -30)
    {
        var a = new AutoLevel(target, start);
        int changes = 0;
        for (int i = 0; i < 40 && !a.Done; i++)
        {
            double db = level(a.Step);
            if (a.Add(Math.Min(db, -3), db > -10 ? 0.01 : 0)) changes++;
        }
        Assert.True(a.Done);
        return (a.Step, changes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(14)]
    [InlineData(21)]
    public void ReachesTheTargetFromAnyStep(int start)
    {
        foreach (double slope in new[] { 1.2, 2.5, 3.8 })
        {
            double Level(int s) => -30 + slope * (s - 11);
            var (step, changes) = Run(start, Level);
            Assert.InRange(Level(step), -30 - 4, -30 + 4);
            Assert.InRange(changes, 0, 8);
        }
    }

    [Fact]
    public void StopsAtTheEndsOfTheRange()
    {
        Assert.Equal(21, Run(14, s => -80 + s).Step);
        Assert.Equal(0, Run(14, s => -8 + s * 0.1).Step);
    }

    [Fact]
    public void BetweenTwoCoarseStepsTakesTheLower()
    {
        Assert.Equal(9, Run(14, s => s >= 10 ? -20 : -40).Step);
    }

    [Fact]
    public void DoneDoesNotMoveAnyMore()
    {
        var a = new AutoLevel(-30, 12);
        Assert.False(a.Add(-31, 0));
        Assert.True(a.Done);
        Assert.False(a.Add(-10, 0.1));                       // il Sole nel lobo non cambia il guadagno
        Assert.Equal(12, a.Step);
    }
}
