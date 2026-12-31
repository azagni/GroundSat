// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using GroundSat.Core.Astro;
using GroundSat.Core.Geo;
using GroundSat.Core.Measure;
using GroundSat.Core.Orbit;

// Chime è solo Windows: si chiama dopo il controllo OperatingSystem.IsWindows()
#pragma warning disable CA1416

namespace GroundSat.App;

/// <summary>
/// Scheda Misure, misura guidata: cielo freddo, Sole o Luna, terra, con la parabola mossa a mano. Le letture si salvano come sono;
/// i risultati si ricalcolano ogni volta che cambiano i dati del tasto TARATURA.
/// </summary>
public partial class MainWindow
{
    private const double SimNoise = 0.003;                       // rumore della sorgente simulata a riposo
    private static readonly int[] GuideSeconds = [10, 20, 30, 60], GuideCycles = [1, 2, 3, 5, 10, 20];
    private static readonly JsonSerializerOptions RunJson = new() { WriteIndented = true };

    private GuidedMeasure? _guide;
    private MeasureRun? _guideRun;                               // quella in corso
    private MeasureRun? _guideShown;                             // quella di cui si vedono i risultati
    private readonly List<(string Path, MeasureRun Run)> _guideRuns = [];
    private bool _guideOwnsNoise, _guideUpdating, _guideFetching;
    private int _guideSeen = -1;
    private DateTime _guideStarted;
    private readonly List<CalField> _calFields = [];

    /// <summary>Una casella di TARATURA. Vuota = dato non noto, dove è ammesso.</summary>
    private sealed record CalField(TextBox Box, Func<StationData, double?> Get, Action<StationData, double?> Set, double Min, double Max, bool Optional);

    private static string GuideFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GroundSat Misure");
    private bool GuideMoon => _set.MeasureMoon;

    private void InitGuide()
    {
        _guideUpdating = true;
        foreach (int s in GuideSeconds) GuideSecondsBox.Items.Add(new ComboBoxItem { Content = $"{s} s" });
        foreach (int n in GuideCycles) GuideCyclesBox.Items.Add(new ComboBoxItem { Content = n == 1 ? "1 volta" : $"{n} volte" });
        GuideSecondsBox.SelectedIndex = Math.Max(0, Array.IndexOf(GuideSeconds, _set.MeasureSeconds));
        _guideUpdating = false;
        ShowGuideCycles();
        BuildCalibration();
        LoadRuns();
        ShowMeasureMode();
    }

    // ---- scelte

    private void OnMeasureNoise(object? sender, RoutedEventArgs e) => SetMeasureMode(false);
    private void OnMeasureGuide(object? sender, RoutedEventArgs e) => SetMeasureMode(true);

    private void SetMeasureMode(bool guide)
    {
        if (!guide && _guide is not null) StatusText.Text = "Misura guidata in corso: prima FINE o ANNULLA";
        else _set.MeasureGuided = guide;
        ShowMeasureMode();                                   // rifiutata, la linguetta torna indietro
    }

    private void ShowMeasureMode()
    {
        bool g = _set.MeasureGuided;
        MeasureNoiseTab.IsChecked = !g;
        MeasureGuideTab.IsChecked = g;
        NoisePanel.IsVisible = NoiseBody.IsVisible = !g;
        GuidePanel.IsVisible = GuideBody.IsVisible = g;
        ShowGuide();
    }

    private void OnGuideSun(object? sender, RoutedEventArgs e) => SetGuideMoon(false);
    private void OnGuideMoon(object? sender, RoutedEventArgs e) => SetGuideMoon(true);

    private void SetGuideMoon(bool moon)
    {
        if (_guide is not null) return;
        _set.MeasureMoon = moon;
        ShowGuideCycles();
        ShowGuide();
    }

