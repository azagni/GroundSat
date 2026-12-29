// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Astro;
using GroundSat.Core.Geo;

namespace GroundSat.Core.Tests;

public class BodyTrackTests
{
    private static readonly GeoPoint Milano = new(45.4642, 9.19, 0.12);
    private static readonly DateTime Midnight = new(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Sun_WinterDayInMilan()
    {
        var e = BodyTrack.Next(false, Midnight, Milano);
        Assert.InRange(e.Rise!.Value.TimeOfDay.TotalHours, 7.0, 7.25);        // almanacco 08:03 locali, con rifrazione e lembo
        Assert.InRange(e.Top!.Value.TimeOfDay.TotalHours, 11.35, 11.5);
        Assert.InRange(e.Set!.Value.TimeOfDay.TotalHours, 15.6, 15.85);
        Assert.InRange(e.TopElDeg, 21.1, 21.7);
        Assert.InRange(BodyTrack.Look(false, e.Top.Value, Milano).AzDeg, 179.5, 180.5);
    }

    [Fact]
    public void Moon_EventsAreWhereTheElevationSays()
    {
        for (int day = 0; day < 30; day++)
        {
            var t = Midnight.AddDays(day);
            var e = BodyTrack.Next(true, t, Milano);
            Assert.True(e.Rise is not null && e.Set is not null && e.Top is not null);
            Assert.InRange(BodyTrack.Look(true, e.Rise!.Value, Milano).ElDeg, -0.01, 0.01);
            Assert.InRange(BodyTrack.Look(true, e.Set!.Value, Milano).ElDeg, -0.01, 0.01);
            Assert.True(BodyTrack.Look(true, e.Rise.Value.AddMinutes(5), Milano).ElDeg > 0);
            Assert.True(BodyTrack.Look(true, e.Set.Value.AddMinutes(5), Milano).ElDeg < 0);
            Assert.True(e.TopElDeg > BodyTrack.Look(true, e.Top!.Value.AddMinutes(8), Milano).ElDeg);
            Assert.True(e.TopElDeg > BodyTrack.Look(true, e.Top.Value.AddMinutes(-8), Milano).ElDeg);
        }
    }

    [Fact]
    public void PolarNight_HasNoSunrise()
    {
        var e = BodyTrack.Next(false, Midnight, new GeoPoint(78.2, 15.6));
        Assert.True(e.Rise is null && e.Set is null);
        Assert.True(e.TopElDeg < 0);
    }
}
