// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GroundSat.Core.Orbit;

namespace GroundSat.App;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer;

    public MainWindow()
    {
        InitializeComponent();

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version is null ? "" : $"v{version.Major}.{version.Minor}.{version.Build}";

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Refresh();
    }

    private void Refresh()
    {
        DateTime now = DateTime.UtcNow;
        var inv = CultureInfo.InvariantCulture;

        HeaderClock.Text = now.ToString("HH:mm:ss", inv) + " UTC";
        UtcText.Text = now.ToString("yyyy-MM-dd  HH:mm:ss", inv);

        var (jd, fr) = JulianDate.FromDateTime(now);
        JdText.Text = "JD " + (jd + fr).ToString("F5", inv);

        double gmstHours = JulianDate.Gmst(jd + fr) * 12.0 / Math.PI;
        int h = (int)gmstHours;
        int m = (int)((gmstHours - h) * 60);
        double s = ((gmstHours - h) * 60 - m) * 60;
        GmstText.Text = $"{h:00}h {m:00}m {s.ToString("00.0", inv)}s";
    }

    private void OnExit(object? sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}
