// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;

namespace GroundSat.Core.Tests;

public class RtlSdrTests
{
    // tabella dell'R820T in librtlsdr (decimi di dB)
    private static readonly int[] R820T =
        [0, 9, 14, 27, 37, 77, 87, 125, 144, 157, 166, 197, 207, 229, 254, 280, 297, 328, 338, 364, 372, 386, 402, 421, 434, 439, 445, 480, 496];

    [Fact]
    public void GainSteps_CoverTheWholeTunerTable()
    {
        Assert.Equal(0, RtlSdrSource.GainFor(R820T, 0));
        Assert.Equal(496, RtlSdrSource.GainFor(R820T, 21));
        Assert.Equal(496, RtlSdrSource.GainFor(R820T, 99));
        var all = Enumerable.Range(0, 22).Select(s => RtlSdrSource.GainFor(R820T, s)).ToList();
        Assert.Equal(all.Distinct().Order(), all);               // ogni passo aumenta
        Assert.Equal(0, RtlSdrSource.GainFor([], 10));
    }

    [Fact]
    public void Samples_AreCentredAndNormalised()
    {
        var iq = new float[4];
        RtlSdrSource.Convert([0, 255, 127, 128], iq);
        Assert.Equal(-1f, iq[0]);
        Assert.Equal(1f, iq[1]);
        Assert.Equal(0f, iq[2] + iq[3], 1e-6f);
    }

    [Fact]
    public void Rates_GiveExactly48kChannels()
    {
        foreach (int rate in RtlSdrSource.SampleRates) Assert.Equal(0, rate % 48_000);
        Assert.Contains(RtlSdrSource.DefaultRate, RtlSdrSource.SampleRates);
    }

    [Fact]
    public void OpenErrors_SayWhatToDo()
    {
        Assert.Contains("Zadig", RtlSdrSource.OpenError(-12));
        Assert.Contains("in uso", RtlSdrSource.OpenError(-3));
    }

    /// <summary>La DLL distribuita si carica davvero, con la sua libusb: vale anche senza chiavetta.</summary>
    [Fact]
    public void NativeLibrary_LoadsOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(RtlSdrSource.DeviceCount() >= 0);
    }
}
