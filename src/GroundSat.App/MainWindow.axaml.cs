// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using GroundSat.App.Controls;
using GroundSat.Core.Astro;
using GroundSat.Core.Geo;
using GroundSat.Core.Orbit;
using GroundSat.Core.Cat;
using GroundSat.Core.Net;
using GroundSat.Core.Rotator;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

public partial class MainWindow : Window
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    private readonly AppSettings _set = AppSettings.Load();
    private readonly TleCatalog _catalog = new(Path.Combine(AppSettings.Folder, "tle.txt"));
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly TransmitterDb _tx = new(Path.Combine(AppSettings.Folder, "transmitters.json"),
                                             Path.Combine(AppSettings.Folder, "transmitters-user.json"));
    private int _txShownFor = -1;
    private bool _txUpdating;
    private DopplerMode _dopMode = DopplerMode.Full;
    private RotatorService? _rot;
    private RotatorTracker? _rotTracker;
    private string _rotKey = "";
    private (double Az, double? El, DateTime Utc)? _lastMove;
    private double? _isoRxHz;          // ISO: RX a terra fissato dall'operatore (ora: all'ingresso in ISO)
    private double? _satDownHz;        // frequenza ascoltata lato satellite scelta con la manopola (null = centro)
    private CatService? _cat;
    /// <summary>rigctld avviato da GroundSat per il CAT via Hamlib (null se esterno o non usato).</summary>
    private Rigctld? _hamlibd;
    private string _catKey = "";
    private int _dialSeen;
    private string? _catTxUuid;
    private string _catStatusShown = "";
    private double _lastRangeRate;
    private volatile RigSnapshot? _netRig;
    private volatile RotatorSnapshot? _netRot;
    private RigctldServer? _rigctld;
    private RotctldServer? _rotctld;
    private PstUdpServer? _pstServer;
    private string _netKey = "";
    private bool _dopUpdating;
    private readonly DispatcherTimer _timer;

    private TimeSpan _offset = TimeSpan.Zero;
    private readonly ObservableCollection<PassRow> _passRows = [];
    private bool _updatingLists;
    private bool _ready; // falso finché il costruttore non ha finito (gli eventi dei tasti scattano già in InitializeComponent)

    // passaggi: ricalcolati quando cambiano preferiti o QTH, o quando la tabella si esaurisce
    private int _passesVersion;
    private readonly AosWatcher _aos = new();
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
        StatusText.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) ShowMessage(); };
        _msgTimer = new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Background, (_, _) => HideMessage());
        _msgTimer.Stop();

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version is null ? "" : $"v{version.Major}.{version.Minor}.{version.Build}";
        Width = _set.WindowWidth;
        Height = _set.WindowHeight;

        PassList.ItemsSource = _passRows;
        InitPassFilter();
        FollowToggle.IsChecked = _set.MapFollow;
        FootprintToggle.IsChecked = _set.MapAllFootprints;
        Map.ShowAllFootprints = _set.MapAllFootprints;

        Map.SetObserver(_set.Qth, QthLabel());
        Map.SetView(double.IsNaN(_set.MapCenterLon) ? _set.QthLon : _set.MapCenterLon, _set.MapCenterLat, _set.MapZoom, _set.MapFitWorld);
        Map.SatelliteClicked += (_, id) => Select(id);
        Multi.Picked += OnMultiPick;
        Timeline.PassClicked += (_, p) => OnTimelinePass(p);
        Map.UserPanned += (_, _) => { if (FollowToggle.IsChecked == true) { FollowToggle.IsChecked = false; _set.MapFollow = false; } };

        _catalog.LoadCache();
        AddTestSatellite();
        AddRecommended();
        // primo avvio senza copia propria: se c'è SkyRoof, la sua copia dello stesso database
        _tx.Builtin.Add(TestSatellite.AprsTransmitter());
        _tx.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                              "Afreet", "Products", "SkyRoof", "Downloads", "transmitters.json"));
        RebuildSatRows();
        if (Enum.TryParse(_set.DopplerMode, out DopplerMode dm)) _dopMode = dm;
        ShowDopplerButtons(null);
        StartRotator();
        StartCat();
        StartServers();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        _ready = true;
        Tick();
        InitSdr();
        InitDecoder();
        InitAmsat();

        var maxAge = TimeSpan.FromHours(_set.TleMaxAgeHours);
        if (_catalog.Count == 0 || _catalog.LastUpdateUtc is not DateTime last || DateTime.UtcNow - last > maxAge ||
            !File.Exists(_tx.CacheFile) || DateTime.UtcNow - File.GetLastWriteTimeUtc(_tx.CacheFile) > maxAge)
            _ = UpdateTleAsync();
    }

    private DateTime Now => DateTime.UtcNow + _offset;

    /// <summary>Numero con segno sempre esplicito (+/−) e <paramref name="dec"/> decimali; −0,000 diventa +0,000.</summary>
    private static string Signed(double v, int dec) =>
        (Math.Round(v, dec) + 0.0).ToString("+0." + new string('0', dec) + ";−0." + new string('0', dec), It);

    /// <summary>
    /// Il satellite di prova APRS 144.800 (geostazionario fittizio sopra il QTH, vedi <see cref="TestSatellite"/>):
    /// si rifà all'avvio e quando cambia il QTH; la prima volta entra anche fra i preferiti.
    /// </summary>
    private void AddTestSatellite()
    {
        _catalog.Merge([TestSatellite.Geostationary(_set.QthLon, DateTime.UtcNow)]);
        if (!_set.TestSatelliteOffered)
        {
            _set.TestSatelliteOffered = true;
            if (!_set.Favorites.Contains(TestSatellite.NoradId)) _set.Favorites.Add(TestSatellite.NoradId);
        }
    }

    /// <summary>La prima volta i satelliti consigliati, sfoltiti, entrano fra i preferiti, in coda a quelli dell'operatore.</summary>
    private void AddRecommended()
    {
        if (_set.RecommendedOffered) return;
        _set.RecommendedOffered = true;
        var added = RecommendedSatellites.Default.Except(_set.Favorites).ToList();
        _set.Favorites.AddRange(added);
        _set.RecommendedAdded = _set.RecommendedAdded.Union(added).ToList();
    }

    private string QthLabel() =>
        (_set.Callsign.Length > 0 ? _set.Callsign + " · " : "") + Maidenhead.FromPoint(_set.QthLat, _set.QthLon);

    private TrackedSatellite? Selected => _catalog.Find(_set.SelectedId);

    // ---------------------------------------------------------------------------------------
    //  TLE
    // ---------------------------------------------------------------------------------------

    private async Task UpdateTleAsync()
    {
        StatusText.Text = "Scaricamento TLE da CelesTrak e SatNOGS…";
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
        try
        {
            string tleMsg = StatusText.Text ?? "";
            int m = await _tx.DownloadAsync(_http);
            StatusText.Text = tleMsg;
            _txShownFor = -1;
            _passesDirty = true;                    // le bande vengono dai trasmettitori
            StatusText.Text += $" Trasmettitori: {m} da SatNOGS" + (_tx.UserCount > 0 ? $", {_tx.UserCount} dal file dell'utente." : ".");
        }
        catch (Exception ex)
        {
            StatusText.Text += " Trasmettitori non aggiornati (" + ex.Message + ").";
        }
        finally
        {
            UpdateTleStatus();
            MatchAmsat();                           // i satelliti nuovi del catalogo
        }
    }

    /// <summary>Stato del catalogo: nel suggerimento sulla versione e, all'avvio, come messaggio.</summary>
    private void UpdateTleStatus()
    {
        string info;
        if (_catalog.LastUpdateUtc is DateTime d)
        {
            var age = DateTime.UtcNow - d;
            string a = age.TotalHours < 1 ? $"{(int)age.TotalMinutes} min" : age.TotalDays < 2 ? $"{(int)age.TotalHours} h" : $"{(int)age.TotalDays} giorni";
            info = $"Catalogo: {_catalog.Count} satelliti · TLE di {a} fa";
        }
        else info = "Nessun TLE: premere «Aggiorna TLE» in Impostazioni";
        ToolTip.SetTip(VersionText, info);
        if (!_catalogShown) { _catalogShown = true; StatusText.Text = info; }
    }

    // ---------------------------------------------------------------------------------------
    //  messaggi: 10 s in basso a sinistra sulla mappa, al posto del suggerimento d'uso
    // ---------------------------------------------------------------------------------------

    private readonly DispatcherTimer _msgTimer;
    private bool _catalogShown;

    private void ShowMessage()
    {
        bool any = !string.IsNullOrEmpty(StatusText.Text);
        StatusText.MaxWidth = Math.Max(200, Map.Bounds.Width - 80);   // non sotto i tasti della mappa
        StatusText.IsVisible = any;
        HintText.IsVisible = !any;
        ToolTip.SetTip(StatusText, any ? StatusText.Text : null);
        _msgTimer.Stop();
        if (any) _msgTimer.Start();
    }

    private void HideMessage()
    {
        _msgTimer.Stop();
        StatusText.IsVisible = false;
        HintText.IsVisible = true;
    }


    // ---------------------------------------------------------------------------------------
    //  elenco satelliti
    // ---------------------------------------------------------------------------------------

    /// <summary>Dopo un cambio di catalogo: il selezionato deve esistere.</summary>
    private void RebuildSatRows()
    {
        if (Selected is null && _catalog.Count > 0)
            _set.SelectedId = _set.Favorites.FirstOrDefault(id => _catalog.Find(id) is not null, _catalog.Satellites.First().NoradId);
        UpdateTleStatus();
    }

    private void OnPassSelection(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingLists) return;
        if (PassList.SelectedItem is not PassRow p) return;
        _driftChosen = p.Pass;
        Select(p.Pass.Satellite.NoradId);
    }

    private void Select(int id)
    {
        if (_catalog.Find(id) is null) return;
        _set.SelectedId = id;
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
        SyncExplore();
        SyncSdrMode(CurrentTx?.Uuid);   // anche a SDR fermo
        DecoderTick();
        ShowSky();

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
        UpdatePasses(t);
        UpdateMulti(t);
        RecordTick(selState is not null && selState.Look.ElDeg > _set.MinElevationDeg);
        UpdateDrift(t);
        AutoTick(t);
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
            DateTime aos = _set.UseLocalTime ? p.Aos.ToLocalTime() : p.Aos;
            RadarCaption.Text = p.IsActive(t)
                ? $"{sat!.Name} · passaggio in corso · max {p.MaxElDeg:0}°"
                : $"{sat!.Name} · AOS {aos:HH:mm} · max {p.MaxElDeg:0}°";
        }
        ToolTip.SetTip(RadarCaption, RadarCaption.Text);
    }

    private void UpdateData(DateTime t, TrackedSatellite? sat, SatState? s)
    {
        if (sat is null || s is null)
        {
            SatName.Text = sat?.Name ?? "—";
            SatNorad.Text = "";
            foreach (var tb in new[] { VAz, VEl, VRange, VRate, VDop2, VDop70, VAlt, VVel, VLat, VLon, VFoot, VSun, VNext })
                tb.Text = "—";
            VLoc.Text = "—";
            VRxDop.Text = VTxDop.Text = "";
            ShowTuningOffset(null);
            _aos.Reset();
            SatStatus.Text = sat is null ? "NESSUN TLE" : "NON PROPAGABILE";
            Rotator.SetState(double.NaN, double.NaN, false, _rot?.Position?.AzDeg, _rot?.Position?.ElDeg);
            UpdateCat(null, null);
            _netRig = null;
            return;
        }
        SatName.Text = sat.Name;
        SatNorad.Text = $"NORAD {sat.NoradId}";
        ToolTip.SetTip(SatName, $"{sat.Name} · NORAD {sat.NoradId}");
        RefreshTransmitters(sat.NoradId);
        var la = s.Look;
        bool inView = la.ElDeg > _set.MinElevationDeg;
        DecoderAos(sat.NoradId, inView);
        if (_aos.Update(sat.NoradId, la.ElDeg, _set.MinElevationDeg, Math.Abs(_offset.TotalSeconds) < 1)
            && _set.AosChime && OperatingSystem.IsWindows())
            Chime.Play(_set.SdrAudioDevice);
        SatStatus.Text = inView ? "IN VISTA" : la.ElDeg > 0 ? "SOTTO EL. MIN." : "SOTTO L'ORIZZONTE";
        var chip = inView ? Palette.Green : Palette.Dim;
        SatStatus.Foreground = chip;
        FitSatHead();
        SatStatusChip.BorderBrush = chip;

        IBrush vb = inView ? Palette.Green : Palette.Text;
        VAz.Text = la.AzDeg.ToString("0.0", It) + "°";
        VEl.Text = la.ElDeg.ToString("0.0", It) + "°";
        VRange.Text = la.RangeKm.ToString("#,0", It) + " km";
        VRate.Text = Signed(la.RangeRateKmS, 3) + " km/s";
        UpdateTransmitterFields(la.RangeRateKmS);
        var rp = _rot?.Position;
        Rotator.SetState(la.AzDeg, la.ElDeg, inView, rp?.AzDeg, rp?.ElDeg);
        UpdateRotator(t, la);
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

    /// <summary>Nome lungo: il numero NORAD lascia il posto (resta nel suggerimento) e il nome non finisce sotto lo stato.</summary>
    private void FitSatHead()
    {
        foreach (Control c in new Control[] { SatName, SatNorad, SatStatusChip })
        {
            if (c == SatNorad) c.IsVisible = true;
            c.MaxWidth = double.PositiveInfinity;
            c.InvalidateMeasure();
            c.Measure(Avalonia.Size.Infinity);
        }
        double room = SatHead.Bounds.Width - SatStatusChip.DesiredSize.Width - 8;
        if (room <= 0) return;
        SatNorad.IsVisible = SatName.DesiredSize.Width + SatNorad.DesiredSize.Width <= room;
        SatName.MaxWidth = room;
    }

    // ---------------------------------------------------------------------------------------
    //  beacon e transponder
    // ---------------------------------------------------------------------------------------

    /// <summary>Riempie il menu quando cambia il satellite (o dopo un aggiornamento del database).</summary>
    private void RefreshTransmitters(int noradId)
    {
        if (_txShownFor == noradId) return;
        _txShownFor = noradId;
        var items = _tx.ForSatellite(noradId).Select(t => new TxItem(t)).ToList();
        _txUpdating = true;
        TxCombo.ItemsSource = items;
        TxItem? pick = null;
        if (_set.SelectedTransmitter.TryGetValue(noradId, out var uuid))
            pick = items.FirstOrDefault(i => i.Tx.Uuid == uuid);
        TxCombo.SelectedItem = pick ?? items.FirstOrDefault(i => i.Tx.IsActive) ?? items.FirstOrDefault();
        TxCombo.PlaceholderText = items.Count == 0 ? "nessun trasmettitore noto" : "";
        _txUpdating = false;
        _isoRxHz = null;
        _satDownHz = null;
    }

    private void OnTxChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_txUpdating || !_ready) return;
        if (TxCombo.SelectedItem is TxItem i && i.Tx.NoradId is int id)
            _set.SelectedTransmitter[id] = i.Tx.Uuid;
        _autoDirty = true;
        _isoRxHz = null;
        _satDownHz = null;
        Tick();
    }

    /// <summary>
    /// Riga Doppler del pannello: con un trasmettitore scelto, frequenze RX e TX da impostare secondo
    /// la strategia (FULL/RX/TX/ISO); senza, lo scostamento a 145,9 e 435,0 MHz.
    /// </summary>
    private void UpdateTransmitterFields(double rangeRateKmS)
    {
        _lastRangeRate = rangeRateKmS;
        // kHz con separatore delle migliaia e passo di 10 Hz: 145.925,34
        static string K(double hz) => (hz / 1000).ToString("#,0.00", It);
        static string Dk(double hz) => Signed(hz / 1000, 3) + " kHz";
        var tx = (TxCombo.SelectedItem as TxItem)?.Tx;
        ShowDopplerButtons(tx);
        if (tx?.DownlinkHz is not null)
        {
            var eff = DopplerPlan.Effective(tx, _dopMode);
            if (eff == DopplerMode.Iso && _isoRxHz is null)   // si parte da dove sarebbe in FULL
                _isoRxHz = Doppler.Downlink(_satDownHz ?? tx.DownlinkHz.Value, rangeRateKmS);
            FollowDial(eff, rangeRateKmS);
            var r = DopplerPlan.Compute(tx, rangeRateKmS, _dopMode, _satDownHz, _isoRxHz);
            UpdateCat(tx, r);
            PublishRig(tx, r);
            ShowTuningOffset(DopplerPlan.TuningOffset(tx, r.SatDownHz));
            LDopA.Text = r.RxCorrected ? "RX ↓ downlink" : VRxOffset.IsVisible ? "RX ↓ fisso" : "RX ↓ downlink · fisso";
            VDop2.Text = K(r.RxHz);
            LDopB.Text = r.TxHz is null ? "TX ↑ uplink" : r.TxCorrected ? "TX ↑ uplink" : "TX ↑ uplink · fisso";
            VDop70.Text = r.TxHz is double t ? K(t) : "—";
            // Doppler vero sulle due frequenze del satellite (quanto si sposta il segnale), qualunque sia la strategia
            VRxDop.Text = "Doppler " + Dk(Doppler.Downlink(r.SatDownHz, rangeRateKmS) - r.SatDownHz);
            VTxDop.Text = r.SatUpHz is double up ? "Doppler " + Dk(Doppler.Downlink(up, rangeRateKmS) - up) : "";
        }
        else
        {
            UpdateCat(null, null);
            _netRig = null;
            ShowTuningOffset(null);
            LDopA.Text = "Doppler a 145,9 MHz";
            VDop2.Text = Signed(-145.9e6 * rangeRateKmS / Doppler.C / 1000, 3);
            LDopB.Text = "Doppler a 435,0 MHz";
            VDop70.Text = Signed(-435.0e6 * rangeRateKmS / Doppler.C / 1000, 3);
            VRxDop.Text = "nessun trasmettitore";
            VTxDop.Text = "";
        }
    }

    private void ShowTuningOffset(double? hz)
    {
        VRxOffset.IsVisible = hz is not null;
        if (hz is double h) VRxOffset.Text = $"Δ {Signed(h / 1000, 2)} kHz";
    }

    /// <summary>
    /// Tasti della strategia: acceso quello effettivo; ISO disabilitato dove non si applica (FM,
    /// beacon), senza cambiare la scelta salvata, che vale di nuovo sul prossimo transponder lineare.
    /// </summary>
    private void ShowDopplerButtons(Transmitter? tx)
    {
        var eff = tx is null ? _dopMode : DopplerPlan.Effective(tx, _dopMode);
        _dopUpdating = true;
        DopFull.IsChecked = eff == DopplerMode.Full;
        DopRx.IsChecked = eff == DopplerMode.RxFixed;
        DopTx.IsChecked = eff == DopplerMode.TxFixed;
        DopIso.IsChecked = eff == DopplerMode.Iso;
        DopIso.IsEnabled = tx is null || DopplerPlan.SupportsIso(tx);
        bool hasUp = tx?.UplinkLow is not null;
        DopRx.IsEnabled = DopTx.IsEnabled = tx is null || hasUp;
        _dopUpdating = false;
    }

    private void OnDopplerMode(object? sender, RoutedEventArgs e)
    {
        if (_dopUpdating || !_ready || sender is not ToggleButton b) return;
        if (b.IsChecked != true) { ShowDopplerButtons((TxCombo.SelectedItem as TxItem)?.Tx); return; } // resta acceso
        if (!Enum.TryParse(b.Tag as string, out DopplerMode m)) return;
        _dopMode = m;
        _set.DopplerMode = m.ToString();   // salvata solo per scelta dell'operatore
        _isoRxHz = null;                   // entrando in ISO l'RX si ferma dove si trova in quell'istante
        Tick();
    }

    /// <summary>Apre il file dei trasmettitori dell'utente (pulsante in Impostazioni › Satelliti).</summary>
    private void EditTransmitters()
    {
        try
        {
            if (!File.Exists(_tx.UserFile)) _tx.Load();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_tx.UserFile) { UseShellExecute = true });
            StatusText.Text = "File dei trasmettitori dell'utente aperto: salvato, viene riletto con «Aggiorna TLE» o al riavvio.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Impossibile aprire " + _tx.UserFile + " (" + ex.Message + ").";
        }
    }

    // ---------------------------------------------------------------------------------------
    //  rotore
    // ---------------------------------------------------------------------------------------

    private bool UsesPst => _set.RotatorType == "PstRotator";
    private string RotWhere => UsesPst ? $"PstRotator {_set.RotatorPstHost}" : _set.RotatorPort;

    private RotatorConfig RotConfig() => new()
    {
        HasElevation = _set.RotatorHasElevation,
        MinAzDeg = 0,
        MaxAzDeg = UsesPst ? 360 : _set.RotatorMaxAz,   // il fine corsa lo gestisce PstRotator
        ToleranceDeg = _set.RotatorToleranceDeg,
        PrepositionMinutes = _set.RotatorPrepositionMin,
    };

    /// <summary>Apre (o riapre, se sono cambiate porta, velocità o tipo) il collegamento al rotore.</summary>
    private void StartRotator()
    {
        string key = _set.RotatorEnabled
            ? $"{_set.RotatorType}|{_set.RotatorPort}|{_set.RotatorBaud}|{_set.RotatorHasElevation}|{_set.RotatorPstHost}|{_set.RotatorPstPort}" : "";
        if (_rotTracker is null) _rotTracker = new RotatorTracker(RotConfig());
        else _rotTracker.Config = RotConfig();
        if (key == _rotKey) return;
        _rotKey = key;
        TrackToggle.IsChecked = false;
        _rot?.Dispose();
        _rot = null;
        if (!_set.RotatorEnabled) return;
        bool el = _set.RotatorHasElevation;
        if (UsesPst)
        {
            string host = _set.RotatorPstHost;
            int pport = _set.RotatorPstPort;
            _rot = new RotatorService(() => new PstRotatorBackend(host, pport, el));
        }
        else
        {
            string port = _set.RotatorPort;
            int baud = _set.RotatorBaud;
            _rot = new RotatorService(() => new SerialRotatorLink(port, baud), el);
        }
    }

    private void UpdateRotator(DateTime t, LookAngles la)
    {
        _netRot = _rot?.Position is RotatorPosition np ? new RotatorSnapshot(np.AzDeg, np.ElDeg, TrackToggle.IsChecked == true) : null;
        if (_rot is null)
        {
            Rotator.SetStatus("rotore non attivo (Impostazioni › Rotore)", false);
            return;
        }
        bool sim = Math.Abs(_offset.TotalSeconds) >= 1;
        string where = $"{RotWhere} · ";
        if (!_rot.Connected || _rot.Position is not RotatorPosition pos)
        {
            Rotator.SetStatus(where + _rot.Status, false);
            return;
        }
        bool tracking = TrackToggle.IsChecked == true;
        Rotator.SetStatus(where + (tracking ? (sim ? "TRACK sospeso: tempo simulato" : "TRACK") : "collegato"), true);
        if (!tracking || sim || _rotTracker is null) return;

        var path = _radarTrack.Select(p => p.Az).ToList();
        var target = _rotTracker.Target(la.AzDeg, la.ElDeg, _set.MinElevationDeg, _radarPass, path, _radarPass?.Aos, t, pos);
        if (target is not RotatorTarget tg) return;
        // non ripetere lo stesso comando mentre il rotore ci sta andando (al più ogni 10 s)
        if (_lastMove is { } lm && Math.Abs(lm.Az - tg.AzDeg) < 1 && Math.Abs((lm.El ?? 0) - (tg.ElDeg ?? 0)) < 1 &&
            (DateTime.UtcNow - lm.Utc).TotalSeconds < 10)
            return;
        _rot.Move(tg.AzDeg, tg.ElDeg);
        _lastMove = (tg.AzDeg, tg.ElDeg, DateTime.UtcNow);
        StatusText.Text = $"Rotore: {tg.Reason}, comando AZ {tg.AzDeg:0}°" + (tg.ElDeg is double e ? $" EL {e:0}°" : "");
    }

    private void OnTrack(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _lastMove = null;
        if (TrackToggle.IsChecked == true && _rot is null)
        {
            TrackToggle.IsChecked = false;
            StatusText.Text = "Rotore non attivo: collegarlo in Impostazioni › Rotore.";
        }
        Tick();
    }

    private void OnRotStop(object? sender, RoutedEventArgs e)
    {
        TrackToggle.IsChecked = false;
        _lastMove = null;
        _rot?.Stop();
        StatusText.Text = "Rotore: STOP.";
    }

    private void OnPark(object? sender, RoutedEventArgs e)
    {
        TrackToggle.IsChecked = false;
        if (_rot is null) { StatusText.Text = "Rotore non attivo: collegarlo in Impostazioni › Rotore."; return; }
        double az = _rotTracker?.IntoTravel(_set.RotatorParkAz, _rot.Position?.AzDeg ?? 0) ?? _set.RotatorParkAz;
        _rot.Move(az, _set.RotatorHasElevation ? _set.RotatorParkEl : null);
        StatusText.Text = $"Rotore: parcheggio AZ {az:0}°" + (_set.RotatorHasElevation ? $" EL {_set.RotatorParkEl:0}°" : "");
    }

    // ---------------------------------------------------------------------------------------
    //  CAT radio
    // ---------------------------------------------------------------------------------------

    private RadioModel CatModel() => Enum.TryParse(_set.CatRadio, out RadioModel m) ? m : RadioModel.Ic7000;

    /// <summary>(Ri)apre il collegamento con la radio se è cambiata la configurazione; CAT resta spento.</summary>
    private void StartCat()
    {
        string key = _set.CatEnabled ? $"{_set.CatRadio}|{_set.CatPort}|{_set.CatBaud}|{_set.CatCivAddress}|{_set.CatStepHz}|{_set.CatTxStepHz}|{_set.CatSetModes}" : "";
        if (_set.CatEnabled && CatModel() == RadioModel.Hamlib)
            key += $"|{_set.HamlibExe}|{_set.HamlibRig}|{_set.HamlibVfo}|{_set.HamlibCiv}|{_set.HamlibExternal}|{_set.HamlibHost}|{_set.HamlibPort}";
        if (key == _catKey && (_cat is not null || key == "")) return;
        FtClose();                                                // il PTT passa da questo collegamento
        _catKey = key;
        _cat?.Dispose();
        _cat = null;
        _hamlibd?.Dispose();
        _hamlibd = null;
        CatToggle.IsChecked = false;
        _catStatusShown = "";
        if (!_set.CatEnabled) { ShowCatState(); return; }
        var model = CatModel();
        byte? civ = byte.TryParse(_set.CatCivAddress, System.Globalization.NumberStyles.HexNumber, It, out byte a) ? a : null;
        string port = _set.CatPort;
        int baud = _set.CatBaud;
        bool rts = model == RadioModel.Ts2000;
        var opt = new CatOptions { StepHz = Math.Max(1, _set.CatStepHz), HalfDuplexTxStepHz = Math.Max(1, _set.CatTxStepHz), SetModes = _set.CatSetModes };
        if (model == RadioModel.Hamlib)
        {
            // rigctld avviato da noi (e chiuso con il CAT) o già in funzione; il servizio si ricollega da solo
            string host = _set.HamlibHost;
            int tcp = _set.HamlibPort;
            Rigctld? rig = null;
            if (!_set.HamlibExternal)
            {
                string exe = string.IsNullOrWhiteSpace(_set.HamlibExe) ? Rigctld.Find() ?? "rigctld.exe" : _set.HamlibExe;
                rig = _hamlibd = new Rigctld(exe, _set.HamlibRig, port, baud, tcp, _set.HamlibCiv);
                host = "127.0.0.1";
            }
            var vfo = _set.HamlibVfo == "MainSub" ? HamlibVfoMode.MainSub : HamlibVfoMode.Split;
            _cat = new CatService(() =>
            {
                rig?.EnsureRunning();
                return new TcpCatPort(host, tcp);
            }, new HamlibDriver(vfo), opt);
        }
        else
            _cat = new CatService(() => new SerialCatPort(port, baud, rts), RadioDrivers.Create(model, civ), opt);
        ShowCatState();
    }

    /// <summary>
    /// Giro di manopola sulla radio: in ISO diventa il nuovo RX fisso; negli altri modi sposta la
    /// frequenza ascoltata lato satellite (togliendo il Doppler se l'RX è corretto), e il TX la segue.
    /// </summary>
    private void FollowDial(DopplerMode eff, double rangeRateKmS)
    {
        if (_cat?.Dial is not { } d || d.Seq == _dialSeen) return;
        _dialSeen = d.Seq;
        if (!_set.CatFollowDial || CatToggle.IsChecked != true || Math.Abs(_offset.TotalSeconds) >= 1) return;
        if (eff == DopplerMode.Iso) _isoRxHz = d.Hz;
        else if (eff == DopplerMode.RxFixed) _satDownHz = d.Hz;
        else _satDownHz = d.Hz / (1 - rangeRateKmS / Doppler.C);
        StatusText.Text = $"CAT: sintonia dalla radio {(d.Hz / 1000.0).ToString("#,0.0", It)} kHz";
    }

    /// <summary>Manda alla radio le frequenze calcolate; in pausa senza trasmettitore, con CAT spento o in tempo simulato.</summary>
    private void UpdateCat(Transmitter? tx, DopplerResult? r)
    {
        ShowCatState();
        if (_cat is null) return;
        bool sim = Math.Abs(_offset.TotalSeconds) >= 1;
        if (tx is null || r is null || CatToggle.IsChecked != true || sim) { _cat.SetTarget(null); return; }
        if (tx.Uuid != _catTxUuid) { _catTxUuid = tx.Uuid; _cat.Invalidate(); }
        var (rxMode, txMode) = CatModes.For(tx);
        _cat.SetTarget(new CatTarget((long)Math.Round(r.RxHz), r.TxHz is double t ? (long)Math.Round(t) : null,
                                     rxMode, txMode, _dialSeen));
    }

    private void ShowCatState()
    {
        if (_cat is null)
        {
            CatToggle.Classes.Set("catoff", true);
            CatToggle.Classes.Set("caterr", false);
            ToolTip.SetTip(CatToggle, "Radio non attiva: Impostazioni › Radio");
            return;
        }
        string where = _cat.Model == RadioModel.Hamlib
            ? $"Hamlib {_set.HamlibRigName}" + (_set.HamlibExternal ? $" su {_set.HamlibHost}:{_set.HamlibPort}" : $" {_set.CatPort}")
            : $"{Radios.Name(_cat.Model)} {_set.CatPort}";
        string st = _cat.Status;
        if (Math.Abs(_offset.TotalSeconds) >= 1 && CatToggle.IsChecked == true) st = "CAT sospeso: tempo simulato";
        CatToggle.Classes.Set("catoff", false);
        CatToggle.Classes.Set("caterr", !_cat.Connected);
        string rx = _cat.RadioRxHz is long hz ? $" · RX radio {(hz / 1000.0).ToString("#,0.0", It)} kHz" : "";
        ToolTip.SetTip(CatToggle, $"{where}: {st}{rx}");
        string shown = $"{where}: {st}";
        if (shown != _catStatusShown && !st.StartsWith("collegata, CAT attivo", StringComparison.Ordinal) && !st.StartsWith("sintonia", StringComparison.Ordinal))
            StatusText.Text = "CAT " + shown;
        _catStatusShown = shown;
    }

    private void OnCat(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        if (CatToggle.IsChecked == true && _cat is null)
        {
            CatToggle.IsChecked = false;
            StatusText.Text = "Radio non attiva: collegarla in Impostazioni › Radio.";
            return;
        }
        _cat?.Invalidate();
        _catTxUuid = null;
        Tick();
    }

    // ---------------------------------------------------------------------------------------
    //  server per altri programmi: rigctld, rotctld, UDP di PstRotator
    // ---------------------------------------------------------------------------------------

    /// <summary>Ponte fra i thread dei server e la finestra: letture dalle istantanee, comandi sul thread UI.</summary>
    private sealed class Endpoints(MainWindow w) : IRigEndpoint, IRotatorEndpoint
    {
        RigSnapshot? IRigEndpoint.Snapshot => w._netRig;
        RotatorSnapshot? IRotatorEndpoint.Snapshot => w._netRot;

        public bool SetRxHz(long hz)
        {
            if (w._netRig is null) return false;
            Dispatcher.UIThread.Post(() => w.ExternalTune(hz));
            return true;
        }

        public bool SetPosition(double azDeg, double? elDeg)
        {
            if (w._rot is null) return false;
            Dispatcher.UIThread.Post(() => w.ExternalMove(azDeg, elDeg));
            return true;
        }

        public void Stop() => Dispatcher.UIThread.Post(() => w.OnRotStop(null, new RoutedEventArgs()));
        public void Park() => Dispatcher.UIThread.Post(() => w.OnPark(null, new RoutedEventArgs()));
        public void SetTracking(bool on) => Dispatcher.UIThread.Post(() => w.TrackToggle.IsChecked = on);
    }

    private static readonly Dictionary<CatMode, (string Name, int Passband)> HamlibModes = new()
    {
        [CatMode.Usb] = ("USB", 2400), [CatMode.Lsb] = ("LSB", 2400), [CatMode.Cw] = ("CW", 500),
        [CatMode.Fm] = ("FM", 15000), [CatMode.Am] = ("AM", 8000),
    };

    private void PublishRig(Transmitter tx, DopplerResult r)
    {
        var (rxMode, _) = CatModes.For(tx);
        var (name, pb) = HamlibModes[rxMode ?? CatMode.Usb];
        _netRig = new RigSnapshot((long)Math.Round(r.RxHz), r.TxHz is double t ? (long)Math.Round(t) : null, name, pb);
    }

    /// <summary>Un programma esterno ha sintonizzato: come la manopola della radio.</summary>
    private void ExternalTune(long hz)
    {
        if ((TxCombo.SelectedItem as TxItem)?.Tx is not { } tx) return;
        var eff = DopplerPlan.Effective(tx, _dopMode);
        if (eff == DopplerMode.Iso) _isoRxHz = hz;
        else if (eff == DopplerMode.RxFixed) _satDownHz = hz;
        else _satDownHz = hz / (1 - _lastRangeRate / Doppler.C);
        _cat?.Invalidate();
        Tick();
    }

    private void ExternalMove(double azDeg, double? elDeg)
    {
        if (_rot is null) return;
        TrackToggle.IsChecked = false;
        _lastMove = null;
        double az = _rotTracker?.IntoTravel(azDeg, _rot.Position?.AzDeg ?? 0) ?? azDeg;
        double? el = _set.RotatorHasElevation ? elDeg : null;
        _rot.Move(az, el);
        StatusText.Text = $"Rotore: comando esterno AZ {az:0}°" + (el is double e ? $" EL {e:0}°" : "");
    }

    private void StartServers()
    {
        string key = $"{_set.NetRigctld}|{_set.NetRigctldPort}|{_set.NetRotctld}|{_set.NetRotctldPort}|{_set.NetPstServer}|{_set.NetPstPort}|{_set.NetLocalOnly}|{_set.RotatorMaxAz}|{_set.RotatorType}";
        if (key == _netKey) return;
        _netKey = key;
        StopServers();
        var ep = new Endpoints(this);
        bool local = _set.NetLocalOnly;
        var errors = new List<string>();
        void Try(string what, int port, Action start)
        {
            try { start(); }
            catch (System.Net.Sockets.SocketException) { errors.Add($"{what} porta {port} già occupata"); }
        }
        if (_set.NetRigctld) Try("rigctld", _set.NetRigctldPort, () => _rigctld = new RigctldServer(ep, _set.NetRigctldPort, local));
        if (_set.NetRotctld)
        {
            var lim = new RotatorLimits(0, UsesPst ? 360 : _set.RotatorMaxAz, 0, _set.RotatorHasElevation ? 180 : 90);
            Try("rotctld", _set.NetRotctldPort, () => _rotctld = new RotctldServer(ep, lim, _set.NetRotctldPort, local));
        }
        if (_set.NetPstServer)
        {
            if (UsesPst && _set.NetPstPort == _set.RotatorPstPort)
                errors.Add("UDP PstRotator: porta uguale a quella del PstRotator che comanda il rotore");
            else Try("UDP PstRotator", _set.NetPstPort, () => _pstServer = new PstUdpServer(ep, _set.NetPstPort, local));
        }
        if (errors.Count > 0) StatusText.Text = "Server non avviati: " + string.Join("; ", errors) + ".";
    }

    private void StopServers()
    {
        _rigctld?.Dispose(); _rigctld = null;
        _rotctld?.Dispose(); _rotctld = null;
        _pstServer?.Dispose(); _pstServer = null;
    }

    private static string Countdown(TimeSpan d)
    {
        if (d < TimeSpan.Zero) d = TimeSpan.Zero;
        return d.TotalHours >= 1 ? $"{(int)d.TotalHours} h {d.Minutes:00} m" : $"{d.Minutes}:{d.Seconds:00}";
    }

    private void UpdatePasses(DateTime t)
    {
        // la tabella copre 24 ore da _passesFrom: si ricalcola se è cambiato qualcosa, se il tempo
        // (anche simulato) torna indietro, dopo 6 ore, o se la tabella è vuota da più di 15 minuti
        if (_set.PassOnlySelected && _passShownId != _set.SelectedId)
        {
            if (_passIds.Contains(_set.SelectedId)) FillPassRows(); else _passesDirty = true;     // non è fra i preferiti calcolati
        }
        bool stale = t < _passesFrom || _allPasses.Count == 0 && t - _passesFrom > TimeSpan.FromMinutes(15);
        if (_passesDirty || stale || (t - _passesFrom) > TimeSpan.FromHours(6))
        {
            _passesDirty = false;
            _passesFrom = t;
            int version = ++_passesVersion;
            var sats = _set.Favorites.Select(id => _catalog.Find(id)).OfType<TrackedSatellite>()
                .Where(s => DownlinkBand.Passes(_set.PassBands, _tx.ForSatellite(s.NoradId))).ToList();
            int extra = _set.PassOnlySelected && Selected is { } only && sats.All(s => s.NoradId != only.NoradId) ? only.NoradId : -1;
            if (extra >= 0) sats.Add(Selected!);
            _passIds = sats.Select(s => s.NoradId).ToHashSet();
            _passShownId = _set.SelectedId;
            var qth = _set.Qth;
            double minEl = _set.MinElevationDeg;
            if (!_multi) PassesCaption.Text = "calcolo…";
            PassesEmpty.IsVisible = false;
            Task.Run(() =>
            {
                var all = new List<SatPass>();
                foreach (var s in sats)
                    all.AddRange(PassPredictor.Predict(s, qth, t, TimeSpan.FromHours(24), minEl));
                all.Sort((a, b) => a.Aos.CompareTo(b.Aos));
                var lights = all.Select(PassLight.Of).ToList();
                // curve d'elevazione per la linea temporale: ~80 campioni a passaggio
                var hills = all.Select((p, i) =>
                {
                    var step = TimeSpan.FromSeconds(Math.Clamp(p.Duration.TotalSeconds / 80, 5, 60));
                    var pts = new List<(DateTime, double)>();
                    for (var u = p.Aos; u < p.Los; u += step) pts.Add((u, Math.Max(0, p.Satellite.Elevation(u, qth))));
                    pts.Add((p.Los, 0));
                    return new TimelinePass(p.Satellite.NoradId, p.Satellite.Name, p.Aos, p.Los, p.Tca, p.MaxElDeg, pts.ToArray(), lights[i].Shadow);
                }).Where(h => h.Id != extra).ToList();
                return (all, hills, lights);
            }).ContinueWith(task =>
            {
                if (version != _passesVersion || task.IsFaulted) return;
                _allPasses.Clear();
                var (passes, hills, lights) = task.Result;
                foreach (var (p, light) in passes.Zip(lights))
                    _allPasses.Add(new PassRow(p, _set.UseLocalTime, light, _set.SunOnly.Contains(p.Satellite.NoradId)) { Extra = p.Satellite.NoradId == extra });
                _timeline = hills;
                FillPassRows();
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return;
        }

        // passaggi conclusi fuori dalla tabella
        _allPasses.RemoveAll(r => r.Pass.Los < t);
        _updatingLists = true;
        for (int i = _passRows.Count - 1; i >= 0; i--)
            if (_passRows[i].Pass.Los < t) _passRows.RemoveAt(i);
        _updatingLists = false;
        foreach (var r in _passRows) r.Update(t, _set.SelectedId, PassesTight);
        Timeline.SetData(_timeline, t, _set.SelectedId, _set.UseLocalTime);
    }

    // ---------------------------------------------------------------------------------------
    //  tasti
    // ---------------------------------------------------------------------------------------

    private void OnTimeStep(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out int minutes))
        {
            if (_replay is not null) { StatusText.Text = "Durante il riascolto l'ora è quella della registrazione"; return; }
            _offset += TimeSpan.FromMinutes(minutes);
            _meter = null;                                   // le letture in corso sono dell'ora di prima
            Tick();
        }
    }

    private void OnTimeNow(object? sender, RoutedEventArgs e)
    {
        if (_replay is not null) { EndReplay("fermato"); return; }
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

    private async void OnSettings(object? sender, RoutedEventArgs e) => await OpenSettings();

    private async Task OpenSettings(bool openApps = false)
    {
        int oldSel = _set.SelectedId;
        var dlg = new SettingsWindow(_set, _catalog, UpdateTleAsync, editTransmitters: EditTransmitters, openApps: openApps, amsat: _amsat);
        if (await dlg.ShowDialog<bool>(this))
        {
            if (_set.Save() is string err) StatusText.Text = "Impostazioni non salvate: " + err;
            if (_set.SelectedId != oldSel) Select(_set.SelectedId);
            StartRotator();
            StartCat();
            StartServers();
            RestartSdr();                                         // sorgente, velocità e uscita audio subito
            Map.SetObserver(_set.Qth, QthLabel());
            AddTestSatellite();                                   // il QTH può essere cambiato
            _passesDirty = true;
            _radarPass = null;
            _radarKey = (-1, DateTime.MinValue);
            SyncDecoderChoices(force: true);
            RefreshGallery(force: true);
            AutoChanged();                                        // preferiti e orari della scheda Auto
            RefreshSaved();
            Tick();
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        FitToScreen();
    }

    /// <summary>
    /// Su uno schermo piccolo o ingrandito (portatili) la finestra non supera l'area di lavoro:
    /// altrimenti la barra del titolo resta fuori, in alto.
    /// </summary>
    private void FitToScreen()
    {
        if (WindowState != WindowState.Normal || (Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen) return;
        double k = screen.Scaling;
        var area = screen.WorkingArea;
        var frame = FrameSize ?? ClientSize;                     // con barra del titolo e bordi
        double fw = Math.Max(0, frame.Width - ClientSize.Width), fh = Math.Max(0, frame.Height - ClientSize.Height);
        double maxW = area.Width / k - fw;
        double maxH = area.Height / k - fh;
        if (ClientSize.Width <= maxW && ClientSize.Height <= maxH) return;
        MinWidth = Math.Min(MinWidth, maxW);
        MinHeight = Math.Min(MinHeight, maxH);
        Width = Math.Min(ClientSize.Width, maxW);
        Height = Math.Min(ClientSize.Height, maxH);
        double w = Width + fw, h = Height + fh;
        Position = new Avalonia.PixelPoint(area.X + (int)Math.Max(0, (area.Width - w * k) / 2),
                                           area.Y + (int)Math.Max(0, (area.Height - h * k) / 2));
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        EndAuto("chiusura");
        EndReplay("", closing: true);
        CloseExplore();
        _set.MapCenterLon = Map.CenterLon;
        _set.MapCenterLat = Map.CenterLat;
        _set.MapZoom = Map.Zoom;
        _set.MapFitWorld = Map.FitWorld;
        if (WindowState == WindowState.Normal)
        {
            _set.WindowWidth = Width;
            _set.WindowHeight = Height;
        }
        _set.Save();
        base.OnClosing(e);
    }

    /// <summary>
    /// Per la cascata SDR, ricalcolato ogni 50 ms: la frequenza ascoltata lato satellite (quella della
    /// strategia FULL/RX/TX/ISO in uso) riportata a terra con il range-rate di questo istante.
    /// </summary>
    private SdrTarget? SdrTargetNow() => _autoRun is { } a ? SatTarget(a.Sat, a.Tx, auto: true) : ChosenTargetNow();

    /// <summary>Quello scelto dall'operatore, anche mentre l'SDR segue un passaggio automatico.</summary>
    private SdrTarget? ChosenTargetNow() => _set.SdrTerra ? TerraTarget()
        : Selected is { } sat && (TxCombo.SelectedItem as TxItem)?.Tx is { } tx ? SatTarget(sat, tx, auto: false) : null;

    private SdrTarget? SatTarget(TrackedSatellite sat, Transmitter tx, bool auto)
    {
        if (tx.DownlinkHz is not double nominal) return null;
        var st = sat.Compute(Now, _set.Qth);
        if (st is null) return null;
        double rr = st.Look.RangeRateKmS;
        var r = auto ? DopplerPlan.Compute(tx, rr, DopplerMode.Full) : DopplerPlan.Compute(tx, rr, _dopMode, _satDownHz, _isoRxHz);
        var (rxMode, _) = CatModes.For(tx);
        bool manual = _set.SdrModeByTx.TryGetValue(tx.Uuid, out var m) && Enum.TryParse(m, out CatMode chosen);
        var mode = manual ? Enum.Parse<CatMode>(m!) : rxMode ?? CatMode.Usb;
        double pb = HamlibModes[mode].Passband;
        double shift = mode == CatMode.Usb ? 1500 : mode == CatMode.Lsb ? -1500 : 0;   // audio 300…2700 Hz
        string modeText = $"{HamlibModes[mode].Name} {(pb >= 1000 ? (pb / 1000).ToString("0.#", It) + " kHz" : pb.ToString("0", It) + " Hz")}";
        string autoName = HamlibModes[rxMode ?? CatMode.Usb].Name;
        string modeWhy = manual ? "scelto a mano" : string.IsNullOrWhiteSpace(tx.Mode) ? "SatNOGS non indica il modo: USB"
                                                                                       : $"SatNOGS: {tx.Mode} → {autoName}";
        // Doppler spento (scelta per trasmettitore): cursore sulla frequenza lato satellite, la traccia scorre
        bool dop = auto || !_set.SdrNoDopplerTx.Contains(tx.Uuid);
        // banda passante del transponder, trattata come il cursore: corretta per il Doppler solo se acceso
        double bandLo = double.NaN, bandHi = double.NaN;
        if (tx.IsTransponder && tx.DownlinkLow is double dl && tx.DownlinkHigh is double dh && dh > dl)
            (bandLo, bandHi) = dop ? (Doppler.Downlink(dl, rr), Doppler.Downlink(dh, rr)) : (dl, dh);
        return new SdrTarget($"{sat.Name} · {tx.Label}", nominal, dop ? Doppler.Downlink(r.SatDownHz, rr) : r.SatDownHz, pb, shift,
                             st.Look.ElDeg > _set.MinElevationDeg, tx.Uuid, modeText, autoName, modeWhy, mode, bandLo, bandHi, Doppler.Downlink(nominal, rr));
    }

    protected override void OnClosed(EventArgs e)
    {
        FtClose();
        StopDecoder();
        FlushDecodeLog();
        StopSdr();
        _timer.Stop();
        _rot?.Dispose();
        _cat?.Dispose();
        _hamlibd?.Dispose();
        DisposeApps();
        StopServers();
        _http.Dispose();
        base.OnClosed(e);
    }
}