    /// <summary>Sole e Luna hanno ognuno il suo numero di letture: alla Luna ne servono molte di più.</summary>
    private void ShowGuideCycles()
    {
        _guideUpdating = true;
        GuideCyclesBox.SelectedIndex = Math.Max(0, Array.IndexOf(GuideCycles, GuideMoon ? _set.MeasureMoonCycles : _set.MeasureSunCycles));
        _guideUpdating = false;
    }

    private void OnGuideChoice(object? sender, SelectionChangedEventArgs e)
    {
        if (_guideUpdating || GuideSecondsBox.SelectedIndex < 0 || GuideCyclesBox.SelectedIndex < 0) return;
        _set.MeasureSeconds = GuideSeconds[GuideSecondsBox.SelectedIndex];
        int n = GuideCycles[GuideCyclesBox.SelectedIndex];
        if (GuideMoon) _set.MeasureMoonCycles = n; else _set.MeasureSunCycles = n;
    }

    // ---- dove puntare

    private (double Az, double El, double DiameterDeg) BodyNow(bool moon)
    {
        var (jd, fr) = JulianDate.FromDateTime(DateTime.UtcNow);
        var p = moon ? SunMoon.Moon(jd + fr) : SunMoon.Sun(jd + fr);
        var (ecef, _) = Geodesy.TemeToEcef(p.ToVector(), default, JulianDate.Gmst(jd + fr));
        var look = Geodesy.Look(_set.Qth, ecef, default);
        double radius = moon ? 1737.4 : 695_700;
        return (look.AzDeg, look.ElDeg, 2 * Math.Asin(radius / p.DistanceKm) * 180 / Math.PI);
    }

    /// <summary>Cielo freddo alla stessa elevazione, 30° a lato, dalla parte più lontana dall'altro astro.</summary>
    private (double Az, double El) ColdNow()
    {
        var a = BodyNow(GuideMoon);
        var other = BodyNow(!GuideMoon);
        double Away(double az) => Math.Abs(Geodesy.NormalizeLon(az - other.Az));
        double right = (a.Az + 30) % 360, left = (a.Az + 330) % 360;
        return (Away(right) >= Away(left) ? right : left, Math.Max(a.El, 5));
    }

    private static string AzEl(double az, double el) => $"azimut {az.ToString("0.0", It)}° · elevazione {el.ToString("0.0", It).Replace('-', '−')}°";

    // ---- svolgimento

    private void OnGuideStart(object? sender, RoutedEventArgs e)
    {
        if (_guide is not null) { EndGuide(cancel: true); return; }
        bool sim = _set.SdrSource == "Sim";
        string name = GuideMoon ? "La Luna" : "Il Sole";
        if (!sim && BodyNow(GuideMoon).El < 5)
        {
            GuideNote($"{name} è troppo basso o sotto l'orizzonte.", Palette.Amber);
            return;
        }
        bool was = _noise is not null;
        if (!was) StartNoise();
        if (_noise is null || _sdr is not { } rx) { GuideNote("L'SDR non è disponibile: il motivo è sulla mappa.", Palette.Red); return; }
        _guideOwnsNoise = !was;
        _guide = new GuidedMeasure(GuideCycles[Math.Max(0, GuideCyclesBox.SelectedIndex)], _set.MeasureSeconds);
        _guideSeen = -1;
        _guideStarted = DateTime.UtcNow;
        _guideRun = new MeasureRun
        {
            StartUtc = _guideStarted, Source = GuideMoon ? "Luna" : "Sole", Simulated = _sim is not null,
            IfHz = _set.MeasureIfHz, BandHz = NoiseBand, Sdr = rx.Source.Name, Gain = _set.SdrGain,
        };
        _guideShown = null;
        if (!GuideMoon) _ = FetchFlux(_guideRun, null);
        ShowGuide();
    }

    private void OnGuideConfirm(object? sender, RoutedEventArgs e)
    {
        if (_guide is not { State: GuideState.Waiting } g || !_noiseTrace.HasLevel) return;
        SimulateTarget(g.Target);
        g.Confirm();
        ShowGuide();
    }

