// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using GroundSat.App.Controls;
using GroundSat.Core.Astro;
using GroundSat.Core.Geo;
using GroundSat.Core.Orbit;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

public partial class MainWindow : Window
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    private readonly AppSettings _set = AppSettings.Load();
    private readonly TleCatalog _catalog = new(Path.Combine(AppSettings.Folder, "tle.txt"));
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer _timer;

    private TimeSpan _offset = TimeSpan.Zero;
    private readonly List<SatRow> _allRows = [];
    private readonly ObservableCollection<SatRow> _shownRows = [];
    private readonly ObservableCollection<PassRow> _passRows = [];
    private bool _updatingLists;
    private bool _ready; // falso finché il costruttore non ha finito (gli eventi dei tasti scattano già in InitializeComponent)

    // passaggi: ricalcolati quando cambiano preferiti o QTH, o quando la tabella si esaurisce
    private int _passesVersion;
    private bool _passesDirty = true;
    private DateTime _passesFrom = DateTime.MinValue;
    private IReadOnlyList<TimelinePass> _timeline = [];

    // traccia al suolo e passaggio sul radar del satellite selezionato (cache)
    private (int Id, DateTime T) _trackKey = (-1, DateTime.MinValue);
    private GeoPoint[] _trackPast = [], _trackFuture = [];
    private (int Id, DateTime Aos) _radarKey = (-1, DateTime.MinValue);
    private SatPass? _radarPass;
    private (double Az, double El)[] _radarTrack = [];
    private DateTime _radarSearchedAt = DateTime.MinValue;

    public MainWindow()
    {
        InitializeComponent();

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version is null ? "" : $"v{version.Major}.{version.Minor}.{version.Build}";
        Width = _set.WindowWidth;
        Height = _set.WindowHeight;

        SatList.ItemsSource = _shownRows;
        PassList.ItemsSource = _passRows;
        FollowToggle.IsChecked = _set.MapFollow;
        FootprintToggle.IsChecked = _set.MapAllFootprints;
        Map.ShowAllFootprints = _set.MapAllFootprints;

        Map.SetObserver(_set.Qth, QthLabel());
        Map.SetView(double.IsNaN(_set.MapCenterLon) ? _set.QthLon : _set.MapCenterLon, _set.MapCenterLat, _set.MapZoom);
        Map.SatelliteClicked += (_, id) => Select(id);
        Timeline.PassClicked += (_, id) => Select(id);
        Map.UserPanned += (_, _) => { if (FollowToggle.IsChecked == true) { FollowToggle.IsChecked = false; _set.MapFollow = false; } };

        _catalog.LoadCache();
        RebuildSatRows();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        _ready = true;
        Tick();

        if (_catalog.Count == 0 || _catalog.LastUpdateUtc is not DateTime last ||
            DateTime.UtcNow - last > TimeSpan.FromHours(_set.TleMaxAgeHours))
            _ = UpdateTleAsync();
    }

    private DateTime Now => DateTime.UtcNow + _offset;

    private string QthLabel() =>
        (_set.Callsign.Length > 0 ? _set.Callsign + " · " : "") + Maidenhead.FromPoint(_set.QthLat, _set.QthLon);

    private TrackedSatellite? Selected => _catalog.Find(_set.SelectedId);

    // ---------------------------------------------------------------------------------------
    //  TLE
    // ---------------------------------------------------------------------------------------

    private async Task UpdateTleAsync()
    {
        TleButton.IsEnabled = false;
        TleStatusText.Text = "Scaricamento TLE da CelesTrak…";
        try
        {
            if (!_http.DefaultRequestHeaders.UserAgent.Any())
                _http.DefaultRequestHeaders.UserAgent.ParseAdd($"GroundSat/{(VersionText.Text ?? "").TrimStart('v')}");
            int n = await _catalog.DownloadAsync(TleCatalog.DefaultSources, _http);
            RebuildSatRows();
            _passesDirty = true;
            StatusText.Text = $"TLE aggiornati: {n} elementi ricevuti, {_catalog.Count} satelliti in catalogo.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Aggiornamento TLE non riuscito (" + ex.Message + "): uso la copia locale.";
        }
        finally
        {
            TleButton.IsEnabled = true;
            UpdateTleStatus();
        }
    }

    private void UpdateTleStatus()
    {
        if (_catalog.LastUpdateUtc is DateTime d)
        {
            var age = DateTime.UtcNow - d;
            string a = age.TotalHours < 1 ? $"{(int)age.TotalMinutes} min" : age.TotalDays < 2 ? $"{(int)age.TotalHours} h" : $"{(int)age.TotalDays} giorni";
            TleStatusText.Text = $"Catalogo: {_catalog.Count} satelliti · TLE di {a} fa";
        }
        else TleStatusText.Text = "Nessun TLE: premere «Aggiorna TLE»";
    }

    private void OnUpdateTle(object? sender, RoutedEventArgs e) => _ = UpdateTleAsync();

    // ---------------------------------------------------------------------------------------
    //  elenco satelliti
    // ---------------------------------------------------------------------------------------

    private void RebuildSatRows()
    {
        _allRows.Clear();
        var fav = _set.Favorites.ToHashSet();
        foreach (var sat in _catalog.Satellites.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
            _allRows.Add(new SatRow(sat, fav.Contains(sat.NoradId), OnFavoriteChanged));
        if (Selected is null && _catalog.Count > 0)
            _set.SelectedId = _set.Favorites.FirstOrDefault(id => _catalog.Find(id) is not null, _catalog.Satellites.First().NoradId);
        FilterSatRows();
        UpdateTleStatus();
    }

    private void FilterSatRows()
    {
        string q = SearchBox.Text?.Trim() ?? "";
        bool onlyFav = OnlyFavToggle.IsChecked == true && q.Length == 0;
        _updatingLists = true;
        _shownRows.Clear();
        foreach (var r in _allRows)
        {
            if (onlyFav && !r.IsFavorite) continue;
            if (q.Length > 0 && !r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) && !r.Norad.StartsWith(q)) continue;
            _shownRows.Add(r);
        }
        SatList.SelectedItem = _shownRows.FirstOrDefault(r => r.Sat.NoradId == _set.SelectedId);
        _updatingLists = false;
        int favCount = _allRows.Count(r => r.IsFavorite);
        SatListTitle.Text = $"SATELLITI · ★ {favCount} · {_allRows.Count}";
    }

    private void OnFavoriteChanged(SatRow row)
    {
        if (row.IsFavorite) { if (!_set.Favorites.Contains(row.Sat.NoradId)) _set.Favorites.Add(row.Sat.NoradId); }
        else _set.Favorites.Remove(row.Sat.NoradId);
        _passesDirty = true;
        _set.Save();
        int favCount = _allRows.Count(r => r.IsFavorite);
        SatListTitle.Text = $"SATELLITI · ★ {favCount} · {_allRows.Count}";
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) { if (_ready) FilterSatRows(); }
    private void OnOnlyFavorites(object? sender, RoutedEventArgs e) { if (_ready) FilterSatRows(); }

    private void OnSatListSelection(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingLists) return;
        if (SatList.SelectedItem is SatRow r) Select(r.Sat.NoradId);
    }

    private void OnPassSelection(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingLists) return;
        if (PassList.SelectedItem is PassRow p) Select(p.Pass.Satellite.NoradId);
    }

    private void Select(int id)
    {
        if (_catalog.Find(id) is null) return;
        _set.SelectedId = id;
        _updatingLists = true;
        SatList.SelectedItem = _shownRows.FirstOrDefault(r => r.Sat.NoradId == id);
        _updatingLists = false;
        Tick();
    }

    // ---------------------------------------------------------------------------------------
    //  aggiornamento periodico
    // ---------------------------------------------------------------------------------------

    private IEnumerable<TrackedSatellite> ShownSatellites()
    {
        var seen = new HashSet<int>();
        foreach (int id in _set.Favorites)
            if (_catalog.Find(id) is { } s && seen.Add(id)) yield return s;
        if (Selected is { } sel && seen.Add(sel.NoradId)) yield return sel;
    }

    private void Tick()
    {
        DateTime t = Now;
        var qth = _set.Qth;
        UpdateClock(t);

        var (jd, fr) = JulianDate.FromDateTime(t);
        double gmst = JulianDate.Gmst(jd + fr);
        var sun = SunMoon.Sun(jd + fr);
        var moon = SunMoon.Moon(jd + fr);
        var (sunEcef, _) = Geodesy.TemeToEcef(sun.ToVector(), default, gmst);
        var (moonEcef, _) = Geodesy.TemeToEcef(moon.ToVector(), default, gmst);
        var sunLook = Geodesy.LookDirection(qth, sunEcef);
        var moonLa = Geodesy.Look(qth, moonEcef, default);

        // stati dei satelliti mostrati
        var mapSats = new List<MapSatellite>();
        var radarObjs = new List<RadarObject>();
        SatState? selState = null;
        foreach (var sat in ShownSatellites())
        {
            var st = sat.Compute(t, qth);
            if (st is null) continue;
            bool isSel = sat.NoradId == _set.SelectedId;
            if (isSel) selState = st;
            bool inView = st.Look.ElDeg > _set.MinElevationDeg;
            mapSats.Add(new MapSatellite(sat.NoradId, sat.Name, st.SubPoint, st.FootprintRadiusKm, isSel, inView, st.Eclipsed));
            if (st.Look.ElDeg > 0 || isSel)
                radarObjs.Add(new RadarObject(sat.Name, st.Look.AzDeg, st.Look.ElDeg, isSel));
        }

        // traccia al suolo del selezionato: mezza orbita passata, un'orbita futura (ricalcolata ogni 30 s)
        var selSat = Selected;
        if (selSat is not null && (_trackKey.Id != selSat.NoradId || Math.Abs((t - _trackKey.T).TotalSeconds) > 30))
        {
            var period = selSat.Period;
            var step = TimeSpan.FromSeconds(Math.Clamp(period.TotalSeconds / 240, 10, 600));
            _trackPast = selSat.GroundTrack(t - period / 2, t, step);
            _trackFuture = selSat.GroundTrack(t, t + period, step);
            _trackKey = (selSat.NoradId, t);
        }
        else if (selSat is null) { _trackPast = _trackFuture = []; }

        if (FollowToggle.IsChecked == true && selState is not null)
            Map.CenterOn(selState.SubPoint.LonDeg, Map.Zoom > 1.01 ? selState.SubPoint.LatDeg : null);

        Map.SetScene(new GeoPoint(sun.DecDeg, Geodesy.NormalizeLon(sun.RaDeg - gmst * 180 / Math.PI)),
                     moon.SubPoint(gmst), mapSats, _trackPast, _trackFuture);

        UpdateRadar(t, selSat, radarObjs, sunLook, (moonLa.AzDeg, moonLa.ElDeg));
        UpdateData(t, selSat, selState);
        UpdateSatListElevations(t, qth);
        UpdatePasses(t);
    }

    private void UpdateClock(DateTime t)
    {
        ClockText.Text = t.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";
        bool sim = Math.Abs(_offset.TotalSeconds) >= 1;
        ClockText.Foreground = sim ? Palette.Amber : Palette.Green;
        string local = t.ToLocalTime().ToString(sim ? "HH:mm:ss" : "ddd dd/MM/yyyy  HH:mm:ss", It) + " locale";
        LocalClockText.Text = sim ? $"SIMULATO {(_offset < TimeSpan.Zero ? "−" : "+")}{_offset.Duration():hh\\:mm} · {local}" : local;
        LocalClockText.Foreground = sim ? Palette.Amber : Palette.Dim;
        NowButton.Foreground = sim ? Palette.Amber : Palette.Text;
    }

    private void UpdateRadar(DateTime t, TrackedSatellite? sat, List<RadarObject> objs,
                             (double Az, double El) sun, (double Az, double El) moon)
    {
        // passaggio da mostrare: quello in corso o il prossimo del satellite selezionato
        if (sat is not null && (_radarKey.Id != sat.NoradId || _radarPass is null || t > _radarPass.Los ||
                                (t < _radarPass.Aos && (t - _radarSearchedAt).Duration() > TimeSpan.FromMinutes(10))))
        {
            _radarSearchedAt = t;
            _radarPass = PassPredictor.Predict(sat, _set.Qth, t, TimeSpan.FromHours(24), _set.MinElevationDeg, 1).FirstOrDefault();
            _radarKey = (sat.NoradId, _radarPass?.Aos ?? DateTime.MinValue);
            var pts = new List<(double, double)>();
            if (_radarPass is not null)
            {
                for (var u = _radarPass.Aos; u <= _radarPass.Los; u = u.AddSeconds(10))
                    if (sat.Compute(u, _set.Qth) is { } s) pts.Add((s.Look.AzDeg, s.Look.ElDeg));
                if (sat.Compute(_radarPass.Los, _set.Qth) is { } sl) pts.Add((sl.Look.AzDeg, Math.Max(0, sl.Look.ElDeg)));
            }
            _radarTrack = pts.ToArray();
        }
        if (sat is null) { _radarPass = null; _radarTrack = []; }

        int nowIdx = _radarPass is not null && _radarPass.IsActive(t) ? (int)((t - _radarPass.Aos).TotalSeconds / 10) : -1;
        Radar.SetScene(objs, _radarTrack, nowIdx, _set.MinElevationDeg, sun, moon);

        if (_radarPass is null) RadarCaption.Text = sat is null ? "" : "nessun passaggio nelle 24 h";
        else
        {
            var p = _radarPass;
            DateTime aos = _set.LocalTimeInTables ? p.Aos.ToLocalTime() : p.Aos;
            RadarCaption.Text = p.IsActive(t)
                ? $"{sat!.Name} · passaggio in corso · max {p.MaxElDeg:0}°"
                : $"{sat!.Name} · AOS {aos:HH:mm} · max {p.MaxElDeg:0}°";
        }
    }

    private void UpdateData(DateTime t, TrackedSatellite? sat, SatState? s)
    {
        if (sat is null || s is null)
        {
            SatName.Text = sat?.Name ?? "—";
            SatNorad.Text = "";
            foreach (var tb in new[] { VAz, VEl, VRange, VRate, VDop2, VDop70, VAlt, VVel, VLat, VLon, VLoc, VFoot, VSun, VNext })
                tb.Text = "—";
            SatStatus.Text = sat is null ? "NESSUN TLE" : "NON PROPAGABILE";
            return;
        }
        SatName.Text = sat.Name;
        SatNorad.Text = $"NORAD {sat.NoradId}";
        var la = s.Look;
        bool inView = la.ElDeg > _set.MinElevationDeg;
        SatStatus.Text = inView ? "IN VISTA" : la.ElDeg > 0 ? "SOTTO EL. MIN." : "SOTTO L'ORIZZONTE";
        var chip = inView ? Palette.Green : Palette.Dim;
        SatStatus.Foreground = chip;
        SatStatusChip.BorderBrush = chip;

        IBrush vb = inView ? Palette.Green : Palette.Text;
        VAz.Text = la.AzDeg.ToString("0.0", It) + "°";
        VEl.Text = la.ElDeg.ToString("0.0", It) + "°";
        VRange.Text = la.RangeKm.ToString("#,0", It) + " km";
        VRate.Text = la.RangeRateKmS.ToString("+0.000;−0.000", It) + " km/s";
        VDop2.Text = (s.DopplerHz(145.9e6) / 1000).ToString("+0.000;−0.000", It) + " kHz";
        VDop70.Text = (s.DopplerHz(435.0e6) / 1000).ToString("+0.000;−0.000", It) + " kHz";
        VAlt.Text = s.SubPoint.AltKm.ToString("#,0", It) + " km";
        VVel.Text = s.VelocityKmS.ToString("0.000", It) + " km/s";
        VLat.Text = Math.Abs(s.SubPoint.LatDeg).ToString("0.00", It) + (s.SubPoint.LatDeg >= 0 ? "° N" : "° S");
        VLon.Text = Math.Abs(s.SubPoint.LonDeg).ToString("0.00", It) + (s.SubPoint.LonDeg >= 0 ? "° E" : "° W");
        VLoc.Text = Maidenhead.FromPoint(s.SubPoint.LatDeg, s.SubPoint.LonDeg);
        VFoot.Text = (2 * s.FootprintRadiusKm).ToString("#,0", It) + " km";
        VSun.Text = s.Eclipsed ? "in eclisse" : "illuminato";
        VSun.Foreground = s.Eclipsed ? Palette.Dim : Palette.Amber;
        foreach (var tb in new[] { VAz, VEl, VRange, VRate, VDop2, VDop70 }) tb.Foreground = vb;

        if (_radarPass is { } p && p.Satellite == sat)
        {
            if (p.IsActive(t)) { LNext.Text = "LOS fra"; VNext.Text = Countdown(p.Los - t); }
            else { LNext.Text = "AOS fra"; VNext.Text = Countdown(p.Aos - t); }
        }
        else { LNext.Text = "AOS fra"; VNext.Text = "—"; }
    }

    private static string Countdown(TimeSpan d)
    {
        if (d < TimeSpan.Zero) d = TimeSpan.Zero;
        return d.TotalHours >= 1 ? $"{(int)d.TotalHours} h {d.Minutes:00} m" : $"{d.Minutes}:{d.Seconds:00}";
    }

    private DateTime _lastListUpdate;

    private void UpdateSatListElevations(DateTime t, GeoPoint qth)
    {
        if ((DateTime.UtcNow - _lastListUpdate).TotalSeconds < 2 && _lastListUpdate != default) return;
        _lastListUpdate = DateTime.UtcNow;
        if (_shownRows.Count > 400) return; // elenco completo non filtrato: niente elevazioni
        foreach (var r in _shownRows)
        {
            double el = r.Sat.Elevation(t, qth);
            r.Elevation = double.IsNaN(el) ? "" : el.ToString("0", It) + "°";
            r.NameBrush = el > _set.MinElevationDeg ? Palette.Green : Palette.Text;
        }
    }

    private void UpdatePasses(DateTime t)
    {
        // la tabella copre 24 ore da _passesFrom: si ricalcola se è cambiato qualcosa, se il tempo
        // (anche simulato) torna indietro, dopo 6 ore, o se la tabella è vuota da più di 15 minuti
        bool stale = t < _passesFrom || _passRows.Count == 0 && t - _passesFrom > TimeSpan.FromMinutes(15);
        if (_passesDirty || stale || (t - _passesFrom) > TimeSpan.FromHours(6))
        {
            _passesDirty = false;
            _passesFrom = t;
            int version = ++_passesVersion;
            var sats = _set.Favorites.Select(id => _catalog.Find(id)).OfType<TrackedSatellite>().ToList();
            var qth = _set.Qth;
            double minEl = _set.MinElevationDeg;
            PassesCaption.Text = "calcolo…";
            Task.Run(() =>
            {
                var all = new List<SatPass>();
                foreach (var s in sats)
                    all.AddRange(PassPredictor.Predict(s, qth, t, TimeSpan.FromHours(24), minEl));
                all.Sort((a, b) => a.Aos.CompareTo(b.Aos));
                // curve d'elevazione per la linea temporale: ~80 campioni a passaggio
                var hills = all.Select(p =>
                {
                    var step = TimeSpan.FromSeconds(Math.Clamp(p.Duration.TotalSeconds / 80, 5, 60));
                    var pts = new List<(DateTime, double)>();
                    for (var u = p.Aos; u < p.Los; u += step) pts.Add((u, Math.Max(0, p.Satellite.Elevation(u, qth))));
                    pts.Add((p.Los, 0));
                    return new TimelinePass(p.Satellite.NoradId, p.Satellite.Name, p.Aos, p.Los, p.Tca, p.MaxElDeg, pts.ToArray());
                }).ToList();
                return (all, hills);
            }).ContinueWith(task =>
            {
                if (version != _passesVersion || task.IsFaulted) return;
                _updatingLists = true;
                _passRows.Clear();
                var (passes, hills) = task.Result;
                foreach (var p in passes) _passRows.Add(new PassRow(p, _set.LocalTimeInTables));
                _timeline = hills;
                _updatingLists = false;
                PassesCaption.Text = $"{passes.Count} passaggi · orari {(_set.LocalTimeInTables ? "locali" : "UTC")}";
                foreach (var r in _passRows) r.Update(Now);
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return;
        }

        // passaggi conclusi fuori dalla tabella
        _updatingLists = true;
        for (int i = _passRows.Count - 1; i >= 0; i--)
            if (_passRows[i].Pass.Los < t) _passRows.RemoveAt(i);
        _updatingLists = false;
        foreach (var r in _passRows) r.Update(t);
        Timeline.SetData(_timeline, t, _set.SelectedId, _set.LocalTimeInTables);
    }

    // ---------------------------------------------------------------------------------------
    //  tasti
    // ---------------------------------------------------------------------------------------

    private void OnTimeStep(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out int minutes))
        {
            _offset += TimeSpan.FromMinutes(minutes);
            Tick();
        }
    }

    private void OnTimeNow(object? sender, RoutedEventArgs e)
    {
        bool wasSim = _offset != TimeSpan.Zero;
        _offset = TimeSpan.Zero;
        if (wasSim) _passesDirty = true;
        Tick();
    }

    private void OnZoomIn(object? sender, RoutedEventArgs e) => Map.ZoomBy(1.5);
    private void OnZoomOut(object? sender, RoutedEventArgs e) => Map.ZoomBy(1 / 1.5);
    private void OnWorld(object? sender, RoutedEventArgs e) => Map.ResetView(_set.QthLon);

    private void OnCenterQth(object? sender, RoutedEventArgs e)
    {
        FollowToggle.IsChecked = false;
        _set.MapFollow = false;
        Map.CenterOn(_set.QthLon, Map.Zoom > 1.01 ? _set.QthLat : null);
    }

    private void OnFollow(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _set.MapFollow = FollowToggle.IsChecked == true;
        Tick();
    }

    private void OnFootprints(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _set.MapAllFootprints = FootprintToggle.IsChecked == true;
        Map.ShowAllFootprints = _set.MapAllFootprints;
        Map.InvalidateVisual();
    }

    private async void OnSettings(object? sender, RoutedEventArgs e)
    {
        var dlg = new SettingsWindow(_set);
        if (await dlg.ShowDialog<bool>(this))
        {
            _set.Save();
            Map.SetObserver(_set.Qth, QthLabel());
            _passesDirty = true;
            _radarPass = null;
            _radarKey = (-1, DateTime.MinValue);
            Tick();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _set.MapCenterLon = Map.CenterLon;
        _set.MapCenterLat = Map.CenterLat;
        _set.MapZoom = Map.Zoom;
        if (WindowState == WindowState.Normal)
        {
            _set.WindowWidth = Width;
            _set.WindowHeight = Height;
        }
        _set.Save();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _http.Dispose();
        base.OnClosed(e);
    }
}
