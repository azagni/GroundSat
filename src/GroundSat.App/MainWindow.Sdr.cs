// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GroundSat.Core.Decoders;
using GroundSat.Core.Sdr;
using GroundSat.Core.Tracking;

// AudioOut è solo Windows: si crea dopo il controllo OperatingSystem.IsWindows(), altrove resta null
#pragma warning disable CA1416

namespace GroundSat.App;

/// <summary>
/// Cosa deve ascoltare l'SDR in questo istante: <paramref name="RxHz"/> è il downlink già corretto per
/// il Doppler (frequenza a terra), <paramref name="NominalHz"/> quella del trasmettitore a bordo;
/// <paramref name="PassbandShiftHz"/> è il centro della banda passante rispetto a RxHz (USB +1500, LSB −1500).
/// </summary>
/// <paramref name="TxUuid"/> identifica il trasmettitore (per il modo scelto a mano), <paramref name="ModeText"/> è
/// il modo con la sua banda e da dove viene, per la didascalia. <paramref name="SignalHz"/>: dove arriva a terra il
/// segnale nominale, comunque sia messa la sintonia (serve alla sorgente simulata).
public sealed record SdrTarget(string Label, double NominalHz, double RxHz, double PassbandHz, double PassbandShiftHz, bool InView,
                               string TxUuid = "", string ModeText = "", string AutoMode = "", string ModeWhy = "",
                               GroundSat.Core.Cat.CatMode Mode = GroundSat.Core.Cat.CatMode.Usb,
                               double BandLowHz = double.NaN, double BandHighHz = double.NaN,
                               double SignalHz = double.NaN);

/// <summary>
/// Cascata SDR sotto la mappa: una sola, con l'ampiezza scelta dallo slider. Fino a 40 kHz usa lo zoom
/// (48 kS/s, ~23 Hz per riga); oltre, un ritaglio dello spettro largo; all'ultimo scatto tutta la banda.
/// Come in SkyRoof il riquadro di frequenze sta fermo (centrato sul downlink nominale) e il Doppler muove
/// il cursore del downlink; se il cursore arriva vicino al bordo il riquadro salta una volta, lasciandolo
/// dal lato da cui la deriva lo farà riattraversare. Un clic sintonizza come la manopola della radio.
/// </summary>
public partial class MainWindow
{
    private bool _spanShort;
    private void ShowSpan()
    {
        string s = SpanLabel(_windowShown is { } w ? w.WidthHz : _segmentShown > 0 ? _segmentShown : SpanNow(), _sdr?.Source.SampleRate ?? _set.SdrRate);
        SdrSpanText.Text = _spanShort ? s.Replace(" kHz", "k").Replace(" MHz", "M") : s;
    }

    /// <summary>Ampiezze dello slider (Hz); 0 = tutta la banda della sorgente.</summary>
    private static readonly double[] SdrSpans = [3e3, 6e3, 12e3, 24e3, 40e3, 100e3, 250e3, 500e3, 1e6, 2e6, 3e6, 0];

    /// <summary>Lo slider finisce su «tutta la banda»: le ampiezze che la sorgente non copre non ci sono.</summary>
    private void FitSpans()
    {
        double fs = _sdr?.Source.SampleRate ?? _set.SdrRate;
        bool was = _sdrUpdating;
        _sdrUpdating = true;                                    // la scelta salvata non cambia
        SdrSpanSlider.Maximum = SdrSpans.Count(s => s > 0 && s < fs);
        SdrSpanSlider.Value = Math.Clamp(_set.SdrSpanIndex, 0, SdrSpanSlider.Maximum);
        _sdrUpdating = was;
    }

    private double SpanNow() => SdrSpans[Math.Clamp(_set.SdrSpanIndex, 0, SdrSpans.Length - 1)] is var s && s < (_sdr?.Source.SampleRate ?? _set.SdrRate) ? s : 0;

    private const double ZoomMaxSpan = 40e3;

    /// <summary>Istantanea per il thread dei campioni: dove ritagliare.</summary>
    private sealed record SdrView(double FrameHz, long CenterHz, double SpanHz, bool UseZoom);

    private SdrReceiver? _sdr;
    private Demodulator? _demod;
    private AudioOut? _audio;
    private SimSource? _sim;
    private DispatcherTimer? _sdrTimer;
    private volatile SdrView? _sdrView;
    private double _sdrNominal = double.NaN;
    /// <summary>Centro del riquadro della cascata (fermo durante il passaggio) e chi l'ha deciso.</summary>
    private double _sdrFrame = double.NaN, _sdrFrameSpan, _sdrFrameNominal = double.NaN, _sdrLastRx = double.NaN;
    private int _sdrDrift = -1;     // verso del Doppler: −1 in discesa (il caso tipico), +1 in salita
    private string _sdrInfo = "";
    private bool _sdrUpdating;
    private DemodMode _sdrModeCw = DemodMode.Cw;   // modo con cui il decoder CW cerca la nota
    private string? _sdrModeTx;     // trasmettitore a cui si riferisce la scelta mostrata nel selettore

    /// <summary>Larghezza di un gruppo sotto la quale nome e valore («Offset +20 dB») non stanno affiancati.</summary>
    private const double SdrGroupMinWidth = 88;