    private void OnGuideRepeat(object? sender, RoutedEventArgs e) { _guide?.Repeat(); _guideSeen = _guide?.Readings.Count ?? -1; ShowGuide(); }

    private void OnGuideSkip(object? sender, RoutedEventArgs e)
    {
        _guide?.Skip();
        if (_guide?.State == GuideState.Done) EndGuide(); else ShowGuide();
    }

    private void OnGuideFinish(object? sender, RoutedEventArgs e)
    {
        _guide?.Finish();
        if (_guide?.State == GuideState.Done) EndGuide();
    }

    /// <summary>Con la sorgente simulata il rumore prende il valore che avrebbe una stazione vera: serve a provare la procedura.</summary>
    private void SimulateTarget(NoiseTarget t)
    {
        if (_sim is not { } sim) return;
        var s = _set.Station;
        double cold = NoiseMath.SkyK(25) + s.SpilloverK, rx = NoiseMath.ReceiverK(s.PreampNfDb ?? 1.2, s.FeedLossDb, s.PreampGainDb, s.MixerNfDb);
        double flux = GuideMoon ? NoiseMath.DiscFluxSfu(s.MoonK, 0.52, s.RfMhz) : s.FluxSfu ?? 290;
        double rise = flux * 1e-22 * Math.PI * s.DishM * s.DishM / 4 * s.EfficiencyPct / 100 / (2 * 1.380649e-23);
        double k = t switch { NoiseTarget.Cold => rx + cold, NoiseTarget.Source => rx + cold + rise, NoiseTarget.Ground => rx + s.GroundC + 273.15, _ => 0 };
        sim.NoiseLevel = 0.02 * Math.Sqrt(k / (rx + cold) + 0.01);
    }

    /// <summary>Nella simulazione, mentre si cerca la sorgente, il lobo le passa sopra avanti e indietro.</summary>
    private void SimulateSearch()
    {
        if (_sim is not { } sim || _guide is not { State: GuideState.Waiting, Target: NoiseTarget.Source }) return;
        SimulateTarget(NoiseTarget.Cold);
        double low = sim.NoiseLevel;
        SimulateTarget(NoiseTarget.Source);
        double high = sim.NoiseLevel, off = 1.4 * Math.Sin(DateTime.UtcNow.TimeOfDay.TotalSeconds * 2 * Math.PI / 24);
        double part = Math.Exp(-2.77 * off * off);
        sim.NoiseLevel = Math.Sqrt(low * low + (high * high - low * low) * part);
    }

    /// <summary>Letture del Noise Meter, dieci al secondo.</summary>
    private void GuideAdd(NoiseReading r)
    {
        if (_guide is not { } g || _guideRun is not { } run) return;
        g.Add(r);
        if (g.Readings.Count == _guideSeen || g.State == GuideState.Measuring) return;
        bool first = _guideSeen < 0;
        _guideSeen = g.Readings.Count;
        if (first && g.Readings.Count == 0) return;
        var last = g.Readings[^1];
        if (last.Target == NoiseTarget.Cold) _noiseTrace.Zero();          // il numero dal vivo riparte dal cielo
        if (last.Target == NoiseTarget.Source)
        {
            var (_, el, diameter) = BodyNow(GuideMoon);
            (run.ElDeg, run.DiameterDeg) = (run.Simulated ? 25 : el, diameter);
        }
        if (OperatingSystem.IsWindows()) Chime.Play(_set.SdrAudioDevice);  // davanti alla parabola lo schermo non si vede
        if (g.State == GuideState.Done) EndGuide();
    }

    /// <summary>L'SDR si è fermato o il guadagno è cambiato: le letture fatte non si possono più confrontare con le prossime.</summary>
    private void AbortGuide(string why)
    {
        if (_guide is null) return;
        _guideOwnsNoise = false;
        EndGuide(cancel: true);
        GuideNote($"Misura annullata: {why}.", Palette.Amber);
    }

