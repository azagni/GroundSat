// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Tracking;

namespace GroundSat.Core.Tests;

public class RecommendedSatellitesTests
{
    [Fact]
    public void TheListIsComplete()
    {
        Assert.Equal(64 + 1, RecommendedSatellites.All.Count);
        Assert.True(RecommendedSatellites.NotByDefault.IsSubsetOf(RecommendedSatellites.All.Keys));
        Assert.Equal(46, RecommendedSatellites.Default.Count());
        Assert.Contains(RecommendedSatellites.Itamsat, RecommendedSatellites.Default);
        foreach (int id in new[] { 7530, 25544, 27607, 43017, 44909, 101102 }) Assert.True(RecommendedSatellites.All.ContainsKey(id));
    }

    [Theory]
    [InlineData(43017, "RADFXSAT (FOX-1B)", "AO-91")]
    [InlineData(7530, "OSCAR 7 (AO-7)", "")]
    [InlineData(27607, "SAUDISAT 1C (SO-50)", "")]
    [InlineData(25544, "ISS (ZARYA)", "")]
    [InlineData(1, "QUALSIASI", "")]
    public void AliasOnlyWhenTheCatalogNameDoesNotSayIt(int norad, string catalog, string alias) =>
        Assert.Equal(alias, RecommendedSatellites.Alias(norad, catalog));
}
