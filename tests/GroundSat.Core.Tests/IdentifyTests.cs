// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Geo;
using GroundSat.Core.Orbit;
using GroundSat.Core.Tracking;
using Xunit;

namespace GroundSat.Core.Tests;

public class IdentifyTests
{
    private const string L1 = "1 25544U 98067A   08264.51782528 -.00002182  00000-0 -11606-4 0  2927";
    private const string L2 = "2 25544  51.6416 247.4627 0006703 130.5360 325.0288 15.72125391563537";
    private static readonly GeoPoint Milano = new(45.4642, 9.19, 0.12);

    /// <summary>Un altro satellite: orbita della ISS con numero, anomalia media e nodo cambiati.</summary>
    private static TrackedSatellite Sat(int id, string name, string ma, string node = "247.4627")
    {
        string num = Tle.NumberToAlpha5(id)!;
        return new(Tle.Parse(Tle.WithNumber(L1, num), Tle.WithNumber(L2.Replace("325.0288", ma).Replace("247.4627", node), num), name));
    }

    private static readonly TrackedSatellite A = Sat(25544, "A", "325.0288"), B = Sat(90001, "B", "322.0288"), C = Sat(90002, "C", "145.0288");

    private static TransmitterDb Db(params (int Sat, double Hz, string Status)[] tx)
    {
        var db = new TransmitterDb("", "");
        db.Build(tx.Select((t, i) => new Transmitter { Uuid = "u" + i, NoradId = t.Sat, DownlinkLow = t.Hz, Status = t.Status }), []);
        return db;
    }

    private static SatPass Pass() => PassPredictor.Predict(A, Milano, new DateTime(2008, 9, 20, 13, 0, 0, DateTimeKind.Utc), TimeSpan.FromDays(1))
        .First(p => p.MaxElDeg > 30);

    private static List<(DateTime, double)> Track(TrackedSatellite s, double hz, DateTime from, int seconds, double offset, double delay)
    {
        var rnd = new Random(1);
        return Enumerable.Range(0, seconds).Select(k => from.AddSeconds(k)).Select(t =>
            (t, Doppler.Downlink(hz, s.Compute(t.AddSeconds(-delay), Milano)!.Look.RangeRateKmS) + offset + (rnd.NextDouble() - 0.5) * 20)).ToList();
    }

    [Fact]
    public void TimeAndFrequency_FindTheSatelliteInView()
    {
        var p = Pass();
        var t = p.Aos.AddMinutes(2);
        double hz = Doppler.Downlink(437_500_000, A.Compute(t, Milano)!.Look.RangeRateKmS) + 900;
        var db = Db((25544, 437_500_000, "active"), (90002, 437_500_000, "active"));
        var r = Assert.Single(SatIdentifier.Find([A, C], db, Milano, t, hz));       // C è dall'altra parte della Terra
        Assert.Equal("A", r.Satellite.Name);
        Assert.Equal(900, r.DiffHz, 1.0);
        Assert.Equal(IdVerdict.Likely, r.Verdict);
        Assert.True(double.IsNaN(r.ShapeHz));
        Assert.Empty(SatIdentifier.Find([A, C], db, Milano, t, hz + 30_000));       // altra frequenza
        Assert.Empty(SatIdentifier.Find([A, C], db, Milano, p.Los.AddMinutes(10), hz));
        Assert.Empty(SatIdentifier.Find([A, C], db, Milano, t.AddDays(60), hz));    // TLE troppo vecchi
        // dato per spento: resta in elenco, ma improbabile
        Assert.Equal(IdVerdict.Weak, Assert.Single(SatIdentifier.Find([A], Db((25544, 437_500_000, "inactive")), Milano, t, hz)).Verdict);
    }