    /// <summary>
    /// I cinque gruppi si dividono in parti uguali lo spazio libero. Se diventano troppo stretti la riga prima
    /// guadagna spazio (titolo nascosto, margini e casella ppm ridotti); se non basta spariscono i nomi: resta
    /// il valore sul suo cursore, il nome nel suggerimento.
    /// </summary>
    private void CompactSdrHeader(double width)
    {
        var cols = SdrHeader.ColumnDefinitions;
        SdrFreq.Measure(Size.Infinity);
        SdrDopplerToggle.Measure(Size.Infinity);
        SdrTerraToggle.Measure(Size.Infinity);
        const double onlyLong = 98, onlyShort = 34;          // SOLO DOPPLER, oppure Δf quando lo spazio manca
        double pills = SdrTerraToggle.DesiredSize.Width + 6 + onlyLong
                     + (SdrDopplerToggle.IsVisible ? 6 + SdrDopplerToggle.DesiredSize.Width : 0);
        const double title = 26, start = 64;
        double used = title + 12 + SdrFreq.DesiredSize.Width + 12 + 106 + 6 + pills + 20 + 20 + 104 + 12 + start;
        bool compact = (width - used - 4 * 18) / 5 < SdrGroupMinWidth;
        if (compact) pills += onlyShort - onlyLong;
        SdrOnlyDopplerToggle.Width = compact ? onlyShort : onlyLong;
        SdrOnlyDopplerToggle.Content = compact ? "Δf" : "SOLO DOPPLER";
        double tight = SdrFreq.DesiredSize.Width + 6 + 106 + 6 + pills + 7 + 7 + 88 + 6 + start;
        bool narrow = compact && (width - tight - 4 * 6) / 5 < 46;          // finestra minima: Span abbreviato
        bool names = !compact || (width - tight - 4 * 6) / 5 >= SdrGroupMinWidth;
        SdrTitle.IsVisible = !compact;
        if (narrow != _spanShort)
        {
            _spanShort = narrow;
            ShowSpan();
        }
        cols[1].Width = new GridLength(compact ? 0 : 12);
        cols[3].Width = new GridLength(compact ? 6 : 12);
        cols[9].Width = cols[11].Width = new GridLength(compact ? 7 : 20);
        cols[12].Width = new GridLength(compact ? 88 : 104);
        cols[13].Width = new GridLength(compact ? 6 : 12);
        SdrGroups.ColumnSpacing = compact ? 6 : 18;
        foreach (var g in SdrGroups.Children.OfType<Grid>())
            foreach (var tb in g.Children.OfType<StackPanel>().SelectMany(s => s.Children.OfType<TextBlock>()))
                if (tb.Classes.Contains("sdrlbl")) tb.IsVisible = names;
    }

    private void InitSdr()
    {
        SdrHeader.SizeChanged += (_, e) => CompactSdrHeader(e.NewSize.Width);
        LeftColumn.SizeChanged += (_, _) => KeepWaterfall();
        _sdrUpdating = true;
        FitSpans();
        SdrGainSlider.Value = Math.Clamp(_set.SdrGain, 0, 21);
        SdrGainText.Text = _set.SdrGain.ToString(It);
        SdrVolumeSlider.Value = Math.Clamp(_set.SdrVolume, 0, 100);
        SdrContrastSlider.Maximum = SdrContrasts.Length - 1;
        SdrContrastSlider.Value = Math.Clamp(_set.SdrContrastIndex, 0, SdrContrasts.Length - 1);
        Waterfall.RangeDb = SdrContrasts[(int)SdrContrastSlider.Value];
        SdrFloorSlider.Value = Math.Clamp(_set.SdrFloorDb, -10, 20);
        Waterfall.FloorOffsetDb = SdrFloorSlider.Value;
        ShowSdrLevels();
        ShowSpan();
        ShowPpm();
        _sdrUpdating = false;
        Waterfall.Tuned += SdrTune;
        Waterfall.Wheel += SdrWheel;
        Waterfall.Panned += SdrPan;
        InitTerra();
        bool ext = _set.PassesExt && _set.SdrPanel;
        SdrToggle.IsChecked = _set.SdrPanel;
        ExtToggle.IsChecked = ext;
    }

    private void OnSdrToggle(object? sender, RoutedEventArgs e)
    {
        bool on = SdrToggle.IsChecked == true;
        // mappa −25%: la colonna sinistra si divide 3:1 fra mappa e cascata
        LeftColumn.RowDefinitions = RowDefinitions.Parse(on ? "3*,12,*" : "*,0,0");
        if (!on) ExtToggle.IsChecked = false;                // senza cascata torna la linea temporale
        ShowExt();
        SdrPanel.IsVisible = on;
        // la mappa più bassa mostra meno latitudini: la fascia del QTH resta in vista
        Dispatcher.UIThread.Post(() => Map.CenterOn(Map.CenterLon, _set.Qth.LatDeg), DispatcherPriority.Loaded);
        if (!_ready && !on) return;
        _set.SdrPanel = on;
        if (on) StartSdr();
        else StopSdr();
    }

    /// <summary>
    /// Su uno schermo basso (portatili) un quarto della colonna non basta: tolti i comandi, alla cascata restavano meno dei
    /// 40 punti sotto cui non si disegna. Lì il pannello ha un'altezza minima, a spese della mappa.
    /// </summary>
    private void KeepWaterfall()
    {
        const double shortColumn = 520, panel = 170;
        bool ext = ExtShown;
        double h = LeftColumn.Bounds.Height - (ext ? TimelineH + TimelineGap : 0);
        double min = SdrToggle.IsChecked == true && h > 0 && h < shortColumn ? Math.Min(panel, h / 2) : 0;
        if (LeftColumn.RowDefinitions[2].MinHeight != min) LeftColumn.RowDefinitions[2].MinHeight = min;
        if (SdrToggle.IsChecked != true) return;
        // EXT: lo spazio della linea temporale va tutto alla cascata; se non basta a raddoppiarla il resto lo cede la mappa
        double normal = Math.Max(min, (h - 12) / 4);
        var height = ext && h > 0 ? new GridLength(Math.Round(normal + Math.Max(TimelineH + TimelineGap, normal - SdrChrome))) : GridLength.Star;
        if (LeftColumn.RowDefinitions[2].Height != height) LeftColumn.RowDefinitions[2].Height = height;
    }

    private void OnSdrStartStop(object? sender, RoutedEventArgs e)
    {
        if (_sdr is null) StartSdr();
        else StopSdr();
    }

