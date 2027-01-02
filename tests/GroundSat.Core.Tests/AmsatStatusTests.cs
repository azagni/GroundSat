// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Tracking;
using Xunit;

namespace GroundSat.Core.Tests;

public class AmsatStatusTests
{
    private static readonly DateTime T = new(2027, 1, 2, 14, 0, 0, DateTimeKind.Utc);

    private const string Page = """
        {"data":[
          {"id":1,"name":"ISS_[SSTV]","norad_cat_id":25544,"observation_time":"2027-01-02T13:30:00Z","callsign":"X1YZ","report":"Heard","grid_square":"AA00"},
          {"id":2,"name":"ISS_[FM]","norad_cat_id":25544,"observation_time":"2027-01-02T12:00:00+00:00","callsign":"X1YZ","report":"Not Heard"},
          {"id":3,"name":"SO-127_[SSDV]","norad_cat_id":null,"observation_time":"2027-01-02T10:00:00Z","report":"Heard"},
          {"id":4,"name":"AO-73_[U/v]","norad_cat_id":39444,"observation_time":"2026-12-31T20:00:00Z","report":"Telemetry Only"},
          {"id":5,"name":"KNACKSAT-2_[VHF_Digi]","norad_cat_id":null,"observation_time":"2027-01-02T09:00:00Z","report":"Crew Active"},
          {"id":6,"name":"TEN-KOH2_[V/u]","norad_cat_id":68261,"observation_time":"2027-01-02T09:00:00Z","report":"Heard"},
          {"id":7,"name":"Ignoto_[FM]","norad_cat_id":null,"observation_time":"2027-01-02T09:00:00Z","report":"Heard"},
          {"id":8,"name":"ISS_[FM]","norad_cat_id":25544,"observation_time":"?","report":"Heard"}],
         "meta":{"count":8},"links":{"next":"https://status.amsat.org/api/v1/reports.php?cursor=abc"}}
        """;

    private static AmsatStatus Ready()
    {
        var a = new AmsatStatus("unused");
        a.Set(AmsatStatus.Parse(Page).Reports, T);
        a.Match([(25544, "ISS (ZARYA)"), (68446, "HADES-SA"), (39444, "FUNCUBE-1 (AO-73)"), (67683, "KNACKSAT-2"), (88780, "TEN-KOH 2"), (7530, "OSCAR 7 (AO-7)")]);
        return a;
    }

    [Fact]
    public void A_page_is_read_with_modes_and_next_link()
    {
        var (r, next) = AmsatStatus.Parse(Page);
        Assert.True(r.Count == 7);
        Assert.True(r[4] == new AmsatReport("KNACKSAT-2", "VHF Digi", null, new DateTime(2027, 1, 2, 9, 0, 0, DateTimeKind.Utc), AmsatKind.Heard), r[4].ToString());
        Assert.True(next == "https://status.amsat.org/api/v1/reports.php?cursor=abc", next ?? "null");
        Assert.True(AmsatStatus.Parse("""{"data":[],"links":{"next":null}}""").Next is null);
        Assert.True(AmsatStatus.Parse("""{"data":[],"links":{"next":"https://altrove.example/x"}}""").Next is null);
    }

    [Fact]
    public void Satellites_are_found_by_number_and_by_name()
    {
        var a = Ready();
        Assert.True(a.For(25544, T, 24).Kind == AmsatKind.Heard);
        Assert.True(a.For(68446, T, 24).Heard == 1);          // SO-127, nel catalogo HADES-SA
        Assert.True(a.For(67683, T, 24).Heard == 1);
        Assert.True(a.For(88780, T, 24).Heard == 1);          // numero non in catalogo: vale il nome
        Assert.True(a.For(7530, T, 24).Kind == AmsatKind.None);
    }

    [Fact]
    public void The_window_counts_and_modes_are_apart()
    {
        var a = Ready();
        var iss = a.For(25544, T, 24);
        Assert.True(iss.Modes.Count == 2 && iss.Modes[0].Mode == "SSTV" && iss.Modes[1].NotHeard == 1 && iss.Count == 1);
        Assert.True(a.For(39444, T, 24).Kind == AmsatKind.None);
        Assert.True(a.For(39444, T, 72).Kind == AmsatKind.Telemetry);
    }

    [Fact]
    public void It_asks_again_only_after_half_an_hour()
    {
        var a = Ready();
        Assert.True(!a.Due(T.AddMinutes(29)) && a.Due(T.AddMinutes(30)));
        Assert.True(new AmsatStatus("unused").Due(T));
    }

    [Fact]
    public void A_name_of_two_satellites_is_left_out()
    {
        var a = new AmsatStatus("unused");
        a.Set([new("DOPPIO", "FM", null, T, AmsatKind.Heard)], T);
        a.Match([(1, "DOPPIO"), (2, "DOPPIO (B)")]);
        Assert.True(a.For(1, T, 24).Kind == AmsatKind.None && a.For(2, T, 24).Kind == AmsatKind.None);
    }
}
