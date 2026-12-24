// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Tracking;
using Xunit;

namespace GroundSat.Core.Tests;

public class DownlinkBandTests
{
    private static Transmitter Tx(double? mhz, double? high = null, bool alive = true, string status = "active") =>
        new() { DownlinkLow = mhz * 1e6, DownlinkHigh = high * 1e6, Alive = alive, Status = status };

    private static string Bands(Transmitter t) => string.Join(' ', DownlinkBand.All.Where(b => b.Contains(t)).Select(b => b.Code));

    [Theory]
    [InlineData(29.4, "HF")]
    [InlineData(135.9, "")]
    [InlineData(136, "VHF")]
    [InlineData(145.825, "VHF")]
    [InlineData(146, "VHF")]
    [InlineData(146.1, "")]
    [InlineData(401.5, "")]
    [InlineData(430, "UHF")]
    [InlineData(440, "UHF")]
    [InlineData(1268, "SHF")]
    [InlineData(2401, "SHF")]
    [InlineData(8100, "")]
    [InlineData(10489.75, "X")]
    public void Band_of_a_frequency(double mhz, string expected) => Assert.Equal(expected, Bands(Tx(mhz)));

    [Fact]
    public void Transponder_counts_if_it_touches_the_band()
    {
        Assert.Equal("VHF", Bands(Tx(145.95, 146.05)));
        Assert.Equal("UHF", Bands(Tx(429.9, 430.1)));
        Assert.Equal("", Bands(Tx(146.1, 146.2)));
    }

    [Fact]
    public void Filter()
    {
        Transmitter vhf = Tx(145.8), uhfOff = Tx(435.6, alive: false), uhfInvalid = Tx(435.6, status: "invalid"), none = Tx(null);
        Assert.True(DownlinkBand.Passes([], []));                                // nessuna banda: tutti, anche senza trasmettitori
        Assert.True(DownlinkBand.Passes(["VHF"], [vhf, uhfOff]));
        Assert.False(DownlinkBand.Passes(["UHF"], [vhf, uhfOff, uhfInvalid]));    // spenti: non trasmettono
        Assert.True(DownlinkBand.Passes(["UHF", "VHF"], [vhf]));                 // basta una delle bande
        Assert.False(DownlinkBand.Passes(["HF"], [none]));
        Assert.False(DownlinkBand.Passes(["HF"], []));
        Assert.True(DownlinkBand.Passes(["??"], [vhf]));                         // codice sconosciuto nelle impostazioni: ignorato
    }
}
