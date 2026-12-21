// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Decoders;
using GroundSat.Core.Geo;
using GroundSat.Core.Orbit;
using GroundSat.Core.Tracking;
using Xunit;

namespace GroundSat.Core.Tests;

public class TestSatelliteTests
{
    private static readonly GeoPoint Milano = new(45.4642, 9.19, 0.12);

    [Fact]
    public void Geostationary_OverQth_AlwaysInView_NoDoppler()
    {
        var t0 = new DateTime(2026, 12, 21, 13, 0, 0, DateTimeKind.Utc);
        var tle = TestSatellite.Geostationary(Milano.LonDeg, t0);
        Assert.True(Tle.ChecksumOk(tle.Line1), tle.Line1);
        Assert.True(Tle.ChecksumOk(tle.Line2), tle.Line2);
        var sat = new TrackedSatellite(tle);
        Assert.Equal(TestSatellite.NoradId, sat.NoradId);
        foreach (double h in new[] { 0.0, 6, 24, 72 })
        {
            var s = sat.Compute(t0.AddHours(h), Milano)!;
            Assert.InRange(s.SubPoint.LonDeg, Milano.LonDeg - 0.5, Milano.LonDeg + 0.5);
            Assert.InRange(s.SubPoint.LatDeg, -0.5, 0.5);
            Assert.InRange(s.Look.ElDeg, 37, 39);                    // GEO visto da 45,5° N sullo stesso meridiano
            Assert.InRange(s.Look.AzDeg, 179, 181);
            Assert.InRange(Math.Abs(s.DopplerHz(TestSatellite.AprsHz)), 0, 2);
        }
        var passes = PassPredictor.Predict(sat, Milano, t0, TimeSpan.FromHours(24));
        Assert.Single(passes);
    }

    [Fact]
    public void Transmitter_IsAprsFm_AndPicksAx25()
    {
        var tx = TestSatellite.AprsTransmitter();
        Assert.Equal(144_800_000, tx.DownlinkHz);
        Assert.Equal(TestSatellite.NoradId, tx.NoradId);
        Assert.Equal(GroundSat.Core.Cat.CatMode.Fm, GroundSat.Core.Cat.CatModes.FromSatnogs(tx.Mode));
        Assert.Equal(DecoderCatalog.Ax25Afsk1200, DecoderCatalog.ForMode(tx.Mode, tx.Baud).Name);
        Assert.Equal(DecoderCatalog.Ax25G3ruh9600, DecoderCatalog.ForMode("APRS", 9600).Name);
        Assert.Equal(DecoderCatalog.Ax25Afsk1200, DecoderCatalog.ForMode("APRS", null).Name);
    }

    [Fact]
    public void Builtin_InTransmitterDb_UserCanOverride()
    {
        var db = new TransmitterDb(Path.GetTempFileName(), Path.GetTempFileName());
        db.Builtin.Add(TestSatellite.AprsTransmitter());
        db.Build([], []);
        Assert.Single(db.ForSatellite(TestSatellite.NoradId));
        var mine = TestSatellite.AprsTransmitter();
        mine.DownlinkLow = 144_390_000;
        db.Build([], [mine]);
        Assert.Equal(144_390_000, db.ForSatellite(TestSatellite.NoradId)[0].DownlinkHz);
    }
}
