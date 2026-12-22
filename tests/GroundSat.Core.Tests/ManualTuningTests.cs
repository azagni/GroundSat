// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;
using Xunit;

namespace GroundSat.Core.Tests;

public class ManualTuningTests
{
    [Theory]
    [InlineData("144,8", 144_800_000)]
    [InlineData("144.8", 144_800_000)]
    [InlineData("144.800", 144_800_000)]
    [InlineData("144.800,00", 144_800_000)]
    [InlineData("144,800.00", 144_800_000)]
    [InlineData("144800", 144_800_000)]
    [InlineData("144.800.000", 144_800_000)]
    [InlineData(" 144.414,25 kHz ", 144_414_250)]
    [InlineData("1.296.200,00", 1_296_200_000)]
    [InlineData("1296,2 MHz", 1_296_200_000)]
    [InlineData("435", 435_000_000)]
    public void Legge_le_frequenze(string s, double hz)
    {
        Assert.True(ManualTuning.TryParse(s, out double f));
        Assert.Equal(hz, f);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("7,047")]
    [InlineData("14074")]
    [InlineData("2400")]
    [InlineData("144,8 kHz")]
    [InlineData("1.2.3,4,5")]
    public void Rifiuta_il_resto(string? s) => Assert.False(ManualTuning.TryParse(s, out _));

    [Fact]
    public void La_rotella_va_al_multiplo_seguente()
    {
        Assert.Equal(144_300_010, ManualTuning.Next(144_300_000, 1, 10));
        Assert.Equal(144_299_990, ManualTuning.Next(144_300_000, -1, 10));
        Assert.Equal(144_301_000, ManualTuning.Next(144_300_250, 1, 1000));
        Assert.Equal(144_300_000, ManualTuning.Next(144_300_250, -1, 1000));
        Assert.Equal(ManualTuning.MinHz, ManualTuning.Next(ManualTuning.MinHz, -1, 10));
        Assert.Equal(1000, ManualTuning.StepHz(false, false, true));
        Assert.Equal(10_000, ManualTuning.StepHz(true, true, false));
    }
}
