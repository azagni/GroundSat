// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Geo;
using GroundSat.Core.Orbit;
using GroundSat.Core.Tracking;
using Xunit;

namespace GroundSat.Core.Tests;

public class DriftCurveTests
{
    private static readonly GeoPoint Milano = new(45.4642, 9.19, 0.12);

    [Fact]
    public void LeoPass_FallsFromPlusToMinus_CrossingNominalNearTca()
    {
        // ISS (elementi pubblici del 2008, gli stessi dei test dei passaggi)
        var sat = new TrackedSatellite(Tle.Parse(
            "1 25544U 98067A   08264.51782528 -.00002182  00000-0 -11606-4 0  2927",
            "2 25544  51.6416 247.4627 0006703 130.5360 325.0288 15.72125391563537", "ISS"));
        var passes = PassPredictor.Predict(sat, Milano, new DateTime(2008, 9, 20, 13, 0, 0, DateTimeKind.Utc), TimeSpan.FromDays(1));
        Assert.NotEmpty(passes);
        foreach (var p in passes)
        {
            var c = DriftCurve.Sample(p, Milano);
            Assert.Equal(161, c.Length);
            Assert.Equal(p.Aos, c[0].T);
            Assert.Equal(p.Los, c[^1].T);
            const double Hz = 145_800_000;
            Assert.InRange(c[0].ShiftHz(Hz), 500, 3600);        // 7,4 km/s al massimo: 3,6 kHz in 2 m
            Assert.InRange(c[^1].ShiftHz(Hz), -3600, -500);
            for (int i = 1; i < c.Length; i++) Assert.True(c[i].ShiftHz(Hz) < c[i - 1].ShiftHz(Hz));
            var zero = c.MinBy(q => Math.Abs(q.ShiftHz(Hz)));
            Assert.InRange((zero.T - p.Tca).TotalSeconds, -20, 20);
            var tca = DriftCurve.ClosestApproach(c, p, Milano)!.Value;
            Assert.InRange((tca.T - zero.T).TotalSeconds, -10, 10);
            Assert.Equal(0, sat.Compute(tca.T, Milano)!.Look.RangeRateKmS, 3);      // meno di 1 m/s: mezzo hertz in 2 m
            Assert.True(sat.Compute(tca.T.AddSeconds(-5), Milano)!.Look.RangeKm > tca.RangeKm);
            Assert.True(sat.Compute(tca.T.AddSeconds(5), Milano)!.Look.RangeKm > tca.RangeKm);
            Assert.Null(DriftCurve.ClosestApproach(c.Take(20).ToArray(), p, Milano));   // solo l'inizio: nessun minimo
            Assert.Equal(3 * c[0].ShiftHz(Hz), c[0].ShiftHz(3 * Hz), 3);   // proporzionale alla frequenza
        }
    }

    [Theory]
    [InlineData(10_000, 3, 5000)]
    [InlineData(3_600, 2, 2000)]
    [InlineData(6_000, 3, 2000)]
    [InlineData(1, 2, 0.5)]
    [InlineData(9_500, 1, 10_000)]
    public void NiceStep_Is125(double range, int ticks, double expected) =>
        Assert.Equal(expected, DriftCurve.NiceStep(range, ticks), 9);
}
