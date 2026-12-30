// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;

namespace GroundSat.Core.Tests;

public class UhfSegmentTests
{
    [Theory]
    [InlineData(435.64e6, 2.4e6, 435e6, 437.4e6)]            // RS-44 con l'RTL-SDR: da 435 in su
    [InlineData(435.64e6, 2.5e6, 435e6, 437.5e6)]
    [InlineData(436.5e6, 2.4e6, 435.06e6, 437.46e6)]
    [InlineData(437.4e6, 2.4e6, 435.6e6, 438e6)]
    [InlineData(435.64e6, 10e6, 435e6, 438e6)]               // Airspy a 10 MS/s: tutto il segmento e basta
    [InlineData(437.9e6, 10e6, 435e6, 438e6)]
    public void WideView(double sat, double fs, double low, double high)
    {
        var (c, span) = UhfSegment.View(sat, 0, sat, UhfSegment.Centre(sat, fs), fs);
        Assert.Equal(low, c - span / 2, 1.0);
        Assert.Equal(high, c + span / 2, 1.0);
    }

    [Fact]
    public void TheSatelliteIsAlwaysReceivedWellAndShown()
    {
        foreach (double fs in new[] { 0.96e6, 1.92e6, 2.4e6, 2.5e6, 3e6, 6e6, 10e6 })
            for (double sat = 435e6; sat <= 438e6; sat += 7_000)
            {
                long tuned = UhfSegment.Centre(sat, fs);
                Assert.InRange(Math.Abs(sat - tuned), 0.039 * fs, 0.271 * fs);
                foreach (double span in new[] { 0, 100e3, 500e3, 1e6, 2e6, 3e6 })
                {
                    var (c, shown) = UhfSegment.View(sat, span, sat, tuned, fs);
                    Assert.InRange(sat - 12_000, c - shown / 2, c + shown / 2);
                    Assert.InRange(sat + 12_000, c - shown / 2, c + shown / 2);
                    Assert.True(c - shown / 2 >= 435e6 - 15_001 && c + shown / 2 <= 438e6 + 15_001);
                    Assert.True(c - shown / 2 >= tuned - fs / 2 - 1 && c + shown / 2 <= tuned + fs / 2 + 1);
                }
            }
    }
}
