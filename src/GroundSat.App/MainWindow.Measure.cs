// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using GroundSat.Core.Measure;
using GroundSat.Core.Sdr;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

/// <summary>
/// Scheda Misure: Noise Meter sulla IF di un transverter, per portare al massimo il rumore del Sole muovendo la parabola o
/// l'illuminatore. Mentre misura l'SDR resta fermo sulla IF e il guadagno non cambia da solo.
/// </summary>
public partial class MainWindow
{
    private readonly NoiseTrace _noiseTrace = new();
    private NoiseMeter? _noise;
    /// <summary>Banda misurata: finché c'è, l'SDR non si sposta da lì.</summary>
    private FixedWindow? _noiseWindow;
    private NoiseReading _noiseLast;
    private DispatcherTimer? _noiseTimer;
    private DateTime _noiseSeen;
    private bool _noiseUpdating;

    private double NoiseBand => NoiseMeter.BandFor(_sdr?.Source.SampleRate ?? _set.SdrRate);

    private void InitMeasure()
    {
        _noiseUpdating = true;
        foreach (var s in NoiseSpeed.All) NoiseSpeedBox.Items.Add(new ComboBoxItem { Content = $"{s.Name} · {s.TauS.ToString("0.#", It)} s" });
        NoiseSpeedBox.SelectedIndex = Math.Clamp(_set.NoiseSpeed, 0, NoiseSpeed.All.Count - 1);
        _noiseUpdating = false;
        _noiseTrace.Speed = NoiseSpeed.All[NoiseSpeedBox.SelectedIndex];
        ShowNoiseIf();
        ShowNoise();
        InitGuide();
    }

    private void ShowNoiseIf() => NoiseIfBox.Text = (_set.MeasureIfHz / 1e6).ToString("0.000###", It);

    private void OnNoiseIfKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) ShowNoiseIf();
        else if (e.Key != Key.Enter) return;
        else SetNoiseIf();
        e.Handled = true;
        FocusManager?.ClearFocus();
    }

    private void OnNoiseIfLeft(object? sender, RoutedEventArgs e) => SetNoiseIf();

    private void SetNoiseIf()
    {
        if (!ManualTuning.TryParse(NoiseIfBox.Text, out double hz))
        {
            StatusText.Text = $"IF non valida: da {ManualTuning.MinHz / 1e6:0} a {ManualTuning.MaxHz / 1e6:0} MHz, per esempio 145,000.";
            ShowNoiseIf();
            return;
        }
        hz = Math.Round(hz / 1000) * 1000;
        bool changed = hz != _set.MeasureIfHz;
        _set.MeasureIfHz = hz;
        ShowNoiseIf();
        if (changed && _noise is not null)
        {
            PlaceNoiseWindow();
            RestartNoise();
        }
        ShowNoise();
    }

    private void PlaceNoiseWindow()
    {
        double half = NoiseBand / 2;
        _noiseWindow = new FixedWindow((long)_set.MeasureIfHz, _set.MeasureIfHz - half, _set.MeasureIfHz + half);
        SdrFollow();
    }

    private void OnNoiseToggle(object? sender, RoutedEventArgs e)
    {
        if (_noiseUpdating || !_ready) return;
        if (NoiseToggle.IsChecked == true) StartNoise();
        else StopNoise();
    }

