// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GroundSat.Core.Cat;
using GroundSat.Core.Geo;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _set;
    private bool _syncing;

    // scheda Satelliti: le modifiche valgono solo con «Salva»
    private readonly TleCatalog? _catalog;
    private readonly Func<Task>? _updateTle;
    private readonly HashSet<int> _favorites;
    private readonly AmsatStatus? _amsat;
    private readonly HashSet<int> _sunOnly;
    private readonly HashSet<int> _recAdded;                  // preferiti aggiunti in blocco dai consigliati
    private readonly List<SatRow> _allRows = [];
    private readonly ObservableCollection<SatRow> _shownRows = [];
    private int _selectedId;
    private bool _ready;

    /// <summary>Costruttore per il designer.</summary>
    public SettingsWindow() : this(new AppSettings(), null, null) { }

    /// <param name="updateTle">Aggiornamento dei TLE della finestra principale (pulsante della scheda Satelliti).</param>
    /// <param name="editTransmitters">Apre il file dei trasmettitori dell'utente (pulsante della scheda Satelliti).</param>
    public SettingsWindow(AppSettings settings, TleCatalog? catalog, Func<Task>? updateTle, bool openSatellites = false,
                          Action? editTransmitters = null, bool openApps = false, AmsatStatus? amsat = null)
    {
        InitializeComponent();
        _amsat = amsat;
        AmsatToggle.IsVisible = amsat is not null;
        _editTransmitters = editTransmitters;
        var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        InfoVersion.Text = v is null ? "" : $"v{v.Major}.{v.Minor}.{v.Build}";
        TxFileButton.IsVisible = editTransmitters is not null;
        _set = settings;
        _catalog = catalog;
        _updateTle = updateTle;
        _favorites = settings.Favorites.ToHashSet();
        _recAdded = settings.RecommendedAdded.ToHashSet();
        _sunOnly = settings.SunOnly.ToHashSet();
        _selectedId = settings.SelectedId;
        SatList.ItemsSource = _shownRows;
        SatList.SelectionChanged += (_, _) => { if (_ready && SatList.SelectedItem is SatRow r) _selectedId = r.Sat.NoradId; ShowSunOnly(); };
        TleButton.IsEnabled = updateTle is not null;
        RebuildRows();
        if (openSatellites) Tabs.SelectedIndex = 1;
        if (openApps) Tabs.SelectedItem = AppsTab;
        _syncing = true;
        CallBox.Text = settings.Callsign;
        LatBox.Text = F(settings.QthLat, "0.0000");
        LonBox.Text = F(settings.QthLon, "0.0000");
        AltBox.Text = F(settings.QthAltM, "0");
        LocBox.Text = Maidenhead.FromPoint(settings.QthLat, settings.QthLon);
        MinElBox.Text = F(settings.MinElevationDeg, "0.#");
        TleAgeBox.Text = F(settings.TleMaxAgeHours, "0.#");
        LocalTimeBox.IsChecked = settings.UseLocalTime;
        AosChimeBox.IsChecked = settings.AosChime;
        RotEnabledBox.IsChecked = settings.RotatorEnabled;
        var ports = System.IO.Ports.SerialPort.GetPortNames().OrderBy(p => p.Length).ThenBy(p => p).ToList();
        if (!ports.Contains(settings.RotatorPort)) ports.Insert(0, settings.RotatorPort);
        RotPortBox.ItemsSource = ports;
        RotPortBox.SelectedItem = settings.RotatorPort;
        RotBaudBox.Text = settings.RotatorBaud.ToString(CultureInfo.InvariantCulture);
        RotElBox.IsChecked = settings.RotatorHasElevation;
        RotTypeBox.SelectedIndex = settings.RotatorType == "PstRotator" ? 1 : 0;
        RotPstHostBox.Text = settings.RotatorPstHost;
        RotPstPortBox.Text = settings.RotatorPstPort.ToString(CultureInfo.InvariantCulture);
        ShowRotType();
        NetRigBox.IsChecked = settings.NetRigctld;
        NetRigPortBox.Text = settings.NetRigctldPort.ToString(CultureInfo.InvariantCulture);
        NetRotBox.IsChecked = settings.NetRotctld;
        NetRotPortBox.Text = settings.NetRotctldPort.ToString(CultureInfo.InvariantCulture);
        NetPstBox.IsChecked = settings.NetPstServer;
        NetPstPortBox.Text = settings.NetPstPort.ToString(CultureInfo.InvariantCulture);
        NetLocalBox.IsChecked = settings.NetLocalOnly;
        SelectTag(SdrSourceBox, settings.SdrSource);
        SelectTag(SdrRateBox, settings.SdrSampleRate.ToString(CultureInfo.InvariantCulture));
        SelectTag(SdrRtlRateBox, settings.RtlSampleRate.ToString(CultureInfo.InvariantCulture));
        ShowSdrSource();
        SelectTag(SdrGainModeBox, settings.SdrGainMode);
        SdrBiasBox.IsChecked = settings.SdrBiasTee;
        var outs = new List<string> { "Predefinita di Windows" };
        if (OperatingSystem.IsWindows())
            try { outs.AddRange(AudioOut.Devices()); } catch (Exception) { }
        if (settings.SdrAudioDevice.Length > 0 && !outs.Contains(settings.SdrAudioDevice)) outs.Add(settings.SdrAudioDevice);
        SdrAudioBox.ItemsSource = outs;
        SdrAudioBox.SelectedItem = settings.SdrAudioDevice.Length > 0 ? settings.SdrAudioDevice : outs[0];
        var txOuts = new List<string> { "Nessuna (non si trasmette)" };
        txOuts.AddRange(outs.Skip(1));
        if (settings.FtTxAudio.Length > 0 && !txOuts.Contains(settings.FtTxAudio)) txOuts.Add(settings.FtTxAudio);
        FtAudioBox.ItemsSource = txOuts;
        FtAudioBox.SelectedItem = settings.FtTxAudio.Length > 0 ? settings.FtTxAudio : txOuts[0];
        SelectTag(FtPttBox, settings.FtPtt);
        FtPttPortBox.IsVisible = settings.FtPtt is "Rts" or "Dtr";
        RotMaxAzBox.Text = F(settings.RotatorMaxAz, "0");
        RotTolBox.Text = F(settings.RotatorToleranceDeg, "0.#");
        RotPreBox.Text = F(settings.RotatorPrepositionMin, "0.#");
        RotParkAzBox.Text = F(settings.RotatorParkAz, "0");
        RotParkElBox.Text = F(settings.RotatorParkEl, "0");
        CatEnabledBox.IsChecked = settings.CatEnabled;
        CatRadioBox.ItemsSource = Enum.GetValues<RadioModel>().Select(Radios.Name).ToList();
        var catPorts = System.IO.Ports.SerialPort.GetPortNames().OrderBy(p => p.Length).ThenBy(p => p).ToList();
        if (!catPorts.Contains(settings.CatPort)) catPorts.Insert(0, settings.CatPort);
        CatPortBox.ItemsSource = catPorts;
        CatPortBox.SelectedItem = settings.CatPort;
        var pttPorts = System.IO.Ports.SerialPort.GetPortNames().OrderBy(p => p.Length).ThenBy(p => p).ToList();
        if (!pttPorts.Contains(settings.FtPttPort)) pttPorts.Insert(0, settings.FtPttPort);
        FtPttPortBox.ItemsSource = pttPorts;
        FtPttPortBox.SelectedItem = settings.FtPttPort;
        CatRadioBox.SelectedIndex = (int)(Enum.TryParse(settings.CatRadio, out RadioModel rm) ? rm : RadioModel.Ic7000);
        CatBaudBox.Text = settings.CatBaud.ToString(CultureInfo.InvariantCulture);
        CatCivBox.Text = settings.CatCivAddress;
        CatStepBox.Text = settings.CatStepHz.ToString(CultureInfo.InvariantCulture);
        CatTxStepBox.Text = settings.CatTxStepHz.ToString(CultureInfo.InvariantCulture);
        CatDialBox.IsChecked = settings.CatFollowDial;
        CatModesBox.IsChecked = settings.CatSetModes;
        HamlibExeBox.Text = settings.HamlibExe;
        HamlibVfoBox.SelectedIndex = settings.HamlibVfo == "MainSub" ? 1 : 0;
        HamlibExtBox.IsChecked = settings.HamlibExternal;
        HamlibHostBox.Text = $"{settings.HamlibHost}:{settings.HamlibPort.ToString(CultureInfo.InvariantCulture)}";
        HamlibRigBox.ItemsSource = new List<object> { new HamlibRig(settings.HamlibRig, settings.HamlibRigName, "", "") };
        HamlibRigBox.SelectedIndex = 0;
        if (SelectedRadio == RadioModel.Hamlib) CatCivBox.Text = settings.HamlibCiv;
        for (int i = 0; i < AppButton.Count; i++)
        {
            AppNames[i].Text = settings.Apps[i].Name;
            AppCmds[i].Text = settings.Apps[i].Command;
        }
        DecoderAutoTabBox.IsChecked = settings.DecoderAutoTab;
        SstvFolderBox.Text = settings.SstvFolderPath;
        ShowCatHint();
        _syncing = false;
        _ready = true;
    }

    // ---------------------------------------------------------------------------------------
    //  scheda Satelliti
    // ---------------------------------------------------------------------------------------

    private void RebuildRows()
    {
        _allRows.Clear();
        if (_catalog is not null)
            foreach (var sat in _catalog.Satellites.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
                _allRows.Add(Row(sat));
        FilterRows();
    }

    private SatRow Row(TrackedSatellite sat)
    {
        if (_amsat?.UpdatedUtc is not { } u) return new SatRow(sat, _favorites.Contains(sat.NoradId), OnFavoriteChanged);
        var s = _amsat.For(sat.NoradId, DateTime.UtcNow, AmsatStatus.WindowHours);
        var (text, brush) = AmsatText.Short(s);
        bool none = s.Kind == AmsatKind.None;
        return new SatRow(sat, _favorites.Contains(sat.NoradId), OnFavoriteChanged)
        {
            Amsat = none ? "" : text, AmsatBrush = brush, AmsatActive = s.Kind is AmsatKind.Heard or AmsatKind.Telemetry,
            AmsatTip = none ? null : AmsatText.Tip(s, AmsatStatus.WindowHours, _set.UseLocalTime, u),
        };
    }

    private void FilterRows()
    {
        string q = SearchBox.Text?.Trim() ?? "";
        bool rec = RecommendedToggle.IsChecked == true && q.Length == 0;
        bool onlyFav = OnlyFavToggle.IsChecked == true && q.Length == 0, amsat = AmsatToggle.IsChecked == true && q.Length == 0;
        bool was = _ready;
        _ready = false;
        _shownRows.Clear();
        foreach (var r in _allRows)
        {
            if (onlyFav && !r.IsFavorite || amsat && !r.AmsatActive || rec && !RecommendedSatellites.All.ContainsKey(r.Sat.NoradId)) continue;
            if (q.Length > 0 && !r.Label.Contains(q, StringComparison.OrdinalIgnoreCase) && !r.Norad.StartsWith(q)) continue;
            _shownRows.Add(r);
        }
        SatList.SelectedItem = _shownRows.FirstOrDefault(r => r.Sat.NoradId == _selectedId);
        _ready = was;
        UpdateTitle();
    }

    private void UpdateTitle()
    {
        SatListTitle.Text = $"SATELLITI · ★ {_favorites.Count} · {_allRows.Count}";
        bool rec = RecommendedToggle.IsChecked == true;
        var rows = Recommended();
        int missing = rows.Count(r => !r.IsFavorite), added = rows.Count(r => r.IsFavorite && _recAdded.Contains(r.Sat.NoradId));
        SatHint.Text = AmsatToggle.IsChecked == true ? AmsatHint() : !rec ? "Spunta: preferito. Selezione nell'elenco: satellite seguito nella finestra principale."
            : $"Dall'elenco di OscarWatch, di Peter Goodhall MM9SQL ({RecommendedSatellites.ListDate}): {RecommendedSatellites.All.Count - 1} satelliti, più ITAMSAT; "
              + $"{rows.Count} nel catalogo, {rows.Count - missing} già preferiti.";
        RecommendedButtons.IsVisible = rec && missing + added > 0;
        RecommendedAdd.IsVisible = missing > 0;
        RecommendedAdd.Content = $"★ Aggiungi ai preferiti ({missing})";
        RecommendedRemove.IsVisible = added > 0;
        RecommendedRemove.Content = $"Togli gli aggiunti ({added})";
    }

    private void ShowSunOnly()
    {
        SunOnlyToggle.IsEnabled = SatList.SelectedItem is SatRow;
        SunOnlyToggle.IsChecked = SatList.SelectedItem is SatRow r && _sunOnly.Contains(r.Sat.NoradId);
    }

    private void OnSunOnly(object? sender, RoutedEventArgs e)
    {
        if (SatList.SelectedItem is not SatRow r) return;
        if (SunOnlyToggle.IsChecked == true) _sunOnly.Add(r.Sat.NoradId); else _sunOnly.Remove(r.Sat.NoradId);
    }

    private List<SatRow> Recommended() => _allRows.Where(r => RecommendedSatellites.All.ContainsKey(r.Sat.NoradId)).ToList();

    private void OnRecommendedAdd(object? sender, RoutedEventArgs e)
    {
        foreach (var r in Recommended().Where(r => !r.IsFavorite))
        {
            _recAdded.Add(r.Sat.NoradId);
            r.IsFavorite = true;
        }
        UpdateTitle();
    }

    private void OnRecommendedRemove(object? sender, RoutedEventArgs e)
    {
        foreach (var r in Recommended().Where(r => r.IsFavorite && _recAdded.Contains(r.Sat.NoradId))) r.IsFavorite = false;
        _favorites.ExceptWith(_recAdded);                    // anche quelli che nel catalogo ancora non ci sono
        _recAdded.Clear();
        UpdateTitle();
    }

    private void OnFavoriteChanged(SatRow row)
    {
        if (row.IsFavorite) _favorites.Add(row.Sat.NoradId);
        else _favorites.Remove(row.Sat.NoradId);
        UpdateTitle();
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) { if (_ready) FilterRows(); }
    // le due viste si escludono
    private void OnOnlyFavorites(object? sender, RoutedEventArgs e) => ShowOnly(OnlyFavToggle, RecommendedToggle, AmsatToggle);
    private void OnRecommended(object? sender, RoutedEventArgs e) => ShowOnly(RecommendedToggle, OnlyFavToggle, AmsatToggle);
    private void OnAmsat(object? sender, RoutedEventArgs e) => ShowOnly(AmsatToggle, OnlyFavToggle, RecommendedToggle);

    private string AmsatHint() => _amsat?.UpdatedUtc is not { } u ? "Lo stato da status.amsat.org non è ancora stato scaricato: serve la rete."
        : $"Sentiti negli ultimi tre giorni ({_allRows.Count(r => r.AmsatActive)}), da status.amsat.org, {(_set.UseLocalTime ? u.ToLocalTime() : u):dd/MM HH:mm}. Chi non c'è può funzionare lo stesso: nessuno l'ha segnalato.";

    private void ShowOnly(Avalonia.Controls.Primitives.ToggleButton on, params Avalonia.Controls.Primitives.ToggleButton[] others)
    {
        if (!_ready) return;
        _ready = false;
        if (on.IsChecked == true) foreach (var o in others) o.IsChecked = false;
        _ready = true;
        FilterRows();
    }

    private async void OnUpdateTle(object? sender, RoutedEventArgs e)
    {
        if (_updateTle is null) return;
        TleButton.IsEnabled = false;
        SatHint.Text = "Scaricamento TLE e trasmettitori…";
        await _updateTle();
        RebuildRows();
        SatHint.Text = "Catalogo aggiornato: " + _allRows.Count + " satelliti.";
        TleButton.IsEnabled = true;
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

    private bool PstSelected => RotTypeBox.SelectedIndex == 1;

    private void OnRotTypeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (RotPortBox is null) return;
        ShowRotType();
    }

    /// <summary>Con PstRotator la porta seriale e il fine corsa li gestisce lui.</summary>
    private void ShowRotType()
    {
        bool pst = PstSelected;
        RotPortBox.IsEnabled = RotBaudBox.IsEnabled = !pst;
        RotPstHostBox.IsEnabled = RotPstPortBox.IsEnabled = pst;
        RotMaxAzBox.IsEnabled = !pst;
    }

    private static bool TryPort(string? text, out int port) => int.TryParse(text, out port) && port is > 0 and < 65535;

    private RadioModel SelectedRadio => CatRadioBox.SelectedIndex >= 0 ? (RadioModel)CatRadioBox.SelectedIndex : RadioModel.Ic7000;

    /// <summary>Scelta un'altra radio: velocità e indirizzo CI-V tornano ai valori di fabbrica.</summary>
    private void OnCatRadioChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing || CatBaudBox is null) return;
        var m = SelectedRadio;
        CatBaudBox.Text = Radios.DefaultBaud(m).ToString(CultureInfo.InvariantCulture);
        CatCivBox.Text = m is RadioModel.Ts2000 ? "" : m is RadioModel.Hamlib ? _set.HamlibCiv
                       : Radios.DefaultCivAddress(m).ToString("X2", CultureInfo.InvariantCulture);
        ShowCatHint();
    }

    // ---- Hamlib: elenco delle radio letto da rigctld -l, una volta per eseguibile

    private string? _rigsFrom;

    private string? HamlibExePath() =>
        string.IsNullOrWhiteSpace(HamlibExeBox.Text) ? Rigctld.Find() : HamlibExeBox.Text.Trim().Trim('"');

    private async void LoadHamlibRigs()
    {
        string? exe = HamlibExePath();
        HamlibExeBox.Watermark = string.IsNullOrWhiteSpace(HamlibExeBox.Text)
            ? exe is null ? "rigctld non trovato: installa Hamlib o indica il percorso" : "automatico: " + exe
            : "";
        if (exe is null || exe == _rigsFrom || !File.Exists(exe)) return;
        _rigsFrom = exe;
        int id = (HamlibRigBox.SelectedItem as HamlibRig)?.Id ?? _set.HamlibRig;
        var rigs = await Task.Run(() => Rigctld.ListRigs(exe));
        if (rigs.Count == 0) { CatHint.Text = "Non riesco a leggere l'elenco delle radio da " + exe; return; }
        rigs = rigs.OrderBy(r => r.Maker, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Model, StringComparer.OrdinalIgnoreCase).ToList();
        HamlibRigBox.ItemsSource = rigs;
        HamlibRigBox.SelectedItem = rigs.FirstOrDefault(r => r.Id == id) ?? rigs.FirstOrDefault(r => r.Id == 1);
    }

    private async void OnSstvFolderBrowse(object? sender, RoutedEventArgs e)
    {
        var dirs = await StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
        {
            Title = "Cartella delle immagini SSTV",
            AllowMultiple = false,
        });
        if (dirs.Count > 0 && dirs[0].TryGetLocalPath() is string path) SstvFolderBox.Text = path;
    }

    private void OnHamlibExeChanged(object? sender, RoutedEventArgs e) => LoadHamlibRigs();

    private async void OnHamlibBrowse(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Programma rigctld di Hamlib",
            AllowMultiple = false,
            FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("rigctld") { Patterns = ["rigctld*.exe"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is string path)
        {
            HamlibExeBox.Text = path;
            LoadHamlibRigs();
        }
    }

    private static bool TryHostPort(string? text, out string host, out int port)
    {
        host = ""; port = 0;
        string t = (text ?? "").Trim();
        int c = t.LastIndexOf(':');
        if (c <= 0) return false;
        host = t[..c].Trim();
        return host.Length > 0 && TryPort(t[(c + 1)..], out port);
    }

    private void ShowCatHint()
    {
        var m = SelectedRadio;
        bool hamlib = m == RadioModel.Hamlib;
        HamlibPanel.IsVisible = hamlib;
        if (hamlib) LoadHamlibRigs();
        CatCivBox.IsEnabled = m != RadioModel.Ts2000;
        CatHint.Text = m switch
        {
            RadioModel.Hamlib => "Hamlib: qualunque radio dell'elenco di rigctld. GroundSat avvia rigctld (porta, velocità e, se indicato, indirizzo CI-V qui sopra; CI-V vuoto = quello di Hamlib) e lo chiude all'uscita. «Split» per le radio a un ricevitore, «Main/Sub» per quelle con modo satellite (IC-9700, IC-910, FT-847…).",
            RadioModel.Ic9700 => "IC-9700: GroundSat la mette in modo satellite; MAIN = uplink, SUB = downlink. Porta USB della radio, velocità uguale a quella del menu CI-V USB.",
            RadioModel.Ts2000 => "TS-2000: GroundSat accende il modo satellite e spegne il TRACE; FA = downlink, FB = uplink. Porta COM della radio in modo PC (non TNC), RTS alto.",
            _ => "IC-7000: half duplex. RX sul VFO A, TX sul VFO B in split; il VFO B non si aggiorna mentre trasmetti. Con la USB Interface III usare la porta CAT del router.",
        } + " Il CAT si accende con il tasto CAT del pannello; all'avvio è spento.";
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        string? err = null;
        if (!TryNum(LatBox.Text, out double lat) || Math.Abs(lat) > 90) err = "Latitudine non valida (−90…90).";
        else if (!TryNum(LonBox.Text, out double lon) || Math.Abs(lon) > 180) err = "Longitudine non valida (−180…180).";
        else if (!TryNum(AltBox.Text, out double alt) || alt < -500 || alt > 9000) err = "Quota non valida (m).";
        else if (!TryNum(MinElBox.Text, out double minEl) || minEl < 0 || minEl > 60) err = "Elevazione minima tra 0 e 60°.";
        else if (!TryNum(TleAgeBox.Text, out double age) || age < 1) err = "Intervallo di aggiornamento TLE: almeno 1 ora.";
        else if (!int.TryParse(RotBaudBox.Text, out int baud) || baud < 300) err = "Rotore: velocità non valida.";
        else if (!TryNum(RotMaxAzBox.Text, out double maxAz) || maxAz < 360 || maxAz > 450) err = "Rotore: fine corsa tra 360 e 450°.";
        else if (!TryNum(RotTolBox.Text, out double tol) || tol < 0.5 || tol > 20) err = "Rotore: tolleranza tra 0,5 e 20°.";
        else if (!TryNum(RotPreBox.Text, out double pre) || pre < 0 || pre > 30) err = "Rotore: anticipo tra 0 e 30 minuti.";
        else if (!TryNum(RotParkAzBox.Text, out double parkAz) || parkAz < 0 || parkAz > maxAz) err = "Rotore: azimut di parcheggio fuori corsa.";
        else if (!TryNum(RotParkElBox.Text, out double parkEl) || parkEl < 0 || parkEl > 90) err = "Rotore: elevazione di parcheggio tra 0 e 90°.";
        else if (PstSelected && string.IsNullOrWhiteSpace(RotPstHostBox.Text)) err = "Rotore: indirizzo di PstRotator mancante.";
        else if (!TryPort(RotPstPortBox.Text, out int pstPort)) err = "Rotore: porta UDP di PstRotator non valida.";
        else if (!TryPort(NetRigPortBox.Text, out int rigPort) || !TryPort(NetRotPortBox.Text, out int rotPort) || !TryPort(NetPstPortBox.Text, out int netPstPort))
            err = "Rete: porta non valida (1-65534).";
        else if (!int.TryParse(CatBaudBox.Text, out int catBaud) || catBaud < 300) err = "Radio: velocità non valida.";
        else if (SelectedRadio != RadioModel.Ts2000 && !(SelectedRadio == RadioModel.Hamlib && string.IsNullOrWhiteSpace(CatCivBox.Text))
                 && !byte.TryParse(CatCivBox.Text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
            err = "Radio: indirizzo CI-V esadecimale (es. 70, A2).";
        else if (SelectedRadio == RadioModel.Hamlib && HamlibRigBox.SelectedItem is not HamlibRig)
            err = "Hamlib: scegli il modello della radio.";
        else if (SelectedRadio == RadioModel.Hamlib && !TryHostPort(HamlibHostBox.Text, out _, out _))
            err = "Hamlib: indirizzo del rigctld come host:porta (es. 127.0.0.1:4534).";
        else if (!int.TryParse(CatStepBox.Text, out int catStep) || catStep < 1 || catStep > 1000) err = "Radio: passo tra 1 e 1000 Hz.";
        else if (!int.TryParse(CatTxStepBox.Text, out int catTxStep) || catTxStep < 1 || catTxStep > 1000) err = "Radio: passo TX tra 1 e 1000 Hz.";
        else
        {
            _set.Callsign = (CallBox.Text ?? "").Trim().ToUpperInvariant();
            _set.QthLat = lat;
            _set.QthLon = lon;
            _set.QthAltM = alt;
            _set.MinElevationDeg = minEl;
            _set.TleMaxAgeHours = age;
            _set.UseLocalTime = LocalTimeBox.IsChecked == true;
            _set.AosChime = AosChimeBox.IsChecked == true;
            // preferiti nell'ordine di prima, i nuovi in coda
            _set.Favorites = _set.Favorites.Where(_favorites.Contains).Concat(_favorites.Except(_set.Favorites)).ToList();
            _set.RecommendedAdded = _recAdded.Where(_favorites.Contains).ToList();
            _set.SunOnly = _sunOnly.ToList();
            _set.SelectedId = _selectedId;
            _set.RotatorEnabled = RotEnabledBox.IsChecked == true;
            _set.RotatorPort = RotPortBox.SelectedItem as string ?? _set.RotatorPort;
            _set.RotatorBaud = baud;
            _set.RotatorHasElevation = RotElBox.IsChecked == true;
            _set.RotatorType = PstSelected ? "PstRotator" : "Gs232";
            _set.RotatorPstHost = (RotPstHostBox.Text ?? "").Trim();
            _set.RotatorPstPort = pstPort;
            _set.NetRigctld = NetRigBox.IsChecked == true;
            _set.NetRigctldPort = rigPort;
            _set.NetRotctld = NetRotBox.IsChecked == true;
            _set.NetRotctldPort = rotPort;
            _set.NetPstServer = NetPstBox.IsChecked == true;
            _set.NetPstPort = netPstPort;
            _set.NetLocalOnly = NetLocalBox.IsChecked == true;
            _set.RotatorMaxAz = maxAz;
            _set.RotatorToleranceDeg = tol;
            _set.RotatorPrepositionMin = pre;
            _set.RotatorParkAz = parkAz;
            _set.RotatorParkEl = parkEl;
            _set.CatEnabled = CatEnabledBox.IsChecked == true;
            _set.CatRadio = SelectedRadio.ToString();
            _set.CatPort = CatPortBox.SelectedItem as string ?? _set.CatPort;
            _set.CatBaud = catBaud;
            if (SelectedRadio == RadioModel.Hamlib)
            {
                _set.HamlibCiv = (CatCivBox.Text ?? "").Trim().ToUpperInvariant();
                _set.HamlibExe = (HamlibExeBox.Text ?? "").Trim().Trim('"');
                if (HamlibRigBox.SelectedItem is HamlibRig hr)
                {
                    _set.HamlibRig = hr.Id;
                    _set.HamlibRigName = $"{hr.Maker} {hr.Model}".Trim();
                }
                _set.HamlibVfo = HamlibVfoBox.SelectedIndex == 1 ? "MainSub" : "Split";
                _set.HamlibExternal = HamlibExtBox.IsChecked == true;
                if (TryHostPort(HamlibHostBox.Text, out string hh, out int hp)) { _set.HamlibHost = hh; _set.HamlibPort = hp; }
            }
            else if (SelectedRadio != RadioModel.Ts2000) _set.CatCivAddress = (CatCivBox.Text ?? "").Trim().ToUpperInvariant();
            _set.CatStepHz = catStep;
            _set.CatTxStepHz = catTxStep;
            _set.CatFollowDial = CatDialBox.IsChecked == true;
            _set.CatSetModes = CatModesBox.IsChecked == true;
            _set.FtPtt = TagOf(FtPttBox) ?? _set.FtPtt;
            _set.FtPttPort = FtPttPortBox.SelectedItem as string ?? _set.FtPttPort;
            _set.FtTxAudio = FtAudioBox.SelectedIndex > 0 ? FtAudioBox.SelectedItem as string ?? "" : "";
            _set.SdrSource = TagOf(SdrSourceBox) ?? _set.SdrSource;
            if (int.TryParse(TagOf(SdrRateBox), out int rate)) _set.SdrSampleRate = rate;
            if (int.TryParse(TagOf(SdrRtlRateBox), out int rtlRate)) _set.RtlSampleRate = rtlRate;
            _set.SdrGainMode = TagOf(SdrGainModeBox) ?? _set.SdrGainMode;
            _set.SdrBiasTee = SdrBiasBox.IsChecked == true;
            _set.SdrAudioDevice = SdrAudioBox.SelectedIndex > 0 ? SdrAudioBox.SelectedItem as string ?? "" : "";
            _set.Apps = Enumerable.Range(0, AppButton.Count)
                                  .Select(i => new AppButton { Name = (AppNames[i].Text ?? "").Trim(), Command = (AppCmds[i].Text ?? "").Trim() })
                                  .ToList();
            _set.DecoderAutoTab = DecoderAutoTabBox.IsChecked == true;
            string sf = (SstvFolderBox.Text ?? "").Trim();
            _set.SstvFolder = string.Equals(sf, AppSettings.DefaultSstvFolder, StringComparison.OrdinalIgnoreCase) ? "" : sf;
            Close(true);
            return;
        }
        ErrorText.Text = err;
        ErrorText.IsVisible = true;
    }

    private void OnFtPtt(object? sender, SelectionChangedEventArgs e) => FtPttPortBox.IsVisible = TagOf(FtPttBox) is "Rts" or "Dtr";

    private void OnSdrSource(object? sender, SelectionChangedEventArgs e) => ShowSdrSource();

    /// <summary>Ogni sorgente ha le sue velocità; i preset di guadagno sono solo dell'Airspy.</summary>
    private void ShowSdrSource()
    {
        if (SdrSourceBox is null || SdrRateBox is null || SdrRtlRateBox is null || SdrGainModeBox is null || SdrRtlNote is null) return;
        bool rtl = TagOf(SdrSourceBox) == "RtlSdr";
        SdrRateBox.IsVisible = !rtl;
        SdrRtlRateBox.IsVisible = rtl;
        SdrGainModeBox.IsEnabled = !rtl;
        SdrRtlNote.IsVisible = rtl;
    }

    private readonly Action? _editTransmitters;

    private void OnTxFile(object? sender, RoutedEventArgs e) => _editTransmitters?.Invoke();

    /// <summary>Ascolto del segnale di AOS sull'uscita audio scelta (anche non ancora salvata).</summary>
    private void OnChimeTest(object? sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows()) return;
        var dev = SdrAudioBox.SelectedIndex > 0 ? SdrAudioBox.SelectedItem as string : "";
        Chime.Play(dev);
    }

    // ---------------------------------------------------------------------------------------
    //  scheda App
    // ---------------------------------------------------------------------------------------

    private TextBox[] AppNames => [AppName0, AppName1, AppName2, AppName3, AppName4, AppName5];
    private TextBox[] AppCmds => [AppCmd0, AppCmd1, AppCmd2, AppCmd3, AppCmd4, AppCmd5];

    /// <summary>Sceglie il programma; gli argomenti già scritti restano.</summary>
    private async void OnAppBrowse(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out int i)) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"Programma per «{(AppNames[i].Text ?? "").Trim()}»",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Programmi") { Patterns = ["*.exe", "*.bat", "*.cmd", "*.py", "*.pyw", "*.lnk"] },
                new FilePickerFileType("Tutti i file") { Patterns = ["*.*"] },
            ],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not string path) return;
        string args = GroundSat.Core.Apps.AppCommand.Split(AppCmds[i].Text).Args;
        string exe = path.Contains(' ') ? $"\"{path}\"" : path;
        AppCmds[i].Text = args.Length > 0 ? exe + " " + args : exe;
    }

    private void OnTabChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.Source != Tabs || SaveButton is null) return;   // liste interne; o finestra ancora in costruzione
        bool info = Tabs.SelectedItem == InfoTab;
        SaveButton.IsVisible = !info;
        CancelButton.Content = info ? "Chiudi" : "Annulla";
        ButtonsPanel.HorizontalAlignment = info ? Avalonia.Layout.HorizontalAlignment.Center : Avalonia.Layout.HorizontalAlignment.Right;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);

    private static void SelectTag(ComboBox box, string tag)
    {
        foreach (var o in box.Items)
            if (o is ComboBoxItem i && (string?)i.Tag == tag) { box.SelectedItem = i; return; }
        box.SelectedIndex = 0;
    }

    private static string? TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;
}
