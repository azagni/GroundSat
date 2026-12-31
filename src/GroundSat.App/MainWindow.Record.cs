// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GroundSat.Core.Cat;
using GroundSat.Core.Orbit;
using GroundSat.Core.Sdr;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

/// <summary>Riga dell'elenco delle registrazioni.</summary>
public sealed class RecRow(IqRecording r, bool local)
{
    public IqRecording Rec { get; } = r;
    public string Date { get; } = (local ? r.StartUtc.ToLocalTime() : r.StartUtc).ToString("dd/MM/yy");
    public string Time { get; } = (local ? r.StartUtc.ToLocalTime() : r.StartUtc).ToString("HH:mm:ss");
    public string Name => Rec.Satellite;
    public string Length => $"{(int)Rec.Duration.TotalMinutes}:{Rec.Duration.Seconds:00}";
    public string Size => $"{Rec.Samples * 4 / 1e6:0} MB";
    public string Transmitter => Rec.Transmitter;
}

/// <summary>
/// Misura del Doppler vero sulla portante del satellite, registrazione del canale I/Q e riascolto.
/// Il riascolto porta l'orologio all'inizio della registrazione e mette il file al posto dell'SDR: mappa, Doppler,
/// cascata, decoder e DRIFT rifanno il passaggio. In tempo simulato rotore, CAT e trasmissione sono sospesi.
/// </summary>
public partial class MainWindow
{
    // ---- Doppler misurato

    private readonly record struct Measured(int Sat, string Tx, DateTime T, double ShiftHz, double DiffHz, double SlopeHzS);
    private readonly List<Measured> _measured = [];
    private CarrierMeter? _meter;

    /// <summary>
    /// Misura accesa solo con un trasmettitore a frequenza singola in vista. Mezza banda zero cerca la portante (CW);
    /// per FM, FSK e PSK si prende il baricentro dello spettro.
    /// </summary>
    private void MeterSync(SdrReceiver rx, SdrTarget? t)
    {
        if (_autoRun is not null) { rx.Meter = _meter = null; return; }      // si misura solo il satellite selezionato
        if (_idOn) { IdMeterSync(rx, t); return; }
        double half = double.NaN;
        var tx = CurrentTx;
        bool time = _offset == TimeSpan.Zero || _sim is not null || _replay is not null;
        if (t is { InView: true } && time && !_set.SdrTerra && tx is { IsTransponder: false })
        {
            double baud = tx.Baud ?? 0;
            half = t.Mode == CatMode.Cw || tx.IsCarrier ? 0
                 : baud >= 4800 ? 0.8 * baud
                 : t.Mode == CatMode.Fm ? 6000
                 : baud > 0 ? Math.Max(1000, baud) : double.NaN;      // voce SSB: niente portante da misurare
        }
        if (double.IsNaN(half)) { rx.Meter = _meter = null; return; }
        if (_meter is null || rx.Meter is null) rx.Meter = _meter = new CarrierMeter(rx.ZoomRate);
        _meter.HalfBandHz = half;
        _meter.SearchHz = Math.Clamp(1000 + 1e-5 * t!.NominalHz, 1500, 8000);
    }

    /// <summary>Letture nuove: scostamento dalla nominale, differenza dalla curva calcolata e pendenza della curva.</summary>
    private void MeterDrain()
    {
        if (_idOn) { IdDrain(); return; }
        if (_meter is not { } m || Selected is not { } sat || CurrentTx is not { DownlinkHz: double hz } tx) return;
        while (m.Readings.TryDequeue(out var r))
        {
            var t = r.Utc + _offset;
            double? Shift(double s) => sat.Compute(t.AddSeconds(s), _set.Qth) is { } st ? Doppler.Downlink(hz, st.Look.RangeRateKmS) - hz : null;
            if (Shift(-0.5) is not double a || Shift(0) is not double c || Shift(0.5) is not double b) continue;
            _measured.Add(new Measured(sat.NoradId, tx.Uuid, t, r.Hz - hz, r.Hz - hz - c, b - a));
        }
        if (m.Interference.Length > 0)
            _measured.RemoveAll(p => p.Sat == sat.NoradId && p.Tx == tx.Uuid && m.IsSpoiled(p.T - _offset, p.ShiftHz + hz));
        if (_measured.Count > 20000) _measured.RemoveRange(0, 5000);
    }

    // ---- registrazione

    private readonly ObservableCollection<RecRow> _recRows = [];
    private IqRecorder? _rec;
    private (int Sat, string Tx) _recKey;
    private bool _recByAuto, _recUpdating;
    private int _recSkip = -1;              // satellite di cui non riprendere da soli il passaggio (fermato a mano)

    private void InitRecord()
    {
        RecList.ItemsSource = _recRows;
        RecAutoToggle.IsChecked = _set.RecordAuto;
        RefreshRecordings();
        ShowRecord();
    }