    private void StartNoise()
    {
        if (_noise is not null) return;
        string? err = _auto is not null ? "ascolto automatico in corso: spegni AUTO"
            : _rec is not null ? "registrazione in corso"
            : _replay is not null ? "riascolto in corso"
            : _idOn ? "Identifica in corso" : null;
        if (err is null && _sdr is null)
        {
            _noiseStarting = true;
            if (SdrToggle.IsChecked == true) StartSdr();
            else SdrToggle.IsChecked = true;                 // apre il pannello e avvia l'SDR
            _noiseStarting = false;
            if (_sdr is null) err = "l'SDR non si avvia";
        }
        if (err is not null || _sdr is not { } rx)
        {
            if (err != "l'SDR non si avvia") StatusText.Text = "Noise Meter: " + err;      // altrimenti il motivo è già scritto
            Dispatcher.UIThread.Post(ShowNoise);             // qui dentro il tasto resterebbe acceso
            return;
        }
        _noiseTrace.Reset();
        _noiseSeen = DateTime.UtcNow;
        _noise = new NoiseMeter(rx.Source.SampleRate);
        PlaceNoiseWindow();
        PrepareSdr(rx.Source);
        rx.Noise = _noise;
        _noiseTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => NoiseTick());
        _noiseTimer.Start();
        ShowNoise();
    }

    /// <param name="follow">L'SDR torna sul satellite; no se si sta fermando.</param>
    private void StopNoise(bool follow = true)
    {
        if (_noise is null) return;
        _noiseTimer?.Stop();
        if (_sdr is { } rx) rx.Noise = null;
        _noise = null;
        RestoreSdr();
        _noiseWindow = null;
        AbortGuide("il Noise Meter si è fermato");
        CloseBig();
        ShowNoise();
        if (follow) SdrFollow();
    }

    // ---- impostazioni dell'SDR per la misura

    private bool _noiseStarting;                             // l'SDR si avvia per misurare: niente bias-tee
    private AutoLevel? _level;                               // regolazione in corso (null = guadagno fisso)
    private DateTime _levelSet;
    private int _noiseGain;

    /// <summary>
    /// Guadagno fisso (AGC spento) con il preset più sensibile, bias-tee spento, e livello regolato da solo prima della misura. Le
    /// impostazioni per i satelliti non si toccano: tornano alla fine.
    /// </summary>
    private void PrepareSdr(ISdrSource src)
    {
        _noiseGain = _set.SdrGain;
        _level = null;
        try
        {
            if (src is AirspySource a)
            {
                a.SetBiasTee(false);
                a.SetGainMode(AirspyGainMode.Sensitivity);
                _level = new AutoLevel(-30, _noiseGain);
            }
            else if (src is RtlSdrSource r)
            {
                r.BiasTeeOff();
                _level = new AutoLevel(-24, _noiseGain);     // 8 bit: più in alto, o conta il rumore di quantizzazione
            }
        }
        catch (Exception ex) { StatusText.Text = "SDR: " + ex.Message; }
        _levelSet = DateTime.UtcNow;
    }

    /// <summary>Tornano preset e guadagno dei satelliti. Il bias-tee no: la IF potrebbe essere ancora collegata.</summary>
    private void RestoreSdr()
    {
        _level = null;
        ShowGain(_set.SdrGain);
        SdrGainSlider.IsEnabled = true;
        if (_sdr?.Source is not { } src) return;
        try
        {
            if (src is AirspySource a) a.SetGainMode(_set.SdrGainMode == "Sensitivity" ? AirspyGainMode.Sensitivity : AirspyGainMode.Linearity);
            src.SetGain(_set.SdrGain);
        }
        catch (Exception ex) { StatusText.Text = "SDR: " + ex.Message; }
        if (_set.SdrBiasTee && src is AirspySource or RtlSdrSource)
            StatusText.Text = "Bias-tee spento per la misura: per riaccenderlo stacca la IF, poi STOP e START dell'SDR.";
    }

    private void ShowGain(int step)
    {
        bool was = _sdrUpdating;
        _sdrUpdating = true;
        SdrGainSlider.Value = step;
        SdrGainText.Text = step.ToString(It);
        _sdrUpdating = was;
    }

    private void SetNoiseGain(int step)
    {
        _noiseGain = step;
        ShowGain(step);
        try { _sdr?.Source.SetGain(step); }
        catch (Exception ex) { StatusText.Text = "SDR: " + ex.Message; }
        _levelSet = DateTime.UtcNow;
    }

    private void NoiseGainByHand(int step)
    {
        _level = null;
        SetNoiseGain(step);
        RestartNoise(gain: true);
    }

    /// <summary>Un passo della regolazione; vero finché non è finita.</summary>
    private bool Leveling(NoiseMeter m)
    {
        (double InputDb, double Clipped)? last = null;
        while (m.Inputs.TryDequeue(out var i))
        {
            last = i;
            _noiseSeen = DateTime.UtcNow;
        }
        if (_level is not { } level) return false;
        // i campioni ancora in viaggio hanno il guadagno di prima
        if ((DateTime.UtcNow - _levelSet).TotalSeconds < 0.8) return true;
        if (last is not { } now)
        {
            if (m.Readings.TryDequeue(out var r)) now = (r.InputDb, r.Clipped);
            else return true;
        }
        if (level.Add(now.InputDb, now.Clipped))
        {
            SetNoiseGain(level.Step);
            m.Restart();
        }
        if (!level.Done) return true;
        _level = null;
        return false;
    }

    /// <summary>Guadagno o frequenza cambiati: le letture di prima non sono confrontabili, zero compreso.</summary>
    private void RestartNoise(bool gain = false)
    {
        if (_noise is null) return;
        _noise.Restart();
        // prima della prima lettura il guadagno si può ancora cambiare
        if (!gain || _guide is { State: GuideState.Measuring } or { Readings.Count: > 0 }) AbortGuide("guadagno o frequenza cambiati");
        _noiseTrace.Reset();
        _noiseLast = default;
        _noiseSeen = DateTime.UtcNow;
        ShowNoise();
    }

    private void NoiseTick()
    {
        if (_noise is not { } m || _sdr is null) return;
        bool leveling = Leveling(m);
        SdrGainSlider.IsEnabled = _guide is not ({ State: GuideState.Measuring } or { Readings.Count: > 0 });
        while (m.Readings.TryDequeue(out var r))
        {
            if (leveling) continue;
            _noiseLast = r;
            _noiseSeen = DateTime.UtcNow;
            _noiseTrace.Add(r);
            GuideAdd(r);
            if (_noise is null) return;                      // la misura guidata è finita e ha fermato tutto
        }
        SimulateSearch();
        if (_set.MeasureGuided) ShowGuide();
        else ShowNoise();
        UpdateBig();
    }

    private void OnNoiseZero(object? sender, RoutedEventArgs e) { _noiseTrace.Zero(); ShowNoise(); }
    private void OnNoiseMax(object? sender, RoutedEventArgs e) { _noiseTrace.ResetMax(); ShowNoise(); }

    private void OnNoiseSpeed(object? sender, SelectionChangedEventArgs e)
    {
        if (_noiseUpdating || NoiseSpeedBox.SelectedIndex < 0) return;
        _set.NoiseSpeed = NoiseSpeedBox.SelectedIndex;
        _noiseTrace.Speed = NoiseSpeed.All[_set.NoiseSpeed];
        ShowNoise();
    }

    private void ShowNoise()
    {
        bool on = _noise is not null, has = _noiseTrace.HasLevel;
        _noiseUpdating = true;
        NoiseToggle.IsChecked = on;
        _noiseUpdating = false;
        TabMeasure.Classes.Set("rec", on);
        NoiseZeroButton.IsEnabled = NoiseMaxButton.IsEnabled = on && has;

        double half = NoiseBand / 2;
        NoiseBandText.Text = $"{((_set.MeasureIfHz - half) / 1e6).ToString("0.00", It)}–{((_set.MeasureIfHz + half) / 1e6).ToString("0.00", It)} MHz";

        int trend = on ? _noiseTrace.Trend : 0;
        var brush = !has || !on ? Palette.Dim : trend > 0 ? Palette.Green : trend < 0 ? Palette.Red : Palette.Text;
        NoiseBig.Text = has ? Signed(_noiseTrace.DeltaDb, 2) : "—";
        NoiseArrow.Text = !on || !has ? "" : trend > 0 ? "▲" : trend < 0 ? "▼" : "";
        NoiseBig.Foreground = NoiseArrow.Foreground = brush;
        NoiseMaxText.Text = has ? $"{Signed(_noiseTrace.MaxDb - _noiseTrace.ZeroDb, 2)} dB" : "—";
        NoiseBelowText.Text = has ? $"{Signed(_noiseTrace.LevelDb - _noiseTrace.MaxDb, 2)} dB" : "—";
        NoiseSigmaText.Text = has && double.IsFinite(_noiseTrace.SigmaDb) ? $"±{_noiseTrace.SigmaDb.ToString("0.000", It)} dB" : "—";

        var (note, color) = NoiseNote(on, has);
        NoiseNoteText.Text = note;
        NoiseNoteText.Foreground = color;
        if (has) NoiseChart.SetData(_noiseTrace.Points, _noiseTrace.TimeS, _noiseTrace.Speed.ChartS, _noiseTrace.ZeroDb, _noiseTrace.MaxDb);
        else NoiseChart.Clear();
    }

    /// <summary>Che cosa va sistemato, o come sta andando.</summary>
    private (string Text, IBrush Color) NoiseNote(bool on, bool has)
    {
        if (!on)
            return (has ? "Misura ferma." : "Collega la IF del transverter all'SDR e premi MISURA, o GRANDE per la lettura a schermo intero. Prima controlla che il transverter non possa trasmettere e che sul cavo non ci sia tensione.", Palette.Dim);
        if ((DateTime.UtcNow - _noiseSeen).TotalSeconds > 4) return ("Dall'SDR non arrivano campioni.", Palette.Red);
        if (_level is not null) return ($"Regolo il livello dell'SDR (RF {_noiseGain}): non muovere la parabola…", Palette.Amber);
        if (!has) return ("Imparo la forma della banda, un paio di secondi: non muovere la parabola…", Palette.Amber);
        string level = $"Ingresso SDR {_noiseLast.InputDb.ToString("0", It).Replace('-', '−')} dBFS";
        bool locked = !SdrGainSlider.IsEnabled;
        if (_noiseLast.Clipped > 1e-5 || _noiseLast.InputDb > -10) return (level + (locked ? "\ntroppo forte: annulla e ricomincia" : "\ntroppo forte: abbassa RF"), Palette.Red);
        if (_noiseLast.Excluded > 0.3) return ($"{level}\nbanda occupata al {_noiseLast.Excluded * 100:0}%: cambia IF", Palette.Amber);
        if (_noiseLast.InputDb < -42) return (level + (locked ? "\nbasso: controlla il cavo della IF" : _noiseGain >= 21 ? "\nbasso: IF collegata e transverter acceso?" : "\nbasso: alza RF"), Palette.Amber);
        return ($"{level}, bene · RF {_noiseGain}{(locked ? " bloccato" : "")}, AGC spento\nsegnali scartati: {(_noiseLast.Excluded * 100).ToString("0.0", It)}% della banda", Palette.Dim);
    }
}
