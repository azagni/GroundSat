// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using GroundSat.Core.Decoders;
using GroundSat.Core.Orbit;
using GroundSat.Core.Sdr;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

/// <summary>Riga della coda: un passaggio che sarà ascoltato da solo.</summary>
public sealed class AutoRow(AutoPass p, bool local, bool running)
{
    private static DateTime T(DateTime t, bool local) => local ? t.ToLocalTime() : t;
    public AutoPass Item { get; } = p;
    public string Time { get; } = T(p.Pass.Aos, local).ToString("HH:mm");
    public string Name => Item.Pass.Satellite.Name;
    public string Elevation => $"{Item.Pass.MaxElDeg:0}°";
    public string Length => $"{(int)Item.Pass.Duration.TotalMinutes}:{Item.Pass.Duration.Seconds:00}";
    public string Frequency => (Item.Tx.DownlinkHz!.Value / 1e6).ToString("0.000", System.Globalization.CultureInfo.GetCultureInfo("it-IT"));
    public string Tip => $"{Name} · {T(p.Pass.Aos, local):dd/MM HH:mm:ss}–{T(p.Pass.Los, local):HH:mm:ss}\n{Item.Tx.Label}";
    public IBrush Brush { get; } = running ? Palette.Red : Palette.Text;
}

/// <summary>Riga dei passaggi salvati.</summary>
public sealed class SavedPassRow(PassRecord r, bool local)
{
    private DateTime Start => local ? Rec.StartUtc.ToLocalTime() : Rec.StartUtc;
    public PassRecord Rec { get; } = r;
    public string Date => Start.ToString("dd/MM");
    public string Time => Start.ToString("HH:mm");
    public string Name => Rec.Satellite;
    public string Elevation => $"{Rec.MaxElDeg:0}°";
    /// <summary>Traccia ferma al centro: sotto 1 dB medio non si distingue dal rumore.</summary>
    public string Trace => Rec.TraceDb >= 1 ? Rec.TraceDb.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " dB" : "—";
    public IBrush TraceBrush => Rec.TraceDb >= 1 ? Palette.Green : Palette.Dim;
    public string Tip => $"{Rec.Transmitter}\n{Rec.StartUtc:dd/MM/yyyy HH:mm:ss}–{Rec.EndUtc:HH:mm:ss} UTC"
        + (Rec.TraceDb >= 1 ? $"\nTraccia al centro: {Trace} medi, a {Rec.TraceHz / 1000:+0.0;−0.0;0} kHz" : "\nNessuna traccia ferma al centro")
        + "\nDoppio clic: apre l'immagine";
}

/// <summary>
/// Ascolto automatico, come una stazione SatNOGS: i passaggi dei preferiti uno alla volta, corretti per il Doppler, e per
/// ognuno l'immagine del waterfall. Finché dura, l'SDR segue il passaggio e non il satellite selezionato, che resta com'è:
/// rotore, CAT e trasmissione non ne sanno niente.
/// </summary>
public partial class MainWindow
{
    private sealed class AutoRun(AutoPass item, DateTime start)
    {
        public AutoPass Item { get; } = item;
        public SatPass Pass => Item.Pass;
        public TrackedSatellite Sat => Item.Pass.Satellite;
        public Transmitter Tx => Item.Tx;
        public DateTime Start { get; } = start;
        public PassWaterfall? Waterfall;
        public MonoWavWriter? Audio;
        public string Stem = "";
        public bool Terra, StartedSdr, OpenedPanel, Ready;
    }

    private const double AutoMinHz = 24e6, AutoMaxHz = 1.75e9;       // campo dell'Airspy
    private AutoRun? _autoRun;
    private List<AutoPass> _autoQueue = [];
    private readonly ObservableCollection<AutoRow> _autoRows = [];
    private readonly ObservableCollection<SavedPassRow> _savedRows = [];
    private readonly Dictionary<int, DateTime> _autoDone = [];        // satellite → LOS del passaggio già ascoltato o interrotto
    private (DateTime From, int Version) _autoKey = (DateTime.MinValue, -1);
    private bool _autoDirty = true, _autoPlanning, _autoInTick, _autoUpdating;
    private DateTime _autoRetry;
    private string _autoNote = "";