    [Fact]
    public void Track_SeparatesTwoSatellitesOnTheSameFrequency()
    {
        // B segue A di 45 s sulla stessa orbita e trasmette sulla stessa frequenza
        var p = Pass();
        var db = Db((25544, 437_500_000, "active"), (90001, 437_500_000, "active"));
        foreach (var (truth, other) in new[] { (A, "B"), (B, "A") })
        {
            var track = Track(truth, 437_500_000, p.Aos.AddMinutes(3), 180, 1200, 0.8);
            var r = SatIdentifier.Find([A, B], db, Milano, track);
            Assert.Equal(truth.Name, r[0].Satellite.Name);
            Assert.Equal(IdVerdict.Strong, r[0].Verdict);
            Assert.Equal(1200, r[0].DiffHz, 60.0);
            Assert.InRange(r[0].DelayS, 0.3, 1.3);
            Assert.InRange(r[0].ShapeHz, 0, 12);
            Assert.All(r.Skip(1), x => Assert.Equal(IdVerdict.Weak, x.Verdict));
            // il satellite vero non è in archivio: l'altro non deve passare per certo
            Assert.DoesNotContain(SatIdentifier.Find(new[] { A, B }.Where(s => s != truth), db, Milano, track), x => x.Verdict == IdVerdict.Strong);
        }
        // attorno al TCA bastano 100 s, ma non 60 s
        var one = Db((25544, 437_500_000, "active"));
        Assert.Equal(IdVerdict.Strong, SatIdentifier.Find([A], one, Milano, Track(A, 437_500_000, p.Tca.AddSeconds(-50), 101, 1200, 0.8))[0].Verdict);
        Assert.Equal(IdVerdict.Likely, SatIdentifier.Find([A], one, Milano, Track(A, 437_500_000, p.Tca.AddSeconds(-30), 61, 1200, 0.8))[0].Verdict);
        // un segnale terrestre, fermo
        var still = Enumerable.Range(0, 180).Select(k => (p.Tca.AddSeconds(k - 90), 437_500_000.0)).ToList();
        Assert.DoesNotContain(SatIdentifier.Find([A, B], db, Milano, still), x => x.Verdict == IdVerdict.Strong);
        Assert.Empty(SatIdentifier.Find([A, B], db, Milano, []));
    }

    [Fact]
    public void Orbit_FindsTheSatelliteWhenItsFrequencyIsUnknown()
    {
        var p = Pass();
        var track = Track(A, 437_500_000, p.Tca.AddSeconds(-90), 181, 1200, 0.8);
        // in catalogo A trasmette altrove: la ricerca normale non trova niente
        var wrong = Db((25544, 145_800_000, "active"));
        Assert.Empty(SatIdentifier.Find([A, B, C], wrong, Milano, track));
        var r = Assert.Single(SatIdentifier.FindByOrbit([A, B, C], Milano, track, []));
        Assert.Equal("A", r.Satellite.Name);
        Assert.True(r.OrbitOnly);
        Assert.Equal(IdVerdict.Likely, r.Verdict);                                  // mai «Strong»
        Assert.Equal(437_501_200, r.Tx.DownlinkLow!.Value, 60.0);
        // B è sulla frequenza ascoltata ma con un'altra curva: non basta a fermare la ricerca
        var known = SatIdentifier.Find([A, B, C], Db((90001, 437_500_000, "active")), Milano, track);
        Assert.Equal("B", Assert.Single(known).Satellite.Name);
        Assert.Equal("A", Assert.Single(SatIdentifier.FindByOrbit([A, B, C], Milano, track, known)).Satellite.Name);
        // la frequenza giusta è nota: la riserva non serve
        Assert.Empty(SatIdentifier.FindByOrbit([A, B, C], Milano, track, SatIdentifier.Find([A], Db((25544, 437_500_000, "active")), Milano, track)));
        // orbita sconosciuta, traccia corta, segnale fermo
        Assert.Empty(SatIdentifier.FindByOrbit([B, C], Milano, track, []));
        Assert.Empty(SatIdentifier.FindByOrbit([A], Milano, track.Take(60).ToList(), []));
        Assert.Empty(SatIdentifier.FindByOrbit([A], Milano, track.Select(x => (x.Item1, 437_500_000.0)).ToList(), []));
        // lo stesso oggetto con due numeri: possibili tutti e due
        var twin = SatIdentifier.FindByOrbit([A, Sat(90003, "A2", "325.0288")], Milano, track, []);
        Assert.Equal(2, twin.Count);
        Assert.All(twin, x => Assert.Equal(IdVerdict.Possible, x.Verdict));
    }