    private void EndGuide(bool cancel = false)
    {
        if (_guide is not { } g || _guideRun is not { } run) return;
        bool own = _guideOwnsNoise;
        _guide = null;
        _guideRun = null;
        _guideOwnsNoise = false;
        if (_sim is { } sim) sim.NoiseLevel = SimNoise;
        if (!cancel)
        {
            run.Readings = [.. g.Readings];
            run.Gain = _noise is null ? run.Gain : _noiseGain;
            SaveRun(run);
            if (run is { IsMoon: false, FluxSfu: 0 }) _ = FetchFlux(run, null);
        }
        else _guideShown = _guideRuns.FirstOrDefault().Run;
        CloseBig();
        if (own) StopNoise();
        ShowRuns();
        ShowGuide();
    }

    // ---- flusso solare

    /// <summary>Flusso del giorno, per una misura fatta da poco (la NOAA pubblica un valore al giorno per stazione).</summary>
    private async Task FetchFlux(MeasureRun run, string? path)
    {
        if (_guideFetching || run.FluxSfu > 0 || (DateTime.UtcNow - run.StartUtc).TotalDays > 2) return;
        _guideFetching = true;
        try
        {
            var v = SolarFlux.Parse(await _http.GetStringAsync(SolarFlux.Url), _set.Station.RfMhz);
            if (v is not null && Math.Abs((v.Utc - run.StartUtc).TotalDays) <= 4)
            {
                run.FluxSfu = v.Sfu;
                run.FluxFrom = $"{v.Station} {v.Utc:dd/MM}";
                path ??= _guideRuns.FirstOrDefault(r => r.Run == run).Path;
                if (path is not null) WriteRun(path, run);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { }
        finally { _guideFetching = false; }
        ShowGuide();
    }

    // ---- misure salvate

    private void LoadRuns()
    {
        _guideRuns.Clear();
        try
        {
            if (Directory.Exists(GuideFolder))
                foreach (string f in Directory.GetFiles(GuideFolder, "*.json").OrderByDescending(f => f).Take(200))
                    try
                    {
                        if (JsonSerializer.Deserialize<MeasureRun>(File.ReadAllText(f)) is { Readings.Count: > 0 } r) _guideRuns.Add((f, r));
                    }
                    catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        _guideShown = _guideRuns.FirstOrDefault().Run;
        if (_guideShown is { IsMoon: false, FluxSfu: 0, Simulated: false } last) _ = FetchFlux(last, null);
        ShowRuns();
    }

    private void SaveRun(MeasureRun run)
    {
        string path = Path.Combine(GuideFolder, $"{run.StartUtc:yyyyMMdd_HHmmss}Z_{run.Source}{(run.Simulated ? "_simulata" : "")}.json");
        _guideRuns.Insert(0, (path, run));
        _guideShown = run;
        WriteRun(path, run);
    }

    private void WriteRun(string path, MeasureRun run)
    {
        try
        {
            Directory.CreateDirectory(GuideFolder);
            File.WriteAllText(path, JsonSerializer.Serialize(run, RunJson));
            WriteCsv();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = "Misura non salvata: " + ex.Message; }
    }

    /// <summary>Tabella di tutte le misure, rifatta con i dati di taratura attuali.</summary>
    private void WriteCsv()
    {
        if (_guideRuns.Count == 0) return;
        var sb = new StringBuilder("Inizio UTC;Sorgente;Simulata;Elevazione;Sorgente/cielo dB;±;Terra/cielo dB;±;Deriva dB;Ricevitore K;NF dB;Sistema K;G/T dB/K;Guadagno dBi;Efficienza %;Flusso sfu;Atteso dB;Letture\r\n");
        static string N(double v, string f) => double.IsFinite(v) ? v.ToString(f, It) : "";
        foreach (var (_, r) in _guideRuns.AsEnumerable().Reverse())
        {
            var m = NoiseMath.Compute(r, _set.Station);
            sb.Append($"{r.StartUtc:yyyy-MM-dd HH:mm:ss};{r.Source};{(r.Simulated ? "sì" : "")};{N(r.ElDeg, "0.0")};{N(m.SourceDb, "0.000")};{N(m.SourceErrDb, "0.000")};")
              .Append($"{N(m.GroundDb, "0.000")};{N(m.GroundErrDb, "0.000")};{N(m.DriftDb, "0.000")};{N(m.ReceiverK, "0")};{N(m.NoiseFigureDb, "0.00")};{N(m.SystemK, "0")};")
              .Append($"{N(m.GtDb, "0.0")};{N(m.GainDbi, "0.0")};{N(m.EfficiencyPct, "0")};{N(m.FluxSfu, "0")};{N(m.ExpectedSourceDb, "0.00")};{r.Readings.Count}\r\n");
        }
        // il BOM serve a Excel per riconoscere gli accenti
        File.WriteAllText(Path.Combine(GuideFolder, "misure.csv"), sb.ToString(), new UTF8Encoding(true));
    }

    private void ShowRuns()
    {
        _guideUpdating = true;
        GuideRunsBox.Items.Clear();
        foreach (var (_, r) in _guideRuns)
            GuideRunsBox.Items.Add(new ComboBoxItem { Content = $"{r.StartUtc.ToLocalTime():dd/MM HH:mm} {r.Source}{(r.Simulated ? " (sim.)" : "")}" });
        GuideRunsBox.SelectedIndex = _guideRuns.FindIndex(r => r.Run == _guideShown);
        _guideUpdating = false;
    }

    private void OnGuideRun(object? sender, SelectionChangedEventArgs e)
    {
        if (_guideUpdating || GuideRunsBox.SelectedIndex < 0 || GuideRunsBox.SelectedIndex >= _guideRuns.Count) return;
        _guideShown = _guideRuns[GuideRunsBox.SelectedIndex].Run;
        ShowGuide();
    }

    private void OnGuideFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(GuideFolder);
            Process.Start(new ProcessStartInfo(GuideFolder) { UseShellExecute = true });
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    // ---- TARATURA

    private Flyout? _calFlyout;

    private void OnCalibration(object? sender, RoutedEventArgs e)
    {
        ShowCalibration();
        if (sender is Control c) _calFlyout?.ShowAt(c);
    }

    private void BuildCalibration()
    {
        var CalPanel = new StackPanel { Width = 440, Spacing = 5 };
        _calFlyout = new Flyout { Content = CalPanel, Placement = PlacementMode.TopEdgeAlignedLeft };
        _calFlyout.FlyoutPresenterClasses.Add("bands");
        _calFlyout.Closed += (_, _) => ApplyCalibration();
        void Title(string t) => CalPanel.Children.Add(new TextBlock { Text = t, Classes = { "title" }, Margin = new Thickness(0, 4, 0, 0) });
        void Field(string label, string tip, Func<StationData, double?> get, Action<StationData, double?> set, double min, double max, bool optional = false)
        {
            var row = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,96") };
            var text = new TextBlock { Text = label, Classes = { "label" } };
            var box = new TextBox { Height = 26, MinHeight = 26, Padding = new Thickness(8, 3), FontSize = 12, Watermark = optional ? "non noto" : "" };
            Grid.SetColumn(box, 1);
            ToolTip.SetTip(row, tip);
            box.LostFocus += (_, _) => ApplyCalibration();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyCalibration(); e.Handled = true; } };
            row.Children.Add(text);
            row.Children.Add(box);
            CalPanel.Children.Add(row);
            _calFields.Add(new(box, get, set, min, max, optional));
        }
        Title("RICEVITORE");
        Field("Cifra di rumore del ricevitore (dB)", "Di tutta la catena: transverter con il suo preamplificatore. Se si conosce solo quella del preamplificatore, compilare anche le due voci sotto", s => s.PreampNfDb, (s, v) => s.PreampNfDb = v, 0, 20, true);
        Field("Guadagno del preamplificatore (dB)", "Vuoto se la cifra di rumore qui sopra è già quella di tutta la catena", s => s.PreampGainDb, (s, v) => s.PreampGainDb = v, 0, 80, true);
        Field("Cifra di rumore degli stadi dopo il preamplificatore (dB)", "Mixer e stadi seguenti. Vuoto se la prima voce è già quella di tutta la catena", s => s.MixerNfDb, (s, v) => s.MixerNfDb = v, 0, 30, true);
        Field("Perdite prima del preamplificatore (dB)", "Guida d'onda, relè, cavo fra illuminatore e preamplificatore", s => s.FeedLossDb, (s, v) => s.FeedLossDb = v ?? 0, 0, 20);
        Title("ANTENNA");
        Field("Frequenza (MHz)", "Frequenza ricevuta, nella banda dei 10 GHz", s => s.RfMhz, (s, v) => s.RfMhz = v ?? 10_368, 10_000, 10_500);
        Field("Diametro della parabola (m)", "Per una parabola offset il lato corto", s => s.DishM, (s, v) => s.DishM = v ?? 0.8, 0.1, 30);
        Field("Efficienza attesa (%)", "Solo per il valore atteso: 50-65 è tipico", s => s.EfficiencyPct, (s, v) => s.EfficiencyPct = v ?? 60, 5, 100);
        Field("Rumore di terra raccolto dai lobi (K)", "Con la parabola verso il cielo: 10-30 K è tipico", s => s.SpilloverK, (s, v) => s.SpilloverK = v ?? 20, 0, 200);
        Title("SORGENTI");
        Field("Temperatura del terreno (°C)", "Del punto verso cui si punta per la lettura della terra", s => s.GroundC, (s, v) => s.GroundC = v ?? 15, -40, 60);
        Field("Flusso solare a 10 GHz (sfu)", "Vuoto: si usa quello del giorno, scaricato dalla NOAA", s => s.FluxSfu, (s, v) => s.FluxSfu = v, 50, 100_000, true);
        Field("Temperatura della Luna (K)", "Media 213 K; a 10 GHz cambia di circa 10 K con la fase", s => s.MoonK, (s, v) => s.MoonK = v ?? 213, 100, 400);
        var close = new Button { Content = "CHIUDI", Classes = { "pill", "small", "on" }, MinWidth = 110, Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        ToolTip.SetTip(close, "Salva e ricalcola i risultati");
        close.Click += (_, _) => _calFlyout?.Hide();
        CalPanel.Children.Add(close);
        ShowCalibration();
    }

    private void ShowCalibration()
    {
        foreach (var f in _calFields) f.Box.Text = f.Get(_set.Station)?.ToString("0.###", It) ?? "";
    }

    /// <summary>Un valore non valido torna quello di prima.</summary>
    private void ApplyCalibration()
    {
        foreach (var f in _calFields)
        {
            string t = (f.Box.Text ?? "").Trim().Replace(',', '.');
            if (t.Length == 0) { if (f.Optional) f.Set(_set.Station, null); }
            else if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= f.Min && v <= f.Max) f.Set(_set.Station, v);
        }
        ShowCalibration();
        try { WriteCsv(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = "misure.csv non aggiornato: " + ex.Message; }
        ShowGuide();
    }

    // ---- quello che si vede

    private void GuideNote(string text, Avalonia.Media.IBrush brush) => (GuideNoteText.Text, GuideNoteText.Foreground) = (text, brush);

    private void ShowGuide()
    {
        if (!_set.MeasureGuided) return;
        var g = _guide;
        bool run = g is not null, wait = g?.State == GuideState.Waiting;
        GuideSunButton.Classes.Set("on", !GuideMoon);
        GuideMoonButton.Classes.Set("on", GuideMoon);
        GuideSunButton.IsEnabled = GuideMoonButton.IsEnabled = GuideSecondsBox.IsEnabled = GuideCyclesBox.IsEnabled = !run;
        GuideStartButton.Content = run ? "ANNULLA" : "AVVIA";
        GuideStartButton.Classes.Set("stop", run);
        GuideSteps.IsVisible = run;
        GuideHistory.IsVisible = !run;

        string name = GuideMoon ? "la Luna" : "il Sole";
        var body = BodyNow(GuideMoon);
        if (g is null)
        {
            GuideTitle.Text = _guideShown is { } s ? $"{s.Source}, {s.StartUtc.ToLocalTime():dd/MM/yyyy HH:mm}{(s.Simulated ? " · SIMULAZIONE" : "")}" : "Misura guidata";
            GuideText.Text = _guideShown is null
                ? "AVVIA, e il programma dice dove puntare la parabola; dopo ogni spostamento si preme CONFERMA. Un suono avvisa quando la lettura è finita."
                : "I risultati si ricalcolano se cambiano i dati di TARATURA.";
            GuideNote($"Adesso {name} è a\nazimut {body.Az.ToString("0", It)}°, elevazione {body.El.ToString("0", It).Replace('-', '−')}°"
                      + (_set.SdrSource == "Sim" ? "\nSorgente simulata: è una prova" : body.El < 5 ? "\ntroppo basso per misurare" : ""),
                      body.El < 5 && _set.SdrSource != "Sim" ? Palette.Amber : Palette.Dim);
        }
        else
        {
            var cold = ColdNow();
            GuideTitle.Text = $"{g.Step + 1}/{g.Steps} · " + g.Target switch
            {
                NoiseTarget.Cold => "Punta il CIELO FREDDO", NoiseTarget.Source => GuideMoon ? "Punta la LUNA" : "Punta il SOLE",
                NoiseTarget.Ground => "Punta la TERRA", _ => "Fondo dell'SDR (facoltativo)",
            };
            string live = _noiseTrace.HasLevel ? $" Adesso {Signed(_noiseTrace.DeltaDb, 2)} dB, massimo {Signed(_noiseTrace.MaxDb - _noiseTrace.ZeroDb, 2)}." : "";
            GuideText.Text = !_noiseTrace.HasLevel ? "Un momento: imparo la forma della banda, non muovere la parabola…"
                : g.State == GuideState.Measuring ? $"Misuro, non toccare la parabola: ancora {Math.Ceiling(g.LeftS):0} s"
                : (g.Unsteady ? "Il livello si è mosso durante la lettura: se la parabola non era ferma, RIPETI. " : "") + g.Target switch
                {
                    NoiseTarget.Cold => $"Verso {AzEl(cold.Az, cold.El)}, lontano da case e alberi. Poi CONFERMA.",
                    NoiseTarget.Source => $"{AzEl(body.Az, body.El)}. Cerca il massimo.{live} Poi CONFERMA.",
                    NoiseTarget.Ground => "Verso un prato, un bosco o un muro vicino che riempia tutto il lobo. Poi CONFERMA, o SALTA.",
                    _ => "Stacca la IF dal transverter e lascia tutto il resto com'è. Poi CONFERMA, o SALTA.",
                };
            GuideConfirmButton.IsEnabled = wait && _noiseTrace.HasLevel;
            GuideRepeatButton.IsEnabled = g.CanRepeat;
            GuideSkipButton.IsEnabled = g.CanSkip;
            GuideFinishButton.IsEnabled = g.CanFinish || wait && g.Readings.Any(r => r.Target == NoiseTarget.Source);
            var (note, color) = NoiseNote(true, _noiseTrace.HasLevel);
            GuideNote(note, color);
        }

        // letture e risultati, anche a misura in corso
        var shown = g is not null && _guideRun is { } now
            ? new MeasureRun { Source = now.Source, ElDeg = now.ElDeg > 0 ? now.ElDeg : body.El, DiameterDeg = body.DiameterDeg, FluxSfu = now.FluxSfu, FluxFrom = now.FluxFrom, Readings = [.. g.Readings] }
            : _guideShown;
        GuideReadNames.Text = GuideReadValues.Text = GuideNames.Text = GuideValues.Text = "";
        if (shown is null) return;
        var cold0 = shown.Readings.FirstOrDefault(r => r.Target == NoiseTarget.Cold);
        var tail = shown.Readings.TakeLast(60).Reverse().ToList();
        GuideReadNames.Text = string.Join('\n', tail.Select(r => r.Target switch
            { NoiseTarget.Cold => "Cielo", NoiseTarget.Source => shown.Source, NoiseTarget.Ground => "Terra", _ => "Fondo" }));
        GuideReadValues.Text = string.Join('\n', tail.Select(r => $"{Signed(r.Db - (cold0?.Db ?? r.Db), shown.IsMoon ? 3 : 2)} dB"));
        ShowResults(shown, NoiseMath.Compute(shown, _set.Station));
    }

    private void ShowResults(MeasureRun run, MeasureResult m)
    {
        var names = new StringBuilder();
        var values = new StringBuilder();
        void Line(string n, string v) { names.Append(n).Append('\n'); values.Append(v).Append('\n'); }
        static bool Ok(double v) => double.IsFinite(v);
        static string F(double v, string f) => v.ToString(f, It).Replace('-', '−');
        string Expected(double v, string f, string unit) => Ok(v) ? $"  (atteso {F(v, f)}{unit})" : "";
        bool data = _set.Station.PreampNfDb is not null;

        Line($"{run.Source} / cielo", Ok(m.SourceDb) ? $"{F(m.SourceDb, "0.000")} ± {F(m.SourceErrDb, "0.000")} dB{Expected(m.ExpectedSourceDb, "0.00", "")}" : "—");
        Line("Terra / cielo", Ok(m.GroundDb) ? $"{F(m.GroundDb, "0.000")} ± {F(m.GroundErrDb, "0.000")} dB{(data ? Expected(m.ExpectedGroundDb, "0.0", "") : "")}" : "—");
        Line("Deriva del cielo", Ok(m.DriftDb) ? $"{F(m.DriftDb, "0.000")} dB" : "—");
        Line("Ricevitore", Ok(m.ReceiverK) ? $"{F(m.ReceiverK, "0")} K · NF {F(m.NoiseFigureDb, "0.0")} dB{Expected(m.ExpectedReceiverK, "0", " K")}"
            : Ok(m.ExpectedReceiverK) ? $"{F(m.ExpectedReceiverK, "0")} K dai dati di TARATURA" : "serve la terra, o TARATURA");
        Line("Sistema", Ok(m.SystemK) ? $"{F(m.SystemK, "0")} K, di cui cielo e lobi {F(m.ColdK, "0")} K" : "—");
        Line("G/T", Ok(m.GtDb) ? $"{F(m.GtDb, "0.0")} dB/K" : Ok(m.FluxSfu) ? "—" : "serve il flusso solare");
        Line("Antenna", Ok(m.GainDbi) ? $"{F(m.GainDbi, "0.0")} dBi · efficienza {F(m.EfficiencyPct, "0")}%" : "—");
        Line(run.IsMoon ? "Flusso della Luna" : "Flusso solare", !Ok(m.FluxSfu) ? _guideFetching ? "lo scarico…" : "non disponibile: TARATURA"
            : $"{F(m.FluxSfu, run.IsMoon ? "0.0" : "0")} sfu" + (run.IsMoon ? "" : _set.Station.FluxSfu is not null ? " · scritto a mano" : run.FluxFrom.Length > 0 ? $" · {run.FluxFrom}" : ""));
        if (Ok(m.FloorMarginDb)) Line("Sopra il fondo SDR", $"{F(m.FloorMarginDb, "0")} dB{(m.FloorMarginDb < 10 ? ": poco, alza RF" : "")}");
        GuideNames.Text = names.ToString().TrimEnd();
        GuideValues.Text = values.ToString().TrimEnd();
    }
}
