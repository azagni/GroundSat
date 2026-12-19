// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using GroundSat.Core.Geo;

namespace GroundSat.App;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _set;
    private bool _syncing;

    /// <summary>Costruttore per il designer.</summary>
    public SettingsWindow() : this(new AppSettings()) { }

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _set = settings;
        _syncing = true;
        CallBox.Text = settings.Callsign;
        LatBox.Text = F(settings.QthLat, "0.0000");
        LonBox.Text = F(settings.QthLon, "0.0000");
        AltBox.Text = F(settings.QthAltM, "0");
        LocBox.Text = Maidenhead.FromPoint(settings.QthLat, settings.QthLon);
        MinElBox.Text = F(settings.MinElevationDeg, "0.#");
        TleAgeBox.Text = F(settings.TleMaxAgeHours, "0.#");
        LocalTimeBox.IsChecked = settings.LocalTimeInTables;
        _syncing = false;
    }

    private static string F(double v, string fmt) => v.ToString(fmt, CultureInfo.InvariantCulture);

    /// <summary>Numero scritto con il punto o con la virgola.</summary>
    private static bool TryNum(string? s, out double v) =>
        double.TryParse((s ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    private void OnLocatorChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        string loc = (LocBox.Text ?? "").Trim();
        // TextChanged arriva in differita: se il locatore descrive già le coordinate scritte
        // (anche solo per i primi caratteri) non si toccano, altrimenti si perderebbe la precisione
        if (TryNum(LatBox.Text, out double curLat) && TryNum(LonBox.Text, out double curLon) &&
            Math.Abs(curLat) <= 90 && Math.Abs(curLon) <= 180 && loc.Length is >= 2 and <= 10 &&
            Maidenhead.FromPoint(curLat, curLon, loc.Length).Equals(loc, StringComparison.OrdinalIgnoreCase))
            return;
        if (Maidenhead.TryToPoint(loc, out double lat, out double lon) && loc.Length >= 4)
        {
            _syncing = true;
            LatBox.Text = F(lat, "0.0000");
            LonBox.Text = F(lon, "0.0000");
            _syncing = false;
        }
    }

    private void OnLatLonChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        if (TryNum(LatBox.Text, out double lat) && TryNum(LonBox.Text, out double lon) &&
            Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180)
        {
            // il locatore già scritto (anche a 4 caratteri) descrive queste coordinate: lo si lascia com'è
            string loc = (LocBox.Text ?? "").Trim();
            if (loc.Length is >= 2 and <= 10 && loc.Length % 2 == 0 &&
                Maidenhead.FromPoint(lat, lon, loc.Length).Equals(loc, StringComparison.OrdinalIgnoreCase))
                return;
            _syncing = true;
            LocBox.Text = Maidenhead.FromPoint(lat, lon);
            _syncing = false;
        }
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        string? err = null;
        if (!TryNum(LatBox.Text, out double lat) || Math.Abs(lat) > 90) err = "Latitudine non valida (−90…90).";
        else if (!TryNum(LonBox.Text, out double lon) || Math.Abs(lon) > 180) err = "Longitudine non valida (−180…180).";
        else if (!TryNum(AltBox.Text, out double alt) || alt < -500 || alt > 9000) err = "Quota non valida (m).";
        else if (!TryNum(MinElBox.Text, out double minEl) || minEl < 0 || minEl > 60) err = "Elevazione minima tra 0 e 60°.";
        else if (!TryNum(TleAgeBox.Text, out double age) || age < 1) err = "Intervallo di aggiornamento TLE: almeno 1 ora.";
        else
        {
            _set.Callsign = (CallBox.Text ?? "").Trim().ToUpperInvariant();
            _set.QthLat = lat;
            _set.QthLon = lon;
            _set.QthAltM = alt;
            _set.MinElevationDeg = minEl;
            _set.TleMaxAgeHours = age;
            _set.LocalTimeInTables = LocalTimeBox.IsChecked == true;
            Close(true);
            return;
        }
        ErrorText.Text = err;
        ErrorText.IsVisible = true;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
