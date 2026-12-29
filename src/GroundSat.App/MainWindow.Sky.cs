// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia.Controls;
using GroundSat.Core.Astro;
using GroundSat.Core.Geo;

namespace GroundSat.App;

/// <summary>
/// Con la scheda Misure aperta il pannello del satellite lascia il posto ad azimut ed elevazione di Sole e Luna. Vale l'ora vera, anche
/// se quella della mappa è stata spostata: la parabola si punta adesso.
/// </summary>
public partial class MainWindow
{
    private (DateTime At, GeoPoint Qth, BodyEvents Sun, BodyEvents Moon)? _skyEvents;

    private void ShowSky()
    {
        bool on = MeasureBody.IsVisible;
        if (SkyPanel.IsVisible != on)
        {
            SkyPanel.IsVisible = on;
            SatPanel.IsVisible = !on;
        }
        if (!on) return;

        var now = DateTime.UtcNow;
        var qth = _set.Qth;
        if (_skyEvents is not { } ev || ev.Qth != qth || (now - ev.At).TotalSeconds is < 0 or > 60)
            _skyEvents = ev = (now, qth, BodyTrack.Next(false, now, qth), BodyTrack.Next(true, now, qth));
        ShowBody(false, ev.Sun, SunAz, SunEl, SunState, SunTimes);
        ShowBody(true, ev.Moon, MoonAz, MoonEl, MoonState, MoonTimes);

        SkyColdName.Text = GuideMoon ? "Cielo freddo per la Luna" : "Cielo freddo per il Sole";
        var cold = ColdNow();
        SkyCold.Text = BodyNow(GuideMoon).El < 5 ? "—" : $"{Deg1(cold.Az)} · {Deg1(cold.El)}";
        SkyQth.Text = Maidenhead.FromPoint(qth.LatDeg, qth.LonDeg);
    }

    private static string Deg1(double v) => v.ToString("0.0", It).Replace('-', '−') + "°";

    private void ShowBody(bool moon, BodyEvents e, TextBlock az, TextBlock el, TextBlock state, TextBlock times)
    {
        var look = BodyTrack.Look(moon, DateTime.UtcNow, _set.Qth);
        bool up = look.ElDeg > 0;
        az.Text = Deg1(look.AzDeg);
        el.Text = Deg1(look.ElDeg);
        az.Foreground = el.Foreground = !up ? Palette.Dim : moon ? Palette.Cyan : Palette.Amber;
        bool rising = BodyTrack.Look(moon, DateTime.UtcNow.AddMinutes(1), _set.Qth).ElDeg > look.ElDeg;
        state.Text = !up ? "sotto l'orizzonte" : rising ? "▲ sale" : "▼ scende";
        static string Time(DateTime? t) => t is { } v ? v.ToLocalTime().ToString("HH:mm", It) : "—";
        times.Text = $"{Time(e.Rise)}\n{Time(e.Top)} · {(e.Top is null ? "—" : Deg1(e.TopElDeg))}\n{Time(e.Set)}";
    }
}