    /// <summary>Satellite e trasmettitore che l'SDR sta seguendo.</summary>
    private TrackedSatellite? HeardSat => _autoRun is { } a ? a.Sat : _set.SdrTerra ? null : Selected;
    private Transmitter? HeardTx => _autoRun is { } a ? a.Tx : CurrentTx;

    private void InitAuto()
    {
        AutoQueue.ItemsSource = _autoRows;
        AutoSaved.ItemsSource = _savedRows;
        _autoUpdating = true;
        AutoToggle.IsChecked = _set.AutoListen;
        AutoIqToggle.IsChecked = _set.AutoIq;
        AutoAudioToggle.IsChecked = _set.AutoAudio;
        _autoUpdating = false;
        AutoElText.Text = $"{_set.AutoMinElDeg}°";
        InitAutoBands();
        StayAwake(_set.AutoListen);
        RefreshSaved();
    }

    // ---- coda

    private void AutoPlanRefresh(DateTime t)
    {
        if (!_set.AutoListen && !AutoBody.IsVisible) return;
        if (_autoPlanning || !_autoDirty && _autoKey.Version == _passesVersion && t >= _autoKey.From && t - _autoKey.From < TimeSpan.FromMinutes(30)) return;
        _autoDirty = false;
        _autoPlanning = true;
        _autoKey = (t, _passesVersion);
        var sats = _set.Favorites.Distinct().Where(id => id != TestSatellite.NoradId && !_set.AutoExcluded.Contains(id))
            .Select(id => _catalog.Find(id)).OfType<TrackedSatellite>()
            .Select(s => (Sat: s, Tx: AutoTx(s.NoradId))).Where(x => x.Tx is not null).ToList();
        var (qth, min, top, run) = (_set.Qth, _set.MinElevationDeg, (double)_set.AutoMinElDeg, _autoRun?.Pass);
        Task.Run(() => AutoPlan.Build(sats.SelectMany(x =>
                PassPredictor.Predict(x.Sat, qth, t, TimeSpan.FromHours(24), min).Select(p => new AutoPass(p, x.Tx!))), t, top, run))
            .ContinueWith(task =>
            {
                _autoPlanning = false;
                if (task.IsFaulted) { _autoNote = "calcolo dei passaggi non riuscito"; return; }
                _autoQueue = task.Result;
                FillAutoRows();
            }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private Transmitter? AutoTx(int norad) =>
        AutoPlan.PickTx(_tx.ForSatellite(norad), _set.SelectedTransmitter.GetValueOrDefault(norad), AutoMinHz, AutoMaxHz, _set.AutoBands);

    private void FillAutoRows()
    {
        _autoRows.Clear();
        if (_autoRun is { } a) _autoRows.Add(new AutoRow(a.Item, _set.UseLocalTime, true));
        foreach (var p in _autoQueue.Where(p => !AutoSkipped(p))) _autoRows.Add(new AutoRow(p, _set.UseLocalTime, false));
        AutoQueueEmpty.IsVisible = _autoRows.Count == 0;
    }

    private bool AutoSkipped(AutoPass p) =>
        p.Pass.Satellite.NoradId is var id && (_autoRun?.Sat.NoradId == id && p.Pass.Aos < _autoRun.Pass.Los
                                               || _autoDone.TryGetValue(id, out var los) && p.Pass.Aos < los);

    // ---- ascolto

    /// <summary>Con l'ora spostata un ricevitore vero ascolterebbe il satellite nel posto sbagliato.</summary>
    private bool AutoTimeOff => _offset != TimeSpan.Zero && _set.SdrSource != "Sim";

    /// <summary>Cosa impedisce di prendere l'SDR adesso; null se è libero.</summary>
    private string? AutoBusy() =>
        _replay is not null ? "riascolto in corso"
        : _rec is not null ? "registrazione in corso"
        : _idOn ? "Identifica in corso"
        : _dec is Ft4Decoder && _ftTx is not null ? "FT4 in trasmissione"
        : AutoTimeOff ? "tempo simulato: premi «Ora»" : null;

    /// <summary>Ogni mezzo secondo.</summary>
    private void AutoTick(DateTime t)
    {
        if (_autoInTick) return;                               // avviando e fermando l'SDR si ripassa di qui
        _autoInTick = true;
        try
        {
            // finito un passaggio non ascoltato: può essersi liberato il posto per uno che gli si sovrapponeva
            if (_autoQueue.RemoveAll(p => p.Pass.Los <= t.AddSeconds(30)) > 0) _autoDirty = true;
            AutoPlanRefresh(t);
            string wait = "";
            if (_autoRun is { } run)
            {
                if (t >= run.Pass.Los) EndAuto("LOS");
                else if (t < run.Start.AddSeconds(-2) || AutoTimeOff) EndAuto("ora spostata");
            }
            if (_autoRun is null && _set.AutoListen
                && _autoQueue.FirstOrDefault(p => p.Pass.Aos <= t && !AutoSkipped(p)) is { } next)
            {
                if (AutoBusy() is { } why) wait = why;
                else if (DateTime.UtcNow < _autoRetry) wait = _autoNote;
                else StartAuto(next, t);
            }
            ShowAuto(t, wait);
        }
        finally { _autoInTick = false; }
    }

    private void StartAuto(AutoPass p, DateTime t)
    {
        var run = new AutoRun(p, t) { Terra = _set.SdrTerra };
        string folder = _set.AutoFolderPath;
        _autoRun = run;                                        // da qui l'SDR segue il passaggio
        if (run.Terra) SetTerra(false);
        string? err = null;
        try
        {
            Directory.CreateDirectory(folder);
            if (FreeGb(folder) < 1) err = "disco quasi pieno";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { err = ex.Message; }
        if (err is null && _sdr is null)
        {
            run.StartedSdr = true;
            run.OpenedPanel = !_set.SdrPanel;
            if (run.OpenedPanel) SdrToggle.IsChecked = true;
            else StartSdr();
            if (_sdr is null) err = StatusText.Text ?? "SDR non disponibile";
        }
        else SdrFollow();
        if (err is not null || _sdr is not { } rx)
        {
            _autoRun = null;
            _autoNote = err ?? "SDR non disponibile";
            _autoRetry = DateTime.UtcNow.AddSeconds(30);
            if (run.OpenedPanel) SdrToggle.IsChecked = false;
            if (run.Terra) SetTerra(true);
            return;
        }
        _autoNote = "";
        run.Stem = Path.Combine(folder, $"{t:yyyyMMdd_HHmmss}Z_{SafeName(run.Sat.Name)}_{run.Tx.DownlinkHz / 1000:0}kHz_auto");      // il suffisso la distingue dalla registrazione I/Q
        run.Waterfall = new PassWaterfall(rx.ZoomRate, t, run.Pass.Los);
        Demodulator? dm = null;
        if (_set.AutoAudio)
        {
            try
            {
                run.Audio = new MonoWavWriter(run.Stem + "_audio.wav", 48000);
                dm = new Demodulator(rx.ZoomRate, 48000) { Volume = 0.5f };
                if (SdrTargetNow() is { } target) dm.SetMode(ToDemod(target.Mode));
                var wav = run.Audio;
                dm.Audio += m => wav.Write(m.Span);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _autoNote = "audio: " + ex.Message; }
        }
        var (wf, off) = (run.Waterfall, _offset);
        rx.PassTap = iq =>
        {
            wf.Process(iq, DateTime.UtcNow + off);
            dm?.Process(iq);
        };
        run.Ready = true;
        if (_set.AutoIq && StartRecording(true) is { } e) _autoNote = "I/Q: " + e;
        FillAutoRows();
        StatusText.Text = $"Ascolto automatico: {run.Sat.Name}, {run.Tx.Label}";
    }

    /// <summary>Fine del passaggio (o interruzione): salva l'immagine e rimette l'SDR com'era.</summary>
    private void EndAuto(string why, bool sdrStopping = false)
    {
        if (_autoRun is not { Ready: true } run) return;
        var now = Now;
        if (_sdr is { } rx) rx.PassTap = null;
        if (_rec is not null) StopRecording(why);
        _autoRun = null;
        _autoDone[run.Sat.NoradId] = run.Pass.Los;
        run.Audio?.Dispose();
        SaveAuto(run, why);
        if (!sdrStopping)
        {
            if (run.StartedSdr) StopSdr();
            if (run.OpenedPanel) SdrToggle.IsChecked = false;
        }
        if (run.Terra) SetTerra(true);
        _sdrModeTx = null;
        SdrFollow();
        _autoDirty = true;
        FillAutoRows();
    }

    private void SaveAuto(AutoRun run, string why)
    {
        var wf = run.Waterfall!;
        var rows = wf.Snapshot();
        string wav = run.Stem + "_audio.wav";
        if (rows.Count(r => r is not null) * wf.RowS < 20)
        {
            StatusText.Text = $"Ascolto automatico: {run.Sat.Name}, troppo breve per salvarlo ({why})";
            try { if (run.Audio is not null) File.Delete(wav); }
            catch (IOException) { }
            return;
        }
        var (db, hz) = PassWaterfall.CentreTrace(rows, wf.BinHz);
        var rec = new PassRecord
        {
            PngPath = run.Stem + ".png", Satellite = run.Sat.Name, NoradId = run.Sat.NoradId, Transmitter = run.Tx.Label,
            NominalHz = run.Tx.DownlinkHz ?? 0, Mode = run.Tx.Mode ?? "", StartUtc = wf.StartUtc,
            EndUtc = wf.StartUtc.AddSeconds(rows.Length * wf.RowS), AosUtc = run.Pass.Aos, TcaUtc = run.Pass.Tca, LosUtc = run.Pass.Los,
            MaxElDeg = run.Pass.MaxElDeg, TraceDb = Math.Round(db, 2), TraceHz = Math.Round(hz),
        };
        try
        {
            var qth = _set.Qth;
            PassImage.Save(rec.PngPath, rec, rows, wf.Columns, wf.BinHz, wf.RowS, _set.Callsign.Trim(), u => run.Sat.Elevation(u, qth));
            rec.Save();
            StatusText.Text = $"Ascolto automatico: salvato {run.Sat.Name} ({why})" + (run.Audio?.Error is { } e ? ", audio incompleto: " + e : "");
        }
        catch (Exception ex) { StatusText.Text = "Ascolto automatico: immagine non salvata, " + ex.Message; }
        RefreshSaved();
    }

    // ---- scheda

    private void ShowAuto(DateTime t, string wait = "")
    {
        TabAuto.Classes.Set("rec", _autoRun is not null);
        if (!AutoBody.IsVisible) return;
        static string Mmss(TimeSpan d) => d.TotalHours >= 1 ? $"{(int)d.TotalHours} h {d.Minutes:00} m" : $"{(int)d.TotalMinutes}:{d.Seconds:00}";
        (string text, IBrush brush) = _autoRun is { } a
            ? ($"{a.Sat.Name} · {Mmss(t - a.Start)} di {Mmss(a.Pass.Los - a.Start)}" + (_autoNote.Length > 0 ? " · " + _autoNote : ""), Palette.Red)
            : !_set.AutoListen ? ("spento", Palette.Dim)
            : wait.Length > 0 ? ("in attesa: " + wait, Palette.Text)
            : _autoQueue.FirstOrDefault(p => p.Pass.Aos > t && !AutoSkipped(p)) is { } n
                ? ($"{n.Pass.Satellite.Name} fra {Mmss(n.Pass.Aos - t)}", Palette.Green)
                : (_autoPlanning ? "calcolo…" : "nessun passaggio nelle 24 ore", Palette.Dim);
        AutoStatus.Text = text;
        AutoStatus.Foreground = brush;
        ToolTip.SetTip(AutoStatus, text);
        // passaggi finiti, o iniziati e ormai troppo corti
        for (int i = _autoRows.Count - 1; i >= 0; i--)
            if (_autoRows[i].Item.Pass.Los <= t) _autoRows.RemoveAt(i);
        AutoQueueEmpty.IsVisible = _autoRows.Count == 0;
    }

    private void OnAutoToggle(object? sender, RoutedEventArgs e)
    {
        if (_autoUpdating || !_ready) return;
        _set.AutoListen = AutoToggle.IsChecked == true;
        StayAwake(_set.AutoListen);
        _autoRetry = DateTime.MinValue;
        if (_set.AutoListen) _autoDone.Clear();                // riacceso: anche il passaggio interrotto prima
        else EndAuto("fermato");
        FillAutoRows();
        Tick();
    }

    private void OnAutoOption(object? sender, RoutedEventArgs e)
    {
        if (_autoUpdating || !_ready) return;
        _set.AutoIq = AutoIqToggle.IsChecked == true;
        _set.AutoAudio = AutoAudioToggle.IsChecked == true;
    }

    private void OnAutoEl(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string s }) return;
        _set.AutoMinElDeg = Math.Clamp(_set.AutoMinElDeg + 5 * int.Parse(s, It), 0, 80);
        AutoElText.Text = $"{_set.AutoMinElDeg}°";
        _autoDirty = true;
        Tick();
    }

    private readonly List<(DownlinkBand Band, TextBlock Count)> _autoBandRows = [];

    /// <summary>Un tasto per banda, come in FILTRA; quelle oltre il campo dell'SDR non ci sono.</summary>
    private void InitAutoBands()
    {
        foreach (var b in DownlinkBand.All.Where(b => b.LowHz < AutoMaxHz))
        {
            var toggle = new Avalonia.Controls.Primitives.ToggleButton
            {
                Content = b.Code, Width = 72, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                IsChecked = _set.AutoBands.Contains(b.Code),
            };
            toggle.Classes.Add("pill");
            toggle.Classes.Add("small");
            toggle.IsCheckedChanged += (_, _) =>
            {
                _set.AutoBands.RemoveAll(c => c == b.Code);
                if (toggle.IsChecked == true) _set.AutoBands.Add(b.Code);
                AutoBandButton.Classes.Set("on", _set.AutoBands.Count > 0);
                _autoDirty = true;
                Tick();
            };
            var range = new TextBlock { Text = b.HighHz > AutoMaxHz ? "1–1,75 GHz" : b.Range, Margin = new Avalonia.Thickness(12, 0, 0, 0) };
            var count = new TextBlock { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
            range.Classes.Add("label");
            count.Classes.Add("label");
            Grid.SetColumn(range, 1);
            Grid.SetColumn(count, 2);
            AutoBandRows.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("72,*,76"), Children = { toggle, range, count } });
            _autoBandRows.Add((b, count));
        }
        AutoBandButton.Classes.Set("on", _set.AutoBands.Count > 0);
    }

