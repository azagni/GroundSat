// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Geo;
using GroundSat.Core.Orbit;
using GroundSat.Core.Tracking;
using Xunit;

namespace GroundSat.Core.Tests;

public class BandWatchTests
{
    private static readonly GeoPoint Milano = new(45.4642, 9.19, 0.12);
    private static readonly TrackedSatellite Iss = new(Tle.Parse(
        "1 25544U 98067A   08264.51782528 -.00002182  00000-0 -11606-4 0  2927",
        "2 25544  51.6416 247.4627 0006703 130.5360 325.0288 15.72125391563537", "ISS"));
    private static readonly SatPass Pass = PassPredictor.Predict(Iss, Milano, new DateTime(2008, 9, 20, 13, 0, 0, DateTimeKind.Utc), TimeSpan.FromDays(1))
        .First(p => p.MaxElDeg > 30);

    private static TransmitterDb Db(params Transmitter[] tx)
    {
        var db = new TransmitterDb("", "");
        db.Build(tx, []);
        return db;
    }

    private static Transmitter Tx(double low, double? high = null, string status = "active", string mode = "FM") =>
        new() { Uuid = $"{low}{mode}", NoradId = 25544, DownlinkLow = low, DownlinkHigh = high, Status = status, Mode = mode };

    private static List<BandSignal> At(TransmitterDb db, DateTime utc, params string[] bands) =>
        BandWatch.Signals(BandWatch.Find([Iss], db, Milano, utc, TimeSpan.FromMinutes(75)), bands, Milano, utc);

    [Theory]
    [InlineData(-59.5, Arrival.Hour)]
    [InlineData(-10.5, Arrival.Hour)]
    [InlineData(-9.5, Arrival.Soon)]
    [InlineData(-0.1, Arrival.Soon)]
    [InlineData(0.1, Arrival.InView)]
    public void Arrival_FollowsTheTimeToAos(double minutes, Arrival expected) =>
        Assert.Equal(expected, Assert.Single(At(Db(Tx(437.8e6)), Pass.Aos.AddMinutes(minutes))).Arrival);

    [Fact]
    public void OverAnHourAway_OrAfterLos_IsNotShown()
    {
        var db = Db(Tx(437.8e6));
        Assert.DoesNotContain(At(db, Pass.Aos.AddMinutes(-61)), s => s.Pass.Aos == Pass.Aos);
        var seen = BandWatch.Find([Iss], db, Milano, Pass.Aos.AddMinutes(-5), TimeSpan.FromMinutes(75));
        Assert.Empty(BandWatch.Signals(seen, [], Milano, Pass.Los.AddSeconds(5)));
    }

    [Fact]
    public void InView_UsesTheDopplerOfNow_AndBeforeAos_TheOneOfAos()
    {
        var db = Db(Tx(437.8e6));
        double At0(DateTime u) => Doppler.Downlink(437.8e6, Iss.Compute(u, Milano)!.Look.RangeRateKmS);
        var late = Pass.Los.AddMinutes(-1);
        Assert.Equal(At0(late), Assert.Single(At(db, late)).LowHz, 0);
        Assert.InRange(At0(late), 437.79e6, 437.8e6 - 5000);
        double before = Assert.Single(At(db, Pass.Aos.AddMinutes(-30))).LowHz;
        Assert.Equal(At0(Pass.Aos), before, 0);
        Assert.True(before > 437.8e6 + 5000);
    }

    [Fact]
    public void OnlyActiveTransmitters_OfTheChosenBands()
    {
        var db = Db(Tx(145.8e6), Tx(437.8e6), Tx(436e6, status: "inactive"));
        var t = Pass.Aos.AddMinutes(1);
        Assert.Equal(2, At(db, t).Count);
        Assert.Equal(145.8e6, Assert.Single(At(db, t, "VHF")).Tx.DownlinkLow);
        Assert.Equal(437.8e6, Assert.Single(At(db, t, "UHF")).Tx.DownlinkLow);
        Assert.Empty(At(db, t, "X"));
    }

    [Fact]
    public void SameFrequencyInTwoModes_IsOneLine_AndATransponderKeepsItsWidth()
    {
        var t = Pass.Aos.AddMinutes(1);
        Assert.Single(At(Db(Tx(437.8e6), Tx(437.8e6, mode: "SSTV")), t));
        var narrow = Tx(437.8e6, mode: "AFSK");
        narrow.Type = "Transponder";                       // KOSEN-1: transponder con una sola frequenza
        Assert.Single(At(Db(Tx(437.8e6), narrow), t));
        var s = Assert.Single(At(Db(Tx(435.61e6, 435.64e6)), t));
        Assert.InRange(s.HighHz - s.LowHz, 29_999, 30_001);          // il Doppler la allarga di meno di 1 Hz
    }

    [Fact]
    public void OldElements_AreIgnored() =>
        Assert.Empty(BandWatch.Find([Iss], Db(Tx(437.8e6)), Milano, new DateTime(2008, 11, 1, 0, 0, 0, DateTimeKind.Utc), TimeSpan.FromHours(6)));
}
