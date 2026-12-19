// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Astro;
using GroundSat.Core.Geo;
using GroundSat.Core.Orbit;
using GroundSat.Core.Tracking;

namespace GroundSat.Core.Tests;

public class GeoAstroTests
{
    // ISS, TLE d'esempio (epoca 2008), usato solo come orbita LEO realistica
    private const string IssL1 = "1 25544U 98067A   08264.51782528 -.00002182  00000-0 -11606-4 0  2927";
    private const string IssL2 = "2 25544  51.6416 247.4627 0006703 130.5360 325.0288 15.72125391563537";

    [Theory]
    [InlineData(45.4642, 9.19, "JN45ol")]
    [InlineData(-33.8688, 151.2093, "QF56od")]
    [InlineData(40.7128, -74.0060, "FN20xr")]
    [InlineData(0.0, 0.0, "JJ00aa")]
    public void Maidenhead_FromPoint(double lat, double lon, string expected) =>
        Assert.Equal(expected, Maidenhead.FromPoint(lat, lon));

    [Fact]
    public void Maidenhead_RoundTrip()
    {
        Assert.True(Maidenhead.TryToPoint("JN45ol", out double lat, out double lon));
        Assert.Equal("JN45ol", Maidenhead.FromPoint(lat, lon));
        Assert.Equal("JN45", Maidenhead.FromPoint(lat, lon, 4));
        Assert.Equal("JN45ol21", Maidenhead.FromPoint(45.4642, 9.19, 8));
        Assert.False(Maidenhead.TryToPoint("ZZ99", out _, out _));
        Assert.False(Maidenhead.TryToPoint("JN4", out _, out _));
    }

    [Theory]
    [InlineData(45.0, 9.0, 0.150)]
    [InlineData(-89.9, 170.0, 3.0)]
    [InlineData(0.0, -179.5, 0.0)]
    [InlineData(89.99, 0.0, 400.0)]
    public void Geodetic_EcefRoundTrip(double lat, double lon, double alt)
    {
        var p = Geodesy.FromEcef(Geodesy.ToEcef(new GeoPoint(lat, lon, alt)));
        Assert.Equal(lat, p.LatDeg, 9);
        Assert.Equal(lon, p.LonDeg, 9);
        Assert.Equal(alt, p.AltKm, 6);
    }

    [Fact]
    public void Look_ObjectAtZenithAndNorth()
    {
        var obs = new GeoPoint(45, 9, 0.1);
        var up = Geodesy.ToEcef(obs with { AltKm = 500 });
        var la = Geodesy.Look(obs, up, new Vec3(0, 0, 0));
        Assert.Equal(90, la.ElDeg, 6);
        Assert.Equal(499.9, la.RangeKm, 6);

        // un punto poco più a nord, alla stessa quota: azimut 0°, elevazione quasi 0
        var north = Geodesy.ToEcef(new GeoPoint(45.01, 9, 0.1));
        var ln = Geodesy.Look(obs, north, new Vec3(0, 0, 0));
        Assert.True(ln.AzDeg < 0.01 || ln.AzDeg > 359.99, $"az {ln.AzDeg}");
        Assert.InRange(ln.ElDeg, -0.01, 0.0);
    }

    [Fact]
    public void RangeRate_MatchesNumericalDerivative()
    {
        var sat = new TrackedSatellite(Tle.Parse(IssL1, IssL2, "ISS"));
        var obs = new GeoPoint(45.4642, 9.19, 0.12);
        var t = new DateTime(2008, 9, 20, 12, 0, 0, DateTimeKind.Utc);
        for (int k = 0; k < 90; k++, t = t.AddMinutes(1))
        {
            var s = sat.Compute(t, obs)!;
            var s1 = sat.Compute(t.AddSeconds(-0.5), obs)!;
            var s2 = sat.Compute(t.AddSeconds(0.5), obs)!;
            double numeric = s2.Look.RangeKm - s1.Look.RangeKm;
            Assert.Equal(numeric, s.Look.RangeRateKmS, 3); // < 1 m/s
            Assert.InRange(s.SubPoint.AltKm, 330, 380);
            Assert.InRange(s.VelocityKmS, 7.6, 7.8);
        }
    }

    [Fact]
    public void Sun_MeeusExample25a()
    {
        // Meeus, Astronomical Algorithms, es. 25.a: 13/10/1992 0h TD, α = 198,38083°, δ = −7,78507°
        var sun = SunMoon.Sun(2448908.5);
        Assert.Equal(198.38083, sun.RaDeg, 1);
        Assert.Equal(-7.78507, sun.DecDeg, 1);
        Assert.InRange(sun.DistanceKm, 0.99766 * 149597870.7 - 5000, 0.99766 * 149597870.7 + 5000);
    }

    [Fact]
    public void Moon_MeeusExample47a()
    {
        // Meeus es. 47.a: 12/04/1992 0h TD, α = 134,688470°, δ = 13,768368°, Δ = 368409,7 km
        var moon = SunMoon.Moon(2448724.5);
        Assert.InRange(moon.RaDeg, 134.688 - 0.5, 134.688 + 0.5);
        Assert.InRange(moon.DecDeg, 13.768 - 0.5, 13.768 + 0.5);
        Assert.InRange(moon.DistanceKm, 368410 - 1000, 368410 + 1000);
    }

