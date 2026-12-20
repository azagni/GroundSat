// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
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
    private readonly List<SatRow> _allRows = [];
    private readonly ObservableCollection<SatRow> _shownRows = [];
    private int _selectedId;
    private bool _ready;

    /// <summary>Costruttore per il designer.</summary>
    public SettingsWindow() : this(new AppSettings(), null, null) { }

    /// <param name="updateTle">Aggiornamento dei TLE della finestra principale (pulsante della scheda Satelliti).</param>
    /// <param name="editTransmitters">Apre il file dei trasmettitori dell'utente (pulsante della scheda Satelliti).</param>
    public SettingsWindow(AppSettings settings, TleCatalog? catalog, Func<Task>? updateTle, bool openSatellites = false,
                          Action? editTransmitters = null)
    {
        InitializeComponent();
        _editTransmitters = editTransmitters;
        var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        InfoVersion.Text = v is null ? "" : $"v{v.Major}.{v.Minor}.{v.Build}";
        TxFileButton.IsVisible = editTransmitters is not null;
        _set = settings;
        _catalog = catalog;
        _updateTle = updateTle;
        _favorites = settings.Favorites.ToHashSet();
        _selectedId = settings.SelectedId;
        SatList.ItemsSource = _shownRows;
        SatList.SelectionChanged += (_, _) => { if (_ready && SatList.SelectedItem is SatRow r) _selectedId = r.Sat.NoradId; };
        TleButton.IsEnabled = updateTle is not null;
        RebuildRows();
        if (openSatellites) Tabs.SelectedIndex = 1;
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
        SelectTag(SdrGainModeBox, settings.SdrGainMode);
        SdrBiasBox.IsChecked = settings.SdrBiasTee;
        var outs = new List<string> { "Predefinita di Windows" };
        if (OperatingSystem.IsWindows())
            try { outs.AddRange(AudioOut.Devices()); } catch (Exception) { }
        if (settings.SdrAudioDevice.Length > 0 && !outs.Contains(settings.SdrAudioDevice)) outs.Add(settings.SdrAudioDevice);
        SdrAudioBox.ItemsSource = outs;
        SdrAudioBox.SelectedItem = settings.SdrAudioDevice.Length > 0 ? settings.SdrAudioDevice : outs[0];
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
        CatRadioBox.SelectedIndex = (int)(Enum.TryParse(settings.CatRadio, out RadioModel rm) ? rm : RadioModel.Ic7000);
        CatBaudBox.Text = settings.CatBaud.ToString(CultureInfo.InvariantCulture);
        CatCivBox.Text = settings.CatCivAddress;
        CatStepBox.Text = settings.CatStepHz.ToString(CultureInfo.InvariantCulture);
        CatTxStepBox.Text = settings.CatTxStepHz.ToString(CultureInfo.InvariantCulture);
        CatDialBox.IsChecked = settings.CatFollowDial;
        CatModesBox.IsChecked = settings.CatSetModes;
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
                _allRows.Add(new SatRow(sat, _favorites.Contains(sat.NoradId), OnFavoriteChanged));
        FilterRows();
    }

    private void FilterRows()
    {
        string q = SearchBox.Text?.Trim() ?? "";
        bool onlyFav = OnlyFavToggle.IsChecked == true && q.Length == 0;
        bool was = _ready;
        _ready = false;
        _shownRows.Clear();
        foreach (var r in _allRows)
        {
            if (onlyFav && !r.IsFavorite) continue;
            if (q.Length > 0 && !r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) && !r.Norad.StartsWith(q)) continue;
            _shownRows.Add(r);
        }
        SatList.SelectedItem = _shownRows.FirstOrDefault(r => r.Sat.NoradId == _selectedId);
        _ready = was;
        UpdateTitle();
    }

    private void UpdateTitle() => SatListTitle.Text = $"SATELLITI · ★ {_favorites.Count} · {_allRows.Count}";

    private void OnFavoriteChanged(SatRow row)
    {
        if (row.IsFavorite) _favorites.Add(row.Sat.NoradId);
        else _favorites.Remove(row.Sat.NoradId);
        UpdateTitle();
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) { if (_ready) FilterRows(); }
    private void OnOnlyFavorites(object? sender, RoutedEventArgs e) { if (_ready) FilterRows(); }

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
        CatCivBox.Text = m == RadioModel.Ts2000 ? "" : Radios.DefaultCivAddress(m).ToString("X2", CultureInfo.InvariantCulture);
        ShowCatHint();
    }

    private void ShowCatHint()
    {
        var m = SelectedRadio;
        CatCivBox.IsEnabled = m != RadioModel.Ts2000;
        CatHint.Text = m switch
        {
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
        else if (SelectedRadio != RadioModel.Ts2000 && !byte.TryParse(CatCivBox.Text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
            err = "Radio: indirizzo CI-V esadecimale (es. 70, A2).";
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
            if (SelectedRadio != RadioModel.Ts2000) _set.CatCivAddress = (CatCivBox.Text ?? "").Trim().ToUpperInvariant();
            _set.CatStepHz = catStep;
            _set.CatTxStepHz = catTxStep;
            _set.CatFollowDial = CatDialBox.IsChecked == true;
            _set.CatSetModes = CatModesBox.IsChecked == true;
            _set.SdrSource = TagOf(SdrSourceBox) ?? _set.SdrSource;
            if (int.TryParse(TagOf(SdrRateBox), out int rate)) _set.SdrSampleRate = rate;
            _set.SdrGainMode = TagOf(SdrGainModeBox) ?? _set.SdrGainMode;
            _set.SdrBiasTee = SdrBiasBox.IsChecked == true;
            _set.SdrAudioDevice = SdrAudioBox.SelectedIndex > 0 ? SdrAudioBox.SelectedItem as string ?? "" : "";
            Close(true);
            return;
        }
        ErrorText.Text = err;
        ErrorText.IsVisible = true;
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
