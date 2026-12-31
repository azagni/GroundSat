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

    [Theory]
    [InlineData("UHF", 10e6, 435.64e6, 435e6, 438e6)]          // mai oltre il segmento satellitare
    [InlineData("UHF", 2.4e6, 435.64e6, 435e6, 437.4e6)]       // RS-44 con l'RTL-SDR
    [InlineData("UHF", 2.4e6, 436.5e6, 435.06e6, 437.46e6)]
    [InlineData("UHF", 2.4e6, 437.4e6, 435.6e6, 438e6)]
    [InlineData("UHF", 2.4e6, 145.9e6, 435.06e6, 437.46e6)]      // scelto in un'altra banda
    [InlineData("VHF", 2.4e6, 145.9e6, 143.6e6, 146e6)]
    [InlineData("VHF", 2.4e6, 137.1e6, 136e6, 138.4e6)]
    [InlineData("VHF", 10e6, 145.9e6, 136e6, 146e6)]
    [InlineData("SHF", 2.4e6, 2.4e9, 1e9, 3e9)]
    public void Window_IsWhatTheSdrReceives(string code, double sdr, double around, double low, double high)
    {
        var (from, to) = DownlinkBand.All.Single(b => b.Code == code).Window(sdr, around);
        Assert.Equal(low, from, 1.0);
        Assert.Equal(high, to, 1.0);
    }

    [Fact]
    public void Window_WithoutASatellite()
    {
        var (from, to) = DownlinkBand.All.Single(b => b.Code == "UHF").Window(2.4e6, null);
        Assert.Equal(435.06e6, from, 1.0);
        Assert.Equal(437.46e6, to, 1.0);
    }

    [Theory]
    [InlineData("UHF", 145.575e6, 146.075e6, false)]           // filtro UHF, SDR su UO-11
    [InlineData("VHF", 145.575e6, 146.075e6, true)]
    [InlineData("UHF", 435e6, 437.4e6, true)]
    [InlineData("HF,UHF", 145.575e6, 146.075e6, false)]
    [InlineData("", 145.575e6, 146.075e6, true)]
    public void Touches_TheChosenBands(string codes, double low, double high, bool expected) =>
        Assert.Equal(expected, DownlinkBand.Touches(codes.Split(',', StringSplitOptions.RemoveEmptyEntries), low, high));

    [Theory]
    [InlineData(0.96e6)]
    [InlineData(2.4e6)]
    [InlineData(2.5e6)]
    [InlineData(10e6)]
    public void Centre_KeepsTheStartReceivedAndOffTheDcLine(double fs)
    {
        foreach (var band in DownlinkBand.All.Where(b => b.LowHz < 1e9))
        {
            Assert.True(band.InView(band.HomeHz));
            Assert.InRange(Math.Abs(band.HomeHz - band.Centre(band.HomeHz, fs)), 0.0195 * fs, 0.45 * fs);
        }
    }

    [Fact]
    public void Centre_UhfStartsFrom435()
    {
        var uhf = DownlinkBand.All.Single(b => b.Code == "UHF");
        Assert.Equal(436_200_000, uhf.Centre(uhf.HomeHz, 2.4e6));
        Assert.False(uhf.InView(434.9e6));
        Assert.False(uhf.InView(double.NaN));
        Assert.True(uhf.Holds(434.9e6));
    }
}