    [Fact]
    public void Footprint_IssAndPoleCrossing()
    {
        // ISS a ~400 km: raggio al suolo ~2270 km all'orizzonte
        Assert.InRange(GreatCircle.FootprintRadiusKm(400), 2200, 2320);
        Assert.True(GreatCircle.FootprintRadiusKm(400, 10) < GreatCircle.FootprintRadiusKm(400));

        // footprint che contiene il polo nord: le longitudini srotolate coprono 360°
        var pts = GreatCircle.FootprintOutline(new GeoPoint(80, 170), 2500);
        double span = pts.Max(p => p.LonDeg) - pts.Min(p => p.LonDeg);
        Assert.True(span > 359, $"span {span}");
        for (int i = 1; i < pts.Length; i++)
            Assert.True(Math.Abs(pts[i].LonDeg - pts[i - 1].LonDeg) < 90);
    }

    [Fact]
    public void Eclipse_Geometry()
    {
        var sunDir = new Vec3(1.5e8, 0, 0);
        Assert.True(SunMoon.InEclipse(new Vec3(-7000, 0, 0), sunDir));
        Assert.False(SunMoon.InEclipse(new Vec3(7000, 0, 0), sunDir));
        Assert.False(SunMoon.InEclipse(new Vec3(-7000, 0, 7000), sunDir));
    }

    [Fact]
    public void Alpha5()
    {
        Assert.Equal(25544, Tle.Alpha5ToNumber("25544"));
        Assert.Equal(100001, Tle.Alpha5ToNumber("A0001"));
        Assert.Equal(180000, Tle.Alpha5ToNumber("J0000")); // J = 18 (I saltata)
        Assert.Equal(339999, Tle.Alpha5ToNumber("Z9999"));
        Assert.Equal(-1, Tle.Alpha5ToNumber("I0000"));
    }

    [Fact]
    public void Passes_AosLosAtHorizonAndPeakIsMaximum()
    {
        var sat = new TrackedSatellite(Tle.Parse(IssL1, IssL2, "ISS"));
        var obs = new GeoPoint(45.4642, 9.19, 0.12);
        var from = new DateTime(2008, 9, 20, 0, 0, 0, DateTimeKind.Utc);
        var passes = PassPredictor.Predict(sat, obs, from, TimeSpan.FromDays(2));

        // l'ISS a 51,6° da 45° N si vede 6-8 volte al giorno sopra 0°
        Assert.InRange(passes.Count, 11, 16);
        DateTime prevLos = DateTime.MinValue;
        foreach (var p in passes)
        {
            Assert.InRange(sat.Elevation(p.Aos, obs), -0.05, 0.05);
            Assert.InRange(sat.Elevation(p.Los, obs), -0.05, 0.05);
            Assert.True(p.Aos < p.Tca && p.Tca < p.Los);
            Assert.InRange(p.Duration.TotalMinutes, 0.5, 12);
            Assert.True(p.MaxElDeg >= sat.Elevation(p.Tca.AddSeconds(-5), obs));
            Assert.True(p.MaxElDeg >= sat.Elevation(p.Tca.AddSeconds(5), obs));
            Assert.True(p.Aos > prevLos);
            prevLos = p.Los;
        }

        // nessun passaggio perso: tra un LOS e l'AOS seguente l'elevazione resta sotto zero
        for (int i = 0; i + 1 < passes.Count; i++)
            for (var t = passes[i].Los.AddSeconds(5); t < passes[i + 1].Aos.AddSeconds(-5); t = t.AddSeconds(5))
                Assert.True(sat.Elevation(t, obs) < 0, $"passaggio perso a {t:u}");
    }

    [Fact]
    public void Passes_InProgressAtStart()
    {
        var sat = new TrackedSatellite(Tle.Parse(IssL1, IssL2, "ISS"));
        var obs = new GeoPoint(45.4642, 9.19, 0.12);
        var first = PassPredictor.Predict(sat, obs, new DateTime(2008, 9, 20, 0, 0, 0, DateTimeKind.Utc), TimeSpan.FromDays(1))[0];
        var mid = first.Aos + (first.Los - first.Aos) / 2;
        var p = PassPredictor.Predict(sat, obs, mid, TimeSpan.FromHours(3))[0];
        Assert.True(p.IsActive(mid));
        Assert.Equal(first.Aos, p.Aos, TimeSpan.FromSeconds(1));
        Assert.Equal(first.Los, p.Los, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Catalog_ParsesNamedAndUnnamed()
    {
        string text = "ISS (ZARYA)\n" + IssL1 + "\n" + IssL2 + "\n\nRIGA SPURIA\n" + IssL1.Replace("2927", "2928") + "\n" + IssL2 + "\n";
        var list = TleCatalog.ParseText(text);
        Assert.Single(list); // la seconda ha checksum errato
        Assert.Equal("ISS (ZARYA)", list[0].Name);
    }
}