    private void OnAutoBandsOpened(object? sender, EventArgs e)
    {
        foreach (var (band, count) in _autoBandRows)
        {
            int n = _set.Favorites.Distinct().Count(id => id != TestSatellite.NoradId && _catalog.Find(id) is not null
                && AutoPlan.PickTx(_tx.ForSatellite(id), null, AutoMinHz, AutoMaxHz, [band.Code]) is not null);
            count.Text = n == 1 ? "1 satellite" : $"{n} satelliti";
        }
    }

    private void OnAutoSatsOpened(object? sender, EventArgs e)
    {
        AutoSatRows.Children.Clear();
        foreach (var sat in _set.Favorites.Distinct().Where(id => id != TestSatellite.NoradId).Select(id => _catalog.Find(id))
                     .OfType<TrackedSatellite>().OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var tx = AutoTx(sat.NoradId);
            int id = sat.NoradId;
            var name = new TextBlock { Text = sat.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Palette.Text };
            var freq = new TextBlock
            {
                Text = tx is null ? (_set.AutoBands.Count > 0 ? "non in queste bande" : "non ricevibile") : (tx.DownlinkHz!.Value / 1e6).ToString("0.000", It) + " " + tx.Mode,
                FontSize = 12, Foreground = Palette.Dim, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            };
            var box = new CheckBox { IsChecked = tx is not null && !_set.AutoExcluded.Contains(id), IsEnabled = tx is not null };
            if (this.TryFindResource("GsCheck", out var theme) && theme is Avalonia.Styling.ControlTheme ct) box.Theme = ct;
            box.IsCheckedChanged += (_, _) =>
            {
                _set.AutoExcluded.Remove(id);
                if (box.IsChecked != true) _set.AutoExcluded.Add(id);
                _autoDirty = true;
            };
            Grid.SetColumn(name, 1);
            Grid.SetColumn(freq, 2);
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("24,*,Auto"), Margin = new Avalonia.Thickness(0, 0, 14, 0),
                Background = Brushes.Transparent, Children = { box, name, freq },
            };
            row.Tapped += (_, e) => { if (box.IsEnabled && (e.Source == row || e.Source == name || e.Source == freq)) box.IsChecked = box.IsChecked != true; };
            AutoSatRows.Children.Add(row);
        }
    }

    private void RefreshSaved()
    {
        _savedRows.Clear();
        foreach (var r in PassRecord.List(_set.AutoFolderPath)) _savedRows.Add(new SavedPassRow(r, _set.UseLocalTime));
        AutoSavedEmpty.IsVisible = _savedRows.Count == 0;
    }

    private static void OpenPath(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    private void OnAutoFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_set.AutoFolderPath);
            OpenPath(_set.AutoFolderPath);
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void OnSavedDouble(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if ((e.Source as Avalonia.Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        if (AutoSaved.SelectedItem is not SavedPassRow r) return;
        try { OpenPath(r.Rec.PngPath); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private long _savedDeletedAt = long.MinValue / 2;

    /// <summary>Cestino della riga: immagine, dati ed eventuale audio nel Cestino di Windows.</summary>
    private void OnSavedDelete(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as Control)?.DataContext is not SavedPassRow row || Environment.TickCount64 - _savedDeletedAt < 700) return;
        if (!OperatingSystem.IsWindows()) { StatusText.Text = "Cestino disponibile solo su Windows: usare CARTELLA."; return; }
        nint owner = TryGetPlatformHandle()?.Handle ?? 0;
        string png = row.Rec.PngPath;
        if (!RecycleBin.Send(png, owner)) { StatusText.Text = $"Immagine non cancellata: {row.Name} (file in uso o operazione annullata)."; return; }
        RecycleBin.Send(PassRecord.JsonPath(png), owner);
        RecycleBin.Send(Path.ChangeExtension(png, null) + "_audio.wav", owner);
        _savedDeletedAt = Environment.TickCount64;
        _savedRows.Remove(row);
        AutoSavedEmpty.IsVisible = _savedRows.Count == 0;
        StatusText.Text = $"Nel Cestino di Windows: {row.Name} del {row.Date} {row.Time}";
    }

    /// <summary>Con l'ascolto automatico acceso il PC non si sospende da solo (lo schermo può spegnersi).</summary>
    private static void StayAwake(bool on)
    {
        if (OperatingSystem.IsWindows()) SetThreadExecutionState(on ? 0x80000001u : 0x80000000u);
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