    [Theory]
    [InlineData("CW", "Beacon", true)]
    [InlineData("BPSK", "BPSK CW carrier", true)]
    [InlineData("USB", "carrier wave", true)]
    [InlineData("FM", "CW Beacon (F2A)", false)]
    [InlineData("BPSK", "BPSK with residual carrier", false)]
    public void Carrier_IsRecognized(string mode, string description, bool expected) =>
        Assert.Equal(expected, new Transmitter { Mode = mode, Description = description }.IsCarrier);

    [Theory]
    [InlineData("21:34", "2026-12-23 21:34:00")]            // passato più vicino: ieri sera
    [InlineData("8.05.10", "2026-12-24 08:05:10")]
    [InlineData("23/12 21:34", "2026-12-23 21:34:00")]
    [InlineData("31/12 10:00", "2025-12-31 10:00:00")]
    [InlineData(" 1/2/2026  3:04:05 ", "2026-02-01 03:04:05")]
    [InlineData("29/2/2024 1:00", "2024-02-29 01:00:00")]
    [InlineData("25:00", null)]
    [InlineData("ieri", null)]
    [InlineData("", null)]
    public void HeardTime_Parses(string text, string? expected)
    {
        bool ok = HeardTime.TryParse(text, new DateTime(2026, 12, 24, 9, 0, 0), out var t);
        Assert.Equal(expected is not null, ok);
        if (ok) Assert.Equal(expected, t.ToString("yyyy-MM-dd HH:mm:ss"));
    }

    [Fact]
    public void Satnogs_UsesItsOwnNumbersAndNames()
    {
        string tle = $$"""[{"tle0":"0 OBJECT BC","tle1":"{{L1}}","tle2":"{{L2}}","sat_id":"X","norad_cat_id":98630},{"tle0":"0 ISS","tle1":"{{L1}}","tle2":"{{L2}}","sat_id":"Y","norad_cat_id":25544},{"tle0":"0 VIA","tle1":"{{L1}}","tle2":"{{L2}}","sat_id":"Z","norad_cat_id":101157},{"tle0":"0 GIU","tle1":"{{L1}}","tle2":"{{L2}}","sat_id":"W","norad_cat_id":777}]""";
        string sats = """[{"sat_id":"X","name":"HYVRID","status":"in orbit"},{"sat_id":"W","name":"GIU","status":"re-entered"}]""";
        var l = TleCatalog.ParseSatnogs(tle, sats);
        Assert.Equal(["HYVRID", "ISS", "VIA"], l.Select(t => t.Name));
        Assert.All(l, t => Assert.True(Tle.ChecksumOk(t.Line1) && Tle.ChecksumOk(t.Line2)));
        var cat = new TleCatalog("");
        cat.Merge(TleCatalog.ParseText("ISS (ZARYA)\n" + L1 + "\n" + L2));
        cat.Merge(l, keepNames: true);
        Assert.Equal("ISS (ZARYA)", cat.Find(25544)!.Name);
        Assert.Equal("HYVRID", cat.Find(98630)!.Name);
        Assert.Equal("VIA", cat.Find(101157)!.Name);         // Alpha-5
        // il catalogo salvato e riletto è lo stesso
        Assert.Equal(cat.Find(101157)!.Tle.Line1, TleCatalog.ParseText("VIA\n" + cat.Find(101157)!.Tle.Line1 + "\n" + cat.Find(101157)!.Tle.Line2)[0].Line1);
    }
}