    private void OnSdrSpan(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_sdrUpdating) return;
        _set.SdrSpanIndex = (int)SdrSpanSlider.Value;
        ShowSpan();
        Waterfall.Clear();
        SdrFollow();
    }

    /// <summary>Scelta del modo: vale per il trasmettitore in uso; Auto la toglie.</summary>
    private void OnSdrMode(object? sender, SelectionChangedEventArgs e)
    {
        if (_sdrUpdating || _sdrModeTx is null) return;
        string tag = (SdrModeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        if (tag.Length == 0) _set.SdrModeByTx.Remove(_sdrModeTx);
        else _set.SdrModeByTx[_sdrModeTx] = tag;
        SdrFollow();
    }

    /// <summary>Il selettore mostra la scelta del trasmettitore corrente (Auto se non ce n'è).</summary>
    private void SyncSdrMode(string? txUuid)
    {
        if (txUuid == _sdrModeTx) return;
        _sdrModeTx = txUuid;
        _sdrUpdating = true;
        string tag = txUuid is not null && _set.SdrModeByTx.TryGetValue(txUuid, out var m) ? m : "";
        SdrModeBox.SelectedItem = SdrModeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == tag);
        SdrModeBox.IsEnabled = txUuid is not null;
        SdrDopplerToggle.IsChecked = txUuid is null || txUuid != TerraUuid && !_set.SdrNoDopplerTx.Contains(txUuid);
        SdrDopplerToggle.IsEnabled = txUuid is not null && txUuid != TerraUuid;
        _sdrUpdating = false;
    }

    /// <summary>Doppler della cascata, per il trasmettitore in uso: non tocca la radio.</summary>
    private void OnSdrDoppler(object? sender, RoutedEventArgs e)
    {
        if (_sdrUpdating || _sdrModeTx is null) return;
        _set.SdrNoDopplerTx.Remove(_sdrModeTx);
        if (SdrDopplerToggle.IsChecked != true) _set.SdrNoDopplerTx.Add(_sdrModeTx);
        SdrFollow();
    }

    // ---- SOLO DOPPLER: via i segnali fermi in frequenza, cascata più lenta

    private const int SlowRows = 10;                         // righe riunite: la cascata mostra circa 160 s invece di 16
    private sealed record OnlyDoppler(FixedSignalFilter Wide, FixedSignalFilter Zoom, RowAverager Slow);
    private volatile OnlyDoppler? _onlyDoppler;              // null = spento; le righe lo usano nel thread dei campioni

    private void OnSdrOnlyDoppler(object? sender, RoutedEventArgs e)
    {
        _onlyDoppler = SdrOnlyDopplerToggle.IsChecked == true ? new(new(), new(), new(SlowRows)) : null;
        Waterfall.Clear();                                   // due velocità nella stessa immagine falserebbero le pendenze
        SdrFollow();
    }

    /// <summary>Riga ritagliata verso la cascata, riunita alle altre se la cascata è rallentata.</summary>
    private void PushSdrRow(float[] row, OnlyDoppler? only, double frameHz)
    {
        if (only is not null)
        {
            if (only.Slow.Add(row, frameHz) is not { } slow) return;
            row = slow;
        }
        Waterfall.PushRow(row);
    }

    /// <summary>Gamma dei colori della cascata sopra il rumore (dB): da sinistra (piatta) a destra (contrastata).</summary>
    private static readonly double[] SdrContrasts = [60, 50, 40, 32, 25, 20, 16, 12];

    private void OnSdrContrast(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_sdrUpdating) return;
        _set.SdrContrastIndex = (int)SdrContrastSlider.Value;
        Waterfall.RangeDb = SdrContrasts[_set.SdrContrastIndex];
        ShowSdrLevels();
    }

    private void OnSdrFloor(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_sdrUpdating) return;
        _set.SdrFloorDb = (int)SdrFloorSlider.Value;
        Waterfall.FloorOffsetDb = _set.SdrFloorDb;
        ShowSdrLevels();
    }

    /// <summary>
    /// Valori sopra i cursori: AF 0…100; Gain, quanto si amplifica la scala dei colori rispetto alla gamma più
    /// larga (60 dB = ×1, 12 dB = ×5); Offset, il livello del nero in dB rispetto al rumore.
    /// </summary>
    /// <summary>Didascalia di stato (SDR fermo, nessun downlink): testo piccolo e grigio, non la frequenza.</summary>
    private void PlainCaption()
    {
        SdrCaption.FontSize = 12;
        SdrCaption.FontWeight = Avalonia.Media.FontWeight.Normal;
        SdrCaption.Foreground = Palette.Dim;
    }

    private void ShowSdrLevels()
    {
        SdrVolumeText.Text = ((int)SdrVolumeSlider.Value).ToString(It);
        SdrContrastText.Text = "×" + (SdrContrasts[0] / Waterfall.RangeDb).ToString("0.0", It);
        SdrFloorText.Text = $"{Signed(Waterfall.FloorOffsetDb, 0)} dB";
    }

    private void OnSdrFloorReset(object? sender, Avalonia.Input.TappedEventArgs e) => SdrFloorSlider.Value = 0;

    // ---- correzione del clock dell'SDR (ppm)

    private const double PpmMax = 50;

    private void OnSdrPpmStep(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string t })
            SetPpm(_set.SdrPpm + 0.1 * int.Parse(t, It));
        e.Handled = true;
    }

    private void OnSdrPpmWheel(object? sender, Avalonia.Input.PointerWheelEventArgs e)
    {
        double step = e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift) ? 1 : 0.1;
        double d = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;      // Maiusc+rotella: Avalonia la rende orizzontale
        if (d != 0) SetPpm(_set.SdrPpm + Math.Sign(d) * step);
        e.Handled = true;
    }

    private void OnSdrPpmReset(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (e.Source is Visual v && v.FindAncestorOfType<Button>(true) is not null) return;   // doppio clic sui tastini
        SetPpm(0);
    }

    private void SetPpm(double ppm)
    {
        ppm = Math.Round(Math.Clamp(ppm, -PpmMax, PpmMax), 1);
        if (ppm == _set.SdrPpm) return;
        _set.SdrPpm = ppm;
        try
        {
            if (_sdr is { } rx) rx.Source.PpmCorrection = ppm;
        }
        catch (Exception ex)
        {
            StatusText.Text = "SDR: " + ex.Message;
        }
        ShowPpm();
    }

    private void ShowPpm()
    {
        double ppm = _set.SdrPpm;
        SdrPpmText.Text = (ppm == 0 ? "0,0" : ppm.ToString("+0.0;−0.0", It)) + " ppm";
        double f = _sdr is { } rx && rx.Source.CenterHz > 0 ? rx.Source.CenterHz : 435_000_000;
        ToolTip.SetTip(SdrPpmText.Parent as Control ?? SdrPpmText,
            $"{SdrPpmText.Text} = {(ppm * 1e-6 * f).ToString("+0;−0;0", It)} Hz a {(f / 1e6).ToString("0.000", It)} MHz\n"
            + "Taratura: se un segnale di frequenza nota appare più basso, aumenta; più alto, diminuisci");
    }

    private void OnSdrVolume(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_sdrUpdating) return;
        _set.SdrVolume = (int)SdrVolumeSlider.Value;
        ShowSdrLevels();
        SdrFollow();
    }

    /// <summary>Volume percepito: legge quadratica sullo slider.</summary>
    private float SdrVolume => (float)Math.Pow(_set.SdrVolume / 100.0, 2);

    private static DemodMode ToDemod(GroundSat.Core.Cat.CatMode m) => m switch
    {
        GroundSat.Core.Cat.CatMode.Lsb => DemodMode.Lsb,
        GroundSat.Core.Cat.CatMode.Cw => DemodMode.Cw,
        GroundSat.Core.Cat.CatMode.Fm => DemodMode.Fm,
        _ => DemodMode.Usb,
    };

    private void OnSdrGain(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_sdrUpdating) return;
        if (_noise is not null)
        {
            NoiseGainByHand((int)SdrGainSlider.Value);       // guadagno della misura: quello dei satelliti resta com'era
            return;
        }
        _set.SdrGain = (int)SdrGainSlider.Value;
        SdrGainText.Text = _set.SdrGain.ToString(It);
        try { _sdr?.Source.SetGain(_set.SdrGain); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void StartSdr()
    {
        if (_sdr is not null) return;
        ISdrSource src;
        bool bias = _set.SdrBiasTee && !_noiseStarting;       // sulla IF di un transverter mai tensione
        try
        {
            if (_replay is { } file)
            {
                src = file;
                _sdrInfo = $"Riascolto · {Path.GetFileName(_replayInfo!.WavPath)}";
            }
            else if (_set.SdrSource == "Sim")
            {
                src = _sim = new SimSource(_set.SdrRate);
                _sdrInfo = $"Simulazione · {Rate(src.SampleRate)}";
            }
            else if (_set.SdrSource == "RtlSdr")
            {
                var r = new RtlSdrSource(_set.SdrRate, _set.SdrGain, bias);
                src = r;
                _sdrInfo = $"{r.Name} · {r.Tuner} · {Rate(r.SampleRate)}" + (bias ? " · bias-tee acceso" : "");
            }
            else
            {
                var mode = _set.SdrGainMode == "Sensitivity" ? AirspyGainMode.Sensitivity : AirspyGainMode.Linearity;
                var a = new AirspySource((uint)_set.SdrSampleRate, mode, _set.SdrGain, bias);
                src = a;
                _sdrInfo = $"{a.Name} · libairspy {AirspySource.LibraryVersion()} · {Rate(a.SampleRate)}"
                           + (bias ? " · bias-tee acceso" : "");
            }
        }
        catch (DllNotFoundException)
        {
            StatusText.Text = $"SDR: {(_set.SdrSource == "RtlSdr" ? "rtlsdr.dll" : "airspy.dll")} non trovata accanto a GroundSat.exe.";
            return;
        }
        catch (Exception ex)
        {
            StatusText.Text = "SDR: " + ex.Message.Replace("Airspy: ", "").Replace("RTL-SDR: ", "")
                              + (ex.Message.Contains("collegat") ? ". Controlla il cavo USB e che nessun altro programma lo usi." : "");
            return;
        }

        try
        {
            src.PpmCorrection = _set.SdrPpm;
        }
        catch { }
        if (_onlyDoppler is not null) _onlyDoppler = new(new(), new(), new(SlowRows));      // sfondo di prima: non vale più
        _sdr = new SdrReceiver(src);
        _sdr.Zoom.Row += OnZoomRow;
        _sdr.Wide.Row += OnWideRow;
        string audioErr = "";
        try
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("solo Windows per ora");
            _audio = new AudioOut(_set.SdrAudioDevice, 48000);
            _demod = new Demodulator(_sdr.ZoomRate, 48000) { Volume = 0 };
            var sink = _audio;
            _demod.Audio += m => sink.Write(m);
            _sdr.Demod = _demod;
        }
        catch (Exception ex)
        {
            _audio?.Dispose();
            _audio = null;
            _demod = null;
            audioErr = " · audio non disponibile: " + ex.Message;
        }
        _sdrNominal = double.NaN;
        Waterfall.Clear();
        SdrFollow();
        try
        {
            _sdr.Start();
        }
        catch (Exception ex)
        {
            StopSdr();
            StatusText.Text = "SDR: " + ex.Message;
            return;
        }
        _sdrTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => SdrFollow());
        _sdrTimer.Start();
        FitSpans();
        SdrStartButton.Content = "STOP";
        SdrStartButton.Classes.Add("stop");
        ShowSpan();
        ToolTip.SetTip(SdrFreq, _sdrInfo);
        ShowPpm();
        StatusText.Text = "SDR: " + _sdrInfo + (_audio is { } ao ? " · audio su " + ao.DeviceName : audioErr);
    }

    /// <summary>Nuova sorgente o velocità: subito. Un passaggio automatico in corso si salva fin qui e poi riprende.</summary>
    private void RestartSdr()
    {
        _autoDirty = true;
        if (_sdr is null) return;
        bool auto = _auto is not null;
        StopSdr();
        StartSdr();
        if (auto) _autoDone.Clear();
    }

    private void StopSdr()
    {
        StopNoise(follow: false);
        EndAuto("SDR fermo", sdrStopping: true);
        StopRecording("SDR fermo");
        _sdrTimer?.Stop();
        var rx = _sdr;
        _meter = null;
        _sdr = null;
        _sim = null;
        _sdrView = null;
        _windowShown = null;
        _segmentShown = 0;
        ShowSpan();
        rx?.Dispose();
        _demod = null;
        _audio?.Dispose();
        _audio = null;
        SdrStartButton.Content = "START";
        SdrStartButton.Classes.Remove("stop");
        if (_replay is not null) Dispatcher.UIThread.Post(() => EndReplay("fermato"));
        SdrCaption.Text = "fermo";
        ToolTip.SetTip(SdrFreq, _set.SdrTerra ? TerraTip : "SDR fermo: START per avviarlo; sorgente e preset in Impostazioni › SDR");
        PlainCaption();
    }

    private DateTime _sdrRetuned;
    /// <summary>Sintonia scelta per la vista larga in UHF (<see cref="UhfSegment"/>), e larghezza mostrata con lo Span al massimo (0 = no).</summary>
    private bool _segmentTuned;
    private double _segmentShown;

    /// <summary>
    /// Sorgente simulata con TERRA: se il satellite selezionato è in vista e trasmette lì vicino si sente lui, con il suo
    /// Doppler, come da un SDR vero (serve a provare l'identificazione).
    /// </summary>
    private double SimHeardHz(SdrTarget t) =>
        _set.SdrTerra && (TxCombo.SelectedItem as TxItem)?.Tx.DownlinkHz is double d && Math.Abs(d - t.RxHz) < 50_000
        && Selected?.Compute(Now, _set.Qth) is { AboveHorizon: true } st ? Doppler.Downlink(d, st.Look.RangeRateKmS) : t.SignalHz;

    // ---- riquadro spostato a mano, trascinando la scala delle frequenze

    /// <summary>Trasmettitore per cui il riquadro è stato spostato a mano (null = automatico) e trascinamento in corso.</summary>
    private double? _panNominal;
    private bool _panDrag;
    private double _panRx;                                   // frequenza ascoltata all'inizio: tornando indietro torna anche lei
    private long _panQuietUntil;                             // risintonia: le righe con metà campioni di prima si saltano

    private void SdrPan(double centerHz, bool done)
    {
        if (HeldWindow() is { } held)
        {
            // l'SDR non si muove: si sposta solo la vista, dentro la finestra
            if (_windowShown is null) _windowPan = held.ViewCentre(centerHz, Waterfall.SpanHz);
            SdrFollow();
            return;
        }
        if (AutoHolds() || _sdr is not { } rx || SdrTargetNow() is not { } t) return;
        double fs = rx.Source.SampleRate, shown = Waterfall.SpanHz;
        if (_set.SdrTerra)
        {
            centerHz = Math.Clamp(centerHz, ManualTuning.MinHz, ManualTuning.MaxHz);
            // esplorando non si esce dalla banda: in UHF 435–438 MHz
            if (_explore && DownlinkBand.All.FirstOrDefault(b => b.InView(t.RxHz)) is { } band)
            {
                var (low, high) = band.Extent;
                if (high - low <= shown + 1) return;         // si vede già tutta
                centerHz = Math.Clamp(centerHz, low + shown / 2, high - shown / 2);
            }
            if (!_panDrag) _panRx = t.RxHz;
            double hz = ViewPan.Carry(_panRx, centerHz, shown, fs);
            if (hz != t.RxHz)
            {
                _set.SdrTerraHz = Math.Clamp(Math.Round(hz / 10) * 10, ManualTuning.MinHz, ManualTuning.MaxHz);
                ShowTerraHz();
            }
        }
        else centerHz = ViewPan.Limit(centerHz, t.RxHz, shown, fs);
        // tutta la banda: al rilascio il riquadro diventa il centro della sorgente
        if (done && shown >= fs) centerHz = ViewPan.Center(centerHz, shown, _set.SdrTerra ? _set.SdrTerraHz : t.RxHz, fs, rx.Source.CenterHz);
        (_sdrFrame, _sdrFrameSpan, _sdrFrameNominal, _panNominal, _panDrag) = (centerHz, shown, t.NominalHz, t.NominalHz, !done);
        SdrFollow();
    }

    /// <summary>
    /// Il riquadro resta dove l'operatore l'ha messo finché non cambia trasmettitore o la frequenza ascoltata (Doppler,
    /// rotella, ampiezza più stretta) non ne uscirebbe.
    /// </summary>
    private bool PanHolds(SdrTarget? t, double shown)
    {
        if (_panNominal is null) return false;
        if (t is null || t.NominalHz != _panNominal || Math.Abs(t.RxHz - _sdrFrame) > 0.48 * shown)
        {
            _panNominal = null;
            _panDrag = false;
            _sdrFrame = double.NaN;
            return false;
        }
        _sdrFrameSpan = shown;
        return true;
    }

    /// <summary>
    /// Risintonia per coprire il riquadro spostato: a tasto rilasciato, mai due in 0,5 s (l'R2 si blocca) e mai durante una
    /// registrazione, che avrebbe un buco; intanto la parte fuori dalla banda resta scura.
    /// </summary>
    private void PanRetune(SdrReceiver rx, SdrTarget t, double shown, double fs)
    {
        _sdrNominal = t.NominalHz;
        _segmentTuned = false;                               // finito lo spostamento a mano si torna al segmento
        if (_panDrag || _rec is not null) return;
        long want = ViewPan.Center(_sdrFrame, shown, t.RxHz, fs, rx.Source.CenterHz);
        if (shown >= fs) want = (long)Math.Round(_sdrFrame);
        var now = DateTime.UtcNow;
        if (want == rx.Source.CenterHz || (now - _sdrRetuned).TotalSeconds < 0.5) return;
        rx.Source.SetCenter(want);
        _sdrRetuned = now;
        _panQuietUntil = Environment.TickCount64 + 150;
    }

    // ---- finestra fissa dell'ascolto automatico

    /// <summary>La finestra fissa mostrata intera nella cascata (Span al massimo); null = riquadro largo quanto lo Span.</summary>
    private FixedWindow? _windowShown;
    /// <summary>Vista trascinata dentro la finestra, e la frequenza per cui vale: quando cambia si torna in automatico.</summary>
    private double? _windowPan;
    private double _windowPanFor = double.NaN;

    /// <summary>
    /// La finestra su cui l'SDR sta fermo: durante i passaggi automatici, e con AUTO acceso anche nell'attesa, a meno che
    /// l'SDR non serva ad altro (TERRA, registrazione, riascolto, Identifica, FT4).
    /// </summary>
    private FixedWindow? HeldWindow() =>
        _noiseWindow is { } n ? n : _auto is { } a ? a.Turns.Fixed : _set.AutoListen && !_set.SdrTerra && AutoBusy() is null ? _autoWindow : null;

    /// <summary>Ogni 50 ms: centro dell'SDR, NCO, ritaglio, scala e didascalia.</summary>
    private void SdrFollow()
    {
        if (_sdr is not { } rx || _bandTest) return;
        var t = SdrTargetNow();
        double fs = rx.Source.SampleRate;
        double span = SpanNow();

        var held = HeldWindow();
        // nell'attesa si ascolta il satellite selezionato solo se cade nella finestra
        bool outside = held is not null && _auto is null && t is not null && !held.Hears(t.RxHz);
        if (outside) t = null;
        var window = held is not null && (span <= 0 || span >= held.WidthHz) ? held : null;
        if (window != _windowShown)
        {
            _windowShown = window;
            _sdrFrame = double.NaN;
            ShowSpan();
        }

        bool full = window is null && (span <= 0 || span >= fs);
        // esplorando la banda (scheda Candidati) il centro è quello della banda, e un clic non lo sposta
        var roam = _explore && _set.SdrTerra && held is null && _auto is null && _replay is null && t is not null
            ? DownlinkBand.All.FirstOrDefault(b => b.Holds(t.NominalHz)) : null;
        // un satellite in UHF: la vista non esce da 435–438 MHz, e da 1 MHz in su anche l'SDR si sintonizza per riempirla
        bool segment = held is null && _auto is null && _replay is null && (!_set.SdrTerra || roam is not null) && t is not null && UhfSegment.Has(t.NominalHz);
        bool wide = roam is not null || segment && (full || span >= 1e6);
        double shown = window is not null ? window.WidthHz : full ? segment ? Math.Min(fs, UhfSegment.WidthHz) : fs : span;
        bool panned = _auto is null && held is null && PanHolds(t, shown);

        try
        {
            if (held is not null && _auto is null && rx.Source.CenterHz != held.CentreHz && (DateTime.UtcNow - _sdrRetuned).TotalSeconds >= 0.5)
            {
                rx.Source.SetCenter(held.CentreHz);
                _sdrRetuned = DateTime.UtcNow;
                Waterfall.Clear();
            }
            if (held is not null) _sdrNominal = double.NaN;    // lasciata la finestra, il centro si ricalcola
            if (t is not null)
            {
                if (panned) PanRetune(rx, t, shown, fs);
                // centro fisso a un decimo della banda sotto il downlink nominale: lontano dalla riga in
                // continua, e il Doppler (±10 kHz in UHF) non porta mai il segnale fuori banda
                // (se l'RX si sposta fuori, a mano o con un clic sulla cascata, il centro segue l'RX). Mai due
                // risintonie in 0,5 s né una sullo stesso centro: airspy_set_freq a raffica blocca l'R2, che
                // poi va spento e riacceso
                static bool Inside(double rxHz, long c, double fs) => rxHz - c >= 0.02 * fs && rxHz - c <= 0.4 * fs;
                bool Fits(double rxHz, long c, bool wideTuned) => wideTuned ? Math.Abs(rxHz - c) <= 0.45 * fs : Inside(rxHz, c, fs);
                bool newSat = t.NominalHz != _sdrNominal;
                if (_auto is not null)
                {
                    AutoTune(rx);
                    _segmentTuned = false;
                }
                else if (held is null && !panned && (newSat || !Fits(t.RxHz, rx.Source.CenterHz, _segmentTuned)
                                                       || wide != _segmentTuned && _rec is null))     // una registrazione avrebbe un buco
                {
                    long want = (long)(Math.Round((t.NominalHz - 0.1 * fs) / 1000) * 1000);
                    if (!Inside(t.RxHz, want, fs)) want = (long)(Math.Round((t.RxHz - 0.1 * fs) / 1000) * 1000);
                    if (roam is not null)
                    {
                        long c = roam.Centre(t.NominalHz, fs);
                        if (Fits(t.RxHz, c, true)) want = c;
                    }
                    else if (wide) want = UhfSegment.Centre(Fits(t.RxHz, UhfSegment.Centre(t.NominalHz, fs), true) ? t.NominalHz : t.RxHz, fs);
                    var now = DateTime.UtcNow;
                    if (want != rx.Source.CenterHz && (now - _sdrRetuned).TotalSeconds >= 0.5)
                    {
                        rx.Source.SetCenter(want);
                        _sdrRetuned = now;
                        Waterfall.Clear();
                    }
                    if (want == rx.Source.CenterHz) (_sdrNominal, _segmentTuned) = (t.NominalHz, wide);
                }
                if (_sim is { } sim)
                {
                    double satHz = SimHeardHz(t);
                    sim.SetSignal("sat", satHz, 0.02);                      // il satellite, con il suo Doppler
                    // con un decoder AX.25 sull'SDR la portante porta in FM (deviazione 3 kHz) i suoi pacchetti di prova
                    // (con il BPSK 1200 la portante è modulata in fase dalle sue trame, con il CW manipolata)
                    // (non mentre AUTO ne segue un altro: il decoder è sospeso, e si sentirebbero pacchetti che nessuno decodifica)
                    var (sa, baseband) = _autoRun is null ? SimDecoderAudio() : (null, false);
                    var ft4 = _autoRun is null ? SimFt4Iq() : null;
                    sim.SetBasebandIq("sat", ft4);
                    if (baseband) sim.SetBaseband("sat", sa, 48000);
                    else sim.SetFmAudio("sat", sa, 48000, 3000);
                    sim.SetSignal("nota", satHz + 1000, sa is null && ft4 is null ? 0.004 : 0);  // una nota a 1 kHz in USB
                    sim.SetSignal("qrm", t.NominalHz + 12_000, 0.005);           // un disturbo terrestre fisso
                    foreach (var r in _autoRuns.Take(6))                         // gli altri passaggi dell'ascolto automatico
                        sim.SetSignal("sat" + r.Sat.NoradId, SatTarget(r.Sat, r.Tx, auto: true)?.RxHz ?? 0, r == _autoRun ? 0 : 0.01);
                    sim.SetSignal("beacon", rx.Source.CenterHz - 0.25 * fs, 0.05);
                }
            }
            else if (rx.Source.CenterHz == 0)
                rx.Source.SetCenter(145_900_000);                                // nessun downlink: banda satelliti 2 m
        }
        catch (Exception ex)
        {
            StopSdr();
            StatusText.Text = "SDR: " + ex.Message;
            return;
        }

        long center = rx.Source.CenterHz;
        bool zoom = window is null && !full && span <= ZoomMaxSpan && (t is not null || held is not null);
        // vista larga: dal satellite scelto in su, sempre lì. Stretta: sul satellite ascoltato o, nell'attesa, sul prossimo
        // passaggio, così quando comincia è già al suo posto
        bool fromStart = held is not null && span > ZoomMaxSpan;
        double about = held is null ? double.NaN : fromStart ? held.StartHz
            : t?.NominalHz ?? _autoQueue.FirstOrDefault(p => !AutoSkipped(p))?.Tx.DownlinkHz ?? held.CentreHz;
        if (window is not null || held is null || about != _windowPanFor) (_windowPan, _windowPanFor) = (null, about);
        double frame = window is not null ? window.MiddleHz
            : held is not null ? held.ViewCentre(_windowPan ?? (fromStart ? held.ViewFromStart(shown) : t is null ? about : Frame(t, shown)), shown) : panned ? _sdrFrame : full || t is null ? center : Frame(t, shown);
        double fit = 0;
        if (segment && !panned && !zoom && UhfSegment.Has(t!.RxHz))
        {
            (frame, shown) = UhfSegment.View(frame, full ? 0 : shown, t.NominalHz, center, fs);
            if (full) fit = shown;
        }
        if (fit != _segmentShown)
        {
            _segmentShown = fit;
            ShowSpan();
        }
        if (zoom) rx.ZoomOffsetHz = frame - center;
        // risoluzione: circa 1024 righe FFT sull'ampiezza mostrata (almeno una per pixel). Zoom fino a
        // 8192 punti (5,9 Hz, finestra 170 ms sovrapposta); spettro largo fino a 65536 solo quando si vede
        rx.Zoom.RequestSize(zoom ? SpectrumAnalyzer.SizeFor(rx.ZoomRate, shown, 1024, 2048, 8192) : 2048);
        // (con SOLO DOPPLER la risoluzione è sempre la più fine: i segnali fissi si riconoscono riga per riga)
        rx.Wide.RequestSize(_onlyDoppler is not null && !zoom ? 65536 : zoom || full && shown >= fs ? 8192 : SpectrumAnalyzer.SizeFor(fs, shown, 1024, 8192, 65536, up: true));
        if (t is not null && _dec is CwDecoder cw)
        {
            _sdrModeCw = ToDemod(t.Mode);
            cw.SetIqMode(_sdrModeCw);                               // la nota si cerca dove la si ascolta
        }
        if (t is not null && _dec is Ft4Decoder ft) ft.SetIqMode(ToDemod(t.Mode));
        if (_demod is { } dm)
        {
            // il demodulatore segue la sintonia (downlink corretto per il Doppler), non il riquadro
            if (t is not null)
            {
                rx.DemodOffsetHz = t.RxHz - center;
                dm.SetMode(ToDemod(t.Mode));
            }
            dm.Volume = t is null ? 0 : SdrVolume;
        }
        MeterSync(rx, t);
        _sdrView = new SdrView(frame, center, shown, zoom);

        Waterfall.SpanHz = shown;
        Waterfall.MoveTo(frame);                                // le righe già disegnate restano sulla loro frequenza
        (Waterfall.FlatCenterHz, Waterfall.FlatHz) = (center, ViewPan.Flat * fs);
        Waterfall.RelativeScale = false;
        // finestra intera: un triangolo verde per ogni satellite in ascolto (in Candidati ci pensa la sua scheda)
        if (!_multi) Waterfall.SetInView(held is null ? [] : _autoRuns.Select(r => r.Channel).OfType<PassChannel>().Select(c => center + c.OffsetHz).ToList());
        if (t is not null)
        {
            double dop = t.RxHz - t.NominalHz;
            ToolTip.SetTip(SdrFreq, (_set.SdrTerra ? TerraTip : $"Frequenza del cursore (RX), {Signed(dop / 1000, 3)} kHz dalla nominale"
                                       + (t.InView ? "" : " · sotto l'orizzonte") + "\nRotella: 10 Hz (FM 1 kHz), Maiusc ×10, Ctrl ×100; doppio clic: torna alla nominale")
                                       + (rx.DroppedSamples > 0 ? $" · campioni persi {rx.DroppedSamples:N0}" : "")
                                       + "\n" + t.Label + "\nModo " + t.ModeText + " · " + t.ModeWhy + "\n" + _sdrInfo);
            string auto = $"Auto ({t.AutoMode})";
            if (SdrModeAuto.Content as string != auto)
            {
                SdrModeAuto.Content = auto;
                if (SdrModeBox.SelectedItem == SdrModeAuto)      // la casella chiusa rilegge il testo solo a una nuova scelta
                {
                    _sdrUpdating = true;
                    SdrModeBox.SelectedItem = null;
                    SdrModeBox.SelectedItem = SdrModeAuto;
                    _sdrUpdating = false;
                }
            }
            Waterfall.BandLowHz = t.BandLowHz;
            Waterfall.BandHighHz = t.BandHighHz;
            // una sola frequenza (beacon, FM, telemetria), non un transponder: il triangolo resta sulla nominale
            Waterfall.NominalHz = _set.SdrTerra || !double.IsNaN(t.BandLowHz) ? double.NaN : t.NominalHz;
            Waterfall.MarkerHz = t.RxHz;
            Waterfall.MarkerWidthHz = t.PassbandHz;
            Waterfall.MarkerShiftHz = t.PassbandShiftHz;
            SdrCaption.Text = (t.RxHz / 1000).ToString("#,0.00", It) + " kHz";
            SdrCaption.FontSize = 13;
            SdrCaption.FontWeight = Avalonia.Media.FontWeight.SemiBold;
            SdrCaption.Foreground = t.InView ? Palette.Green : Palette.Text;
        }
        else
        {
            Waterfall.NominalHz = Waterfall.MarkerHz = Waterfall.BandLowHz = Waterfall.BandHighHz = double.NaN;
            SdrCaption.Text = outside ? _noiseWindow is not null ? "Noise Meter" : "finestra Auto" : "nessun downlink";
            ToolTip.SetTip(SdrFreq, outside && _noiseWindow is not null
                ? "L'SDR è fermo sulla IF della scheda Misure. Per ascoltare altro spegni MISURA"
                : outside
                ? $"L'SDR è fermo sulla FINESTRA della scheda Auto, a {held!.CentreHz / 1e6:0.000} MHz: il satellite selezionato ne è fuori. Per ascoltarlo spegni AUTO"
                : "Scegli un satellite e un trasmettitore, o accendi TERRA");
            PlainCaption();
        }
        MultiAxis();
    }

    /// <summary>
    /// Centro del riquadro: il downlink nominale se il Doppler ci sta comodo, altrimenti un punto che
    /// lascia il cursore al 30% dal centro, dal lato da cui la deriva lo porterà ad attraversare la
    /// finestra. Si ricalcola solo al cambio di trasmettitore o di ampiezza, o col cursore oltre il 40%.
    /// </summary>
    private double Frame(SdrTarget t, double shown)
    {
        if (!double.IsNaN(_sdrLastRx) && Math.Abs(t.RxHz - _sdrLastRx) > 0.5)
            _sdrDrift = t.RxHz > _sdrLastRx ? 1 : -1;
        _sdrLastRx = t.RxHz;

        bool stale = double.IsNaN(_sdrFrame) || shown != _sdrFrameSpan || t.NominalHz != _sdrFrameNominal;
        if (!stale && Math.Abs(t.RxHz - _sdrFrame) <= 0.4 * shown) return _sdrFrame;

        double step = Math.Max(100, shown / 20);
        double f = stale && Math.Abs(t.RxHz - t.NominalHz) <= 0.35 * shown
            ? t.NominalHz
            : Math.Round((t.RxHz + _sdrDrift * 0.3 * shown) / step) * step;
        _sdrFrame = f;
        _sdrFrameSpan = shown;
        _sdrFrameNominal = t.NominalHz;
        return f;
    }

    // ---- nel thread dei campioni: ritaglio della riga secondo l'ampiezza scelta

    private void OnZoomRow(float[] row)
    {
        if (_sdrView is not { UseZoom: true } v || _sdr is not { } rx || Environment.TickCount64 < _panQuietUntil) return;
        int n = row.Length;
        int keep = Math.Clamp((int)Math.Round(v.SpanHz / rx.ZoomRate * n), 16, n);
        var only = _onlyDoppler;
        if (only is not null) row = only.Zoom.Process(row, v.FrameHz, rx.ZoomRate / n);
        PushSdrRow(row.AsSpan(n / 2 - keep / 2, keep).ToArray(), only, v.FrameHz);
    }

    private void OnWideRow(float[] row)
    {
        if (_sdrView is not { UseZoom: false } v || _sdr is not { } rx || Environment.TickCount64 < _panQuietUntil) return;
        double fs = rx.Source.SampleRate;
        int n = row.Length;
        var only = _onlyDoppler;
        if (only is not null) row = only.Wide.Process(row, v.CenterHz, fs / n);
        if (v.SpanHz >= fs && v.FrameHz == v.CenterHz) { PushSdrRow(row, only, v.FrameHz); return; }
        double binHz = fs / n;
        int keep = Math.Max(16, (int)Math.Round(v.SpanHz / binHz));
        int first = (int)Math.Round(n / 2 + (v.FrameHz - v.CenterHz) / binHz) - keep / 2;
        var outRow = new float[keep];
        for (int i = 0; i < keep; i++)
        {
            int j = first + i;
            outRow[i] = j >= 0 && j < n ? row[j] : float.NaN;  // oltre il bordo della banda
        }
        PushSdrRow(outRow, only, v.FrameHz);
    }

    private static string Rate(double sps) =>
        sps >= 1e6 ? (sps / 1e6).ToString("0.###", It) + " MS/s" : (sps / 1e3).ToString("0.#", It) + " kS/s";

    private static string SpanLabel(double span, double fs)
    {
        double s = span <= 0 ? fs : span;
        return s >= 1e6 ? (s / 1e6).ToString("0.##", It) + " MHz" : (s / 1e3).ToString("0", It) + " kHz";
    }
}