    private void RefreshRecordings()
    {
        string? keep = (RecList.SelectedItem as RecRow)?.Rec.WavPath;
        _recRows.Clear();
        foreach (var r in IqRecording.List(_set.RecordFolderPath))
            if (r.WavPath != _rec?.Info.WavPath) _recRows.Add(new RecRow(r, _set.UseLocalTime));
        RecList.SelectedItem = _recRows.FirstOrDefault(r => r.Rec.WavPath == keep);
        RecEmpty.IsVisible = _recRows.Count == 0;
    }

    private long _recDeletedAt = long.MinValue / 2;

    /// <summary>Cestino della riga: .wav e .json nel Cestino di Windows.</summary>
    private void OnRecDelete(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as Control)?.DataContext is not RecRow row) return;
        // dopo una cancellazione le righe salgono: il secondo clic di un doppio clic colpirebbe la registrazione seguente
        if (Environment.TickCount64 - _recDeletedAt < 700) return;
        string wav = row.Rec.WavPath, what = $"{row.Name} del {row.Date} {row.Time}";
        if (_replayInfo?.WavPath == wav) { StatusText.Text = "Registrazione in riascolto: premere STOP prima di cancellarla."; return; }
        if (!OperatingSystem.IsWindows()) { StatusText.Text = "Cestino disponibile solo su Windows: usare CARTELLA."; return; }
        nint owner = TryGetPlatformHandle()?.Handle ?? 0;
        // prima il .wav: se è in uso il .json resta e la registrazione è ancora intera
        if (!RecycleBin.Send(wav, owner))
        {
            StatusText.Text = $"Registrazione non cancellata: {what} (file in uso o operazione annullata).";
            return;
        }
        bool json = RecycleBin.Send(IqRecording.JsonPath(wav), owner);
        _recDeletedAt = Environment.TickCount64;
        _recRows.Remove(row);
        RecEmpty.IsVisible = _recRows.Count == 0;
        StatusText.Text = json ? $"Registrazione nel Cestino di Windows: {what}"
                               : $"Registrazione nel Cestino di Windows, ma il file .json è rimasto: {what}";
        ShowRecord();
    }

    private (int, string) RecKeyNow => (_set.SdrTerra ? 0 : _set.SelectedId, CurrentTx?.Uuid ?? "");

    private static double FreeGb(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace / 1e9; }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return double.MaxValue; }
    }

    /// <summary>Nome di satellite adatto a un nome di file.</summary>
    private static string SafeName(string name)
    {
        string safe = string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : ' ')).Trim();
        while (safe.Contains("  ")) safe = safe.Replace("  ", " ");
        return safe.Replace(' ', '_');
    }

    private string? StartRecording(bool auto)
    {
        if (_rec is not null) return null;
        if (_replay is not null) return "è in corso un riascolto";
        if (_noise is not null) return "è in corso il Noise Meter";
        if (_auto is not null) return "ascolto automatico in corso, per l'I/Q c'è il tasto nella scheda Auto";
        if (_sdr is not { } rx) return "l'SDR è fermo";
        if (_offset != TimeSpan.Zero && _sim is null) return "tempo simulato: premi «Ora»";
        if (SdrTargetNow() is not { } t || CurrentTx is not { } tx) return "nessun downlink da registrare";
        string folder = _set.RecordFolderPath;
        if (FreeGb(folder) < 2) return "meno di 2 GB liberi sul disco";
        var sat = _set.SdrTerra ? null : Selected;
        var now = Now;
        string name = sat?.Name ?? "Terrestre";
        string safe = SafeName(name);
        try
        {
            _rec = new IqRecorder(new IqRecording
            {
                WavPath = Path.Combine(folder, $"{now:yyyyMMdd_HHmmss}Z_{safe}_{(_set.SdrTerra ? t.RxHz : t.NominalHz) / 1000:0}kHz.wav"),
                Satellite = name, NoradId = sat?.NoradId ?? 0,
                TleLine1 = sat?.Tle.Line1 ?? "", TleLine2 = sat?.Tle.Line2 ?? "",
                TransmitterUuid = tx.Uuid, Transmitter = _set.SdrTerra ? TerraName : tx.Label,
                NominalHz = _set.SdrTerra ? t.RxHz : t.NominalHz, Mode = t.Mode.ToString(),
                StartUtc = now, SampleRate = rx.ZoomRate, Source = rx.Source.Name,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return ex.Message; }
        rx.Recorder = _rec;
        _recKey = RecKeyNow;
        _recByAuto = auto;
        StatusText.Text = $"Registrazione avviata: {name}";
        ShowRecord();
        return null;
    }

    private void StopRecording(string why = "")
    {
        if (_rec is not { } r) return;
        if (_sdr is { } rx) rx.Recorder = null;
        _rec = null;
        r.Dispose();
        StatusText.Text = r.Error is { } err ? "Registrazione: " + err
            : $"Registrazione salvata: {r.Info.Satellite}, {(int)r.Info.Duration.TotalMinutes}:{r.Info.Duration.Seconds:00}" + (why.Length > 0 ? $" ({why})" : "");
        RefreshRecordings();
        ShowRecord();
    }

    private void OnRecToggle(object? sender, RoutedEventArgs e)
    {
        if (_recUpdating || !_ready) return;
        if (RecToggle.IsChecked == true)
        {
            if (StartRecording(false) is { } err) StatusText.Text = "Registrazione: " + err + ".";
        }
        else
        {
            if (_recByAuto) _recSkip = _recKey.Sat;
            StopRecording();
        }
        ShowRecord();
    }

    private void OnRecAuto(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _set.RecordAuto = RecAutoToggle.IsChecked == true;
        ShowRecord();
    }

    private void OnRecFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_set.RecordFolderPath);
            Process.Start(new ProcessStartInfo(_set.RecordFolderPath) { UseShellExecute = true });
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    /// <summary>Ogni mezzo secondo: letture della portante, partenza e fine automatiche, stato.</summary>
    private void RecordTick(bool inView)
    {
        MeterDrain();
        IdentifyTick();
        if (_rec is { } r)
        {
            if (r.Error is not null) StopRecording();
            else if (RecKeyNow != _recKey) StopRecording("cambiato trasmettitore");
            else if (_recByAuto && !inView) StopRecording("LOS");
            else if (FreeGb(_set.RecordFolderPath) < 1) StopRecording("disco quasi pieno");
        }
        if (!inView || _set.SelectedId != _recSkip) _recSkip = -1;
        // il satellite di prova è sempre in vista: da solo non si registra
        if (_autoRun is null && _set.RecordAuto && _rec is null && _noise is null && !_bandTest && inView && _recSkip < 0 && _sdr is not null && _replay is null && !_set.SdrTerra
            && _set.SelectedId != TestSatellite.NoradId && (_offset == TimeSpan.Zero || _sim is not null) && StartRecording(true) is not null)
            _recSkip = _set.SelectedId;                       // non si riprova a ogni giro
        ShowRecord();
    }

    private void ShowRecord()
    {
        _recUpdating = true;
        RecToggle.IsChecked = _rec is not null;
        _recUpdating = false;
        string Mmss(double s) => $"{(int)s / 60}:{(int)s % 60:00}";
        // finestra stretta: durante registrazione e riascolto CARTELLA cede il posto allo stato, senza il nome
        bool narrow = RecordHead.Bounds.Width is > 0 and < 460;
        RecFolderButton.IsVisible = !narrow || _rec is null && _replay is null;
        string Name(string n) => narrow ? "" : " · " + n;
        if (_rec is { } r)
        {
            double s = r.Samples / r.Info.SampleRate;
            RecStatus.Text = $"{Mmss(s)} · {r.Samples * 4 / 1e6:0} MB{Name(r.Info.Satellite)}";
            RecStatus.Foreground = Palette.Red;
        }
        else if (_replay is { } p && _replayInfo is { } i)
        {
            RecStatus.Text = $"{(narrow ? "" : "riascolto ")}{Mmss(p.Played / i.SampleRate)} di {Mmss(i.Duration.TotalSeconds)}{Name(i.Satellite)}";
            RecStatus.Foreground = Palette.Green;
        }
        else
        {
            RecStatus.Text = _sdr is null ? "SDR fermo" : _set.RecordAuto ? "in attesa dell'AOS" : "";
            RecStatus.Foreground = Palette.Dim;
        }
        RecToggle.IsEnabled = _replay is null;
        RecPlayButton.Content = _replay is null ? "RIASCOLTA" : "STOP";
        RecPlayButton.Classes.Set("stop", _replay is not null);
        RecPlayButton.IsEnabled = _replay is not null || RecList.SelectedItem is RecRow;
        TabOther.Classes.Set("rec", _rec is not null);          // scheda in rosso: si vede anche dalle altre
    }

    private void OnRecSelected(object? sender, SelectionChangedEventArgs e) => ShowRecord();

    // ---- riascolto

    private FileSource? _replay;
    private IqRecording? _replayInfo;
    private sealed record LiveState(int Selected, string? Tx, bool Terra, double TerraHz, string? TerraMode, bool Panel, bool Running, TrackedSatellite? Sat);
    private LiveState? _live;

    private void OnRecPlay(object? sender, RoutedEventArgs e)
    {
        if (_replay is not null) EndReplay("fermato");
        else if (RecList.SelectedItem is RecRow r) BeginReplay(r.Rec);
    }

    private void OnRecDouble(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        // sul cestino il doppio clic non deve far partire il riascolto
        if ((e.Source as Avalonia.Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        if (_replay is null && RecList.SelectedItem is RecRow r) BeginReplay(r.Rec);
    }

    private void BeginReplay(IqRecording r)
    {
        bool terra = r.NoradId == 0;
        TrackedSatellite? then = null;
        if (!terra)
        {
            // gli elementi orbitali di allora: con quelli di oggi un vecchio passaggio cadrebbe altrove
            try { then = new TrackedSatellite(Tle.Parse(r.TleLine1, r.TleLine2, r.Satellite)); }
            catch (Exception ex) { StatusText.Text = "Riascolto: TLE della registrazione non valido, " + ex.Message; return; }
        }
        EndAuto("riascolto");
        StopRecording("riascolto");
        _live = new LiveState(_set.SelectedId, terra ? null : _set.SelectedTransmitter.GetValueOrDefault(r.NoradId), _set.SdrTerra, _set.SdrTerraHz,
                              _set.SdrModeByTx.GetValueOrDefault(TerraUuid), _set.SdrPanel, _sdr is not null, terra ? null : _catalog.Swap(r.NoradId, then));
        StopSdr();
        var src = new FileSource(r);
        src.Ended += () => Dispatcher.UIThread.Post(() => { if (ReferenceEquals(_replay, src)) EndReplay("fine del file"); });
        _replay = src;
        _replayInfo = r;
        if (terra)
        {
            _set.SdrTerraHz = r.TuneHz[0];
            _set.SdrModeByTx[TerraUuid] = r.Mode;
        }
        else
        {
            _set.SelectedId = r.NoradId;
            _set.SelectedTransmitter[r.NoradId] = r.TransmitterUuid;
        }
        _offset = r.StartUtc - DateTime.UtcNow;
        ForgetOrbit();
        _measured.RemoveAll(m => m.Sat == r.NoradId && m.T >= r.StartUtc.AddMinutes(-1) && m.T <= r.StartUtc + r.Duration + TimeSpan.FromMinutes(1));
        SetTerra(terra);
        Tick();
        // la frequenza su cui si stava ascoltando (nei transponder non è il centro della banda)
        if (!terra && SdrTargetNow() is { } t && Math.Abs(r.TuneHz[0] - t.RxHz) is > 50 and < 1e6) ShiftSatellite(r.TuneHz[0] - t.RxHz);
        _offset = r.StartUtc - DateTime.UtcNow;
        if (_set.SdrPanel) StartSdr();
        else SdrToggle.IsChecked = true;
        Tick();
        if (_replay is not null) StatusText.Text = $"Riascolto di {r.Satellite}: orologio al {r.StartUtc:dd/MM/yyyy HH:mm} UTC, rotore e CAT sospesi";
    }

    /// <summary>Torna al presente, con satellite, trasmettitore e SDR di prima.</summary>
    private void EndReplay(string why, bool closing = false)
    {
        if (_replay is null) return;
        _replay = null;                                        // prima: StopSdr non deve richiamare qui
        StopSdr();
        var r = _replayInfo!;
        _replayInfo = null;
        if (_live is { } l)
        {
            if (r.NoradId != 0)
            {
                _catalog.Swap(r.NoradId, l.Sat);
                if (l.Tx is null) _set.SelectedTransmitter.Remove(r.NoradId);
                else _set.SelectedTransmitter[r.NoradId] = l.Tx;
            }
            if (l.TerraMode is null) _set.SdrModeByTx.Remove(TerraUuid);
            else _set.SdrModeByTx[TerraUuid] = l.TerraMode;
            _set.SelectedId = l.Selected;
            _set.SdrTerraHz = l.TerraHz;
            _offset = TimeSpan.Zero;
            _live = null;
            if (closing) { _set.SdrTerra = l.Terra; _set.SdrPanel = l.Panel; return; }
            ForgetOrbit();
            SetTerra(l.Terra);
            Tick();
            if (!l.Panel) SdrToggle.IsChecked = false;
            else if (l.Running) StartSdr();
        }
        StatusText.Text = "Riascolto: " + why;
        ShowRecord();
    }

    private void SetTerra(bool on)
    {
        _terraAnchor = _set.SdrTerraHz;
        if (SdrTerraToggle.IsChecked == on) ShowTerraHz();
        else SdrTerraToggle.IsChecked = on;
        _sdrModeTx = null;
    }

    /// <summary>Cambiati ora o elementi orbitali: traccia, passaggi e radar da rifare.</summary>
    private void ForgetOrbit()
    {
        _txShownFor = -1;
        _trackKey = (-1, DateTime.MinValue);
        _radarKey = (-1, DateTime.MinValue);
        _radarPass = null;
        _driftChosen = null;
        _passesDirty = true;
        _decView = null;
    }
}
