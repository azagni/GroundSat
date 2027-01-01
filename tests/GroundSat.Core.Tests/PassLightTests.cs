// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Geo;
using GroundSat.Core.Orbit;
using GroundSat.Core.Tracking;
using Xunit;

namespace GroundSat.Core.Tests;

public class PassLightTests
{
    private static readonly GeoPoint Milano = new(45.4642, 9.19, 0.12);
    private static readonly TrackedSatellite Iss = new(Tle.Parse(
        "1 25544U 98067A   08264.51782528 -.00002182  00000-0 -11606-4 0  2927",
        "2 25544  51.6416 247.4627 0006703 130.5360 325.0288 15.72125391563537", "ISS"));
    private static readonly DateTime Day = new(2008, 9, 20, 0, 0, 0, DateTimeKind.Utc);

    private static List<(SatPass P, PassLight L)> Passes() =>
        PassPredictor.Predict(Iss, Milano, Day, TimeSpan.FromDays(10)).Select(p => (p, PassLight.Of(p))).ToList();

    [Fact]
    public void Shadow_agrees_with_the_state_second_by_second()
    {
        foreach (var (p, l) in Passes())
            for (var t = p.Aos; t < p.Los; t += TimeSpan.FromSeconds(5))
            {
                bool near = l.Shadow.Any(s => Math.Abs((s.From - t).TotalSeconds) < 2 || Math.Abs((s.To - t).TotalSeconds) < 2);
                if (!near) Assert.Equal(Iss.Compute(t, Milano)!.Eclipsed, l.IsDark(t));
            }
    }

    [Fact]
    public void Ten_days_hold_sunlit_dark_and_mixed_passes()
    {
        var all = Passes();
        Assert.Contains(all, x => x.L.AllSun && x.L.Change(x.P) is null && !x.L.DarkAtAos);
        Assert.Contains(all, x => x.L.SunS(x.P) < 1 && x.L.Change(x.P) is null && x.L.DarkAtAos);
        Assert.Contains(all, x => x.L.Change(x.P) is { } c && c > x.P.Aos && c < x.P.Los);
    }

    [Fact]
    public void The_change_is_the_moment_the_light_flips()
    {
        foreach (var (p, l) in Passes())
            if (l.Change(p) is { } c)
            {
                Assert.Equal(l.DarkAtAos, Iss.InEclipse(c.AddSeconds(-2)));
                Assert.Equal(!l.DarkAtAos, Iss.InEclipse(c.AddSeconds(2)));
            }
    }

    [Fact]
    public void Sun_and_shadow_add_up_to_the_pass()
    {
        foreach (var (p, l) in Passes())
            Assert.InRange(l.SunS(p), 0, p.Duration.TotalSeconds);
    }
}
