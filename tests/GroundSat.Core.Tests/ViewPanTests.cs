// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;
using Xunit;

namespace GroundSat.Core.Tests;

public class ViewPanTests
{
    private const double Rate = 2.5e6, Rx = 436.5e6;

    [Fact]
    public void Limit_KeepsTheHeardFrequencyInside_AndCarry_BringsItAlong()
    {
        Assert.Equal(Rx + 30e3, ViewPan.Limit(Rx + 30e3, Rx, 100e3, Rate));
        Assert.Equal(Rx + 45e3, ViewPan.Limit(Rx + 300e3, Rx, 100e3, Rate));
        Assert.Equal(Rx - 45e3, ViewPan.Limit(Rx - 300e3, Rx, 100e3, Rate));
        Assert.Equal(Rx, ViewPan.Carry(Rx, Rx + 40e3, 100e3, Rate));
        Assert.Equal(Rx + 255e3, ViewPan.Carry(Rx, Rx + 300e3, 100e3, Rate));
        // a banda intera: mai dove taglia il filtro della sorgente
        Assert.Equal(Rx + 675e3, ViewPan.Limit(Rx + 1.1e6, Rx, Rate, Rate));
    }

    [Fact]
    public void SmallPan_DoesNotRetune()
    {
        long c = (long)(Rx - 250e3);
        Assert.Equal(c, ViewPan.Center(Rx + 40e3, 100e3, Rx, Rate, c));
    }

    [Fact]
    public void AirspyFilterEdge_IsNotShown()
    {
        // caso reale (25/12/2026): TERRA 436,5 MHz, centro 436,25, finestra di 1 MHz trascinata fino a 436,865
        long c = ViewPan.Center(436.865e6, 1e6, 436.5e6, 2.5e6, 436_250_000);
        Assert.True(437.365e6 - c <= 0.7e6 && c - 436.365e6 <= 0.7e6, $"centro {c}");
    }

    [Theory]
    [InlineData(2.5e6)]
    [InlineData(10e6)]
    public void Center_CoversTheFrame_AndStaysOffTheDcLine(double rate)
    {
        foreach (double span in new[] { 3e3, 40e3, 100e3, 250e3, 500e3, 1e6 })
            for (double k = -0.45; k <= 0.45; k += 0.05)
                foreach (double old in new[] { -0.6, -0.1, 0, 0.3, 5 })
                {
                    double frame = Rx + k * span;
                    long c = ViewPan.Center(frame, span, Rx, rate, (long)(Rx + old * rate));
                    Assert.True(Math.Abs(frame - c) + span / 2 <= 0.271 * rate, $"span {span} k {k} vecchio {old}");
                    Assert.InRange(Math.Abs(Rx - c), 0.0095 * rate, 0.455 * rate);
                    Assert.Equal(c, ViewPan.Center(frame, span, Rx, rate, c));          // stabile: non risintonizza due volte
                }
    }

    [Fact]
    public void FullBand_CentersOnTheFrame_ExceptOnTheHeardFrequency()
    {
        Assert.Equal((long)(Rx + 600e3), ViewPan.Center(Rx + 600e3, Rate, Rx, Rate, 0));
        Assert.Equal((long)(Rx + 25e3), ViewPan.Center(Rx + 3e3, Rate, Rx, Rate, 0));
        Assert.Equal((long)(Rx - 25e3), ViewPan.Center(Rx - 3e3, Rate, Rx, Rate, 0));
    }
}
