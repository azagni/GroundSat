// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Tracking;

namespace GroundSat.Core.Tests;

public class AosWatcherTests
{
    private static int Fires(AosWatcher w, int norad, double minEl, bool real, params double[] els) =>
        els.Count(el => w.Update(norad, el, minEl, real));

    [Fact]
    public void Rising_pass_fires_once()
    {
        var w = new AosWatcher();
        Assert.Equal(1, Fires(w, 24278, 0, true, -5, -2, -0.6, 0.2, 3, 10, 30, 10, 3, -1, -8));
    }

    [Fact]
    public void Already_in_view_at_start_or_on_selection_does_not_fire()
    {
        var w = new AosWatcher();
        Assert.Equal(0, Fires(w, 24278, 0, true, 12, 15, 20));
        Assert.Equal(0, Fires(w, 7530, 0, true, 5, 8));          // cambio satellite già in vista
    }

    [Fact]
    public void Grazing_pass_around_threshold_fires_once()
    {
        var w = new AosWatcher();
        Assert.Equal(1, Fires(w, 24278, 0, true, -3, 0.1, -0.2, 0.3, -0.4, 0.2, -0.1));
    }

    [Fact]
    public void Next_pass_fires_again()
    {
        var w = new AosWatcher();
        Assert.Equal(2, Fires(w, 24278, 0, true, -5, 1, 20, 1, -5, -30, -5, 1));
    }

    [Fact]
    public void Simulated_time_never_fires_and_resets()
    {
        var w = new AosWatcher();
        Assert.Equal(0, Fires(w, 24278, 0, false, -5, 1, -5, 1));
        Assert.Equal(0, Fires(w, 24278, 0, true, 10));           // ritorno al tempo reale con satellite in vista
    }

    [Fact]
    public void Changing_min_elevation_rearms_from_scratch()
    {
        var w = new AosWatcher();
        Assert.Equal(0, Fires(w, 24278, 10, true, -5, 5));        // armato, sotto i 10°
        Assert.Equal(0, Fires(w, 24278, 0, true, 5));            // soglia abbassata: niente AOS fittizio
    }

    [Fact]
    public void Uses_min_elevation()
    {
        var w = new AosWatcher();
        Assert.Equal(1, Fires(w, 24278, 10, true, 0, 5, 9.6, 10.2, 12));
    }
}
