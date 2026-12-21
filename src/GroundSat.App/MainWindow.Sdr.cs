// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GroundSat.Core.Sdr;

// AudioOut è solo Windows: si crea dopo il controllo OperatingSystem.IsWindows(), altrove resta null
#pragma warning disable CA1416

namespace GroundSat.App;

/// <summary>
/// Cosa deve ascoltare l'SDR in questo istante: <paramref name="RxHz"/> è il downlink già corretto per
/// il Doppler (frequenza a terra), <paramref name="NominalHz"/> quella del trasmettitore a bordo;
/// <paramref name="PassbandShiftHz"/> è il centro della banda passante rispetto a RxHz (USB +1500, LSB −1500).
/// </summary>
/// <paramref name="TxUuid"/> identifica il trasmettitore (per il modo scelto a mano), <paramref name="ModeText"/> è
/// il modo con la sua banda e da dove viene, per la didascalia.
public sealed record SdrTarget(string Label, double NominalHz, double RxHz, double PassbandHz, double PassbandShiftHz, bool InView,
                               string TxUuid = "", string ModeText = "", string AutoMode = "", string ModeWhy = "",
                               GroundSat.Core.Cat.CatMode Mode = GroundSat.Core.Cat.CatMode.Usb,
                               double BandLowHz = double.NaN, double BandHighHz = double.NaN);

/// <summary>
/// Cascata SDR sotto la mappa: una sola, con l'ampiezza scelta dallo slider. Fino a 40 kHz usa lo zoom
/// (48 kS/s, ~23 Hz per riga); oltre, un ritaglio dello spettro largo; all'ultimo scatto tutta la banda.
/// Come in SkyRoof il riquadro di frequenze sta fermo (centrato sul downlink nominale) e il Doppler muove
/// il cursore del downlink; se il cursore arriva vicino al bordo il riquadro salta una volta, lasciandolo
/// dal lato da cui la deriva lo farà riattraversare. Un clic sintonizza come la manopola della radio.
/// </summary>
public partial class MainWindow
{
    /// <summary>Ampiezze dello slider (Hz); 0 = tutta la banda della sorgente.</summary>
    private static readonly double[] SdrSpans = [3e3, 6e3, 12e3, 24e3, 40e3, 100e3, 250e3, 500e3, 1e6, 0];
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
    private string? _sdrModeTx;     // trasmettitore a cui si riferisce la scelta mostrata nel selettore

    /// <summary>Spazio minimo per la frequenza del cursore prima di nascondere le etichette.</summary>
    private const double SdrCaptionMinWidth = 112;

    // colonne della riga dei comandi: spazi etichetta-comando e cursori (vedi MainWindow.axaml)
    private static readonly int[] SdrLabelGaps = [5, 11, 17, 23, 29, 35, 41];
    private static readonly (int Gap, int Col, double Width)[] SdrValueCols = [(25, 26, 26), (31, 32, 38), (37, 38, 38)];
    private static readonly (int Col, double Full, double Narrow)[] SdrSliderCols =
        [(12, 72, 52), (18, 56, 40), (24, 56, 40), (30, 56, 40), (36, 56, 40), (42, 104, 88)];

    /// <summary>
    /// Etichette scritte se tutto ci sta lasciando almeno <see cref="SdrCaptionMinWidth"/> alla frequenza;
    /// altrimenti diventano suggerimenti, e se non basta ancora si accorciano cursori e casella ppm. Le larghezze
    /// si misurano (colonne fisse e larghezza naturale di etichette e tasti), niente soglie a mano.
    /// </summary>
    private void CompactSdrHeader(double width)
    {
        var cols = SdrHeader.ColumnDefinitions;
        double fixedFull = 0, auto = 0, labels = 0, gaps = 0;
        for (int i = 0; i < cols.Count; i++)
        {
            if (i == 2) continue;                                   // la frequenza (colonna *)
            var full = SdrSliderCols.FirstOrDefault(s => s.Col == i);
            if (full.Col == i) fixedFull += full.Full;
            else if (SdrLabelGaps.Contains(i)) gaps += 6;
            else if (SdrValueCols.FirstOrDefault(v => v.Col == i) is { Col: > 0 } v) fixedFull += v.Width;
            else if (SdrValueCols.Any(v => v.Gap == i)) fixedFull += 6;
            else if (cols[i].Width.IsAbsolute) fixedFull += cols[i].Width.Value;
        }
        foreach (var c in SdrHeader.Children)
        {
            int col = Grid.GetColumn(c);
            if (col == 2 || !cols[col].Width.IsAuto) continue;
            if (c is TextBlock { Classes: var cl } tb && cl.Contains("sdrlbl"))
            {
                // un'etichetta nascosta misura zero: vale la larghezza misurata quando era visibile
                if (tb.IsVisible) { tb.Measure(Size.Infinity); _sdrLabelW[tb] = tb.DesiredSize.Width; }
                labels += _sdrLabelW.GetValueOrDefault(tb, 40);
            }
            else
            {
                c.Measure(Size.Infinity);
                auto += c.DesiredSize.Width;
            }
        }
        // quattro gradi: tutto; senza etichette; cursori corti; senza i valori di AF, Contrasto e Floor
        double bare = fixedFull + auto + SdrCaptionMinWidth;
        double shorter = SdrSliderCols.Sum(s => s.Full - s.Narrow);
        bool compact = width < bare + labels + gaps, narrow = width < bare, tiny = width < bare - shorter;
        foreach (var c in SdrHeader.Children)
            if (c is TextBlock { Classes: var cl } tb && cl.Contains("sdrlbl")) tb.IsVisible = !compact;
        // spazi fra etichetta e comando: inutili con le etichette nascoste
        foreach (int i in SdrLabelGaps) cols[i].Width = new GridLength(compact ? 0 : 6);
        foreach (var (col, f, n) in SdrSliderCols) cols[col].Width = new GridLength(narrow ? n : f);
        // i valori restano comunque nei suggerimenti dei cursori
        foreach (var (gap, val, w) in SdrValueCols)
        {
            cols[gap].Width = new GridLength(tiny ? 0 : 6);
            cols[val].Width = new GridLength(tiny ? 0 : w);
        }
    }

    private readonly Dictionary<TextBlock, double> _sdrLabelW = [];

    private void InitSdr()
    {
        SdrHeader.SizeChanged += (_, e) => CompactSdrHeader(e.NewSize.Width);
        foreach (var (ctl, tip) in new (Control, string)[]
                 {
                     (SdrModeBox, "Modo"), (SdrSpanSlider, "Span: larghezza della cascata"), (SdrGainSlider, "RF: guadagno della sorgente"),
                     (SdrVolumeSlider, "AF: volume dell'audio demodulato"), (SdrContrastSlider, "Contrasto della cascata"),
                     (SdrFloorSlider, "Floor: livello del nero della cascata"),
                 })
            if (ToolTip.GetTip(ctl) is null) ToolTip.SetTip(ctl, tip);
        _sdrUpdating = true;
        SdrSpanSlider.Maximum = SdrSpans.Length - 1;
        SdrSpanSlider.Value = Math.Clamp(_set.SdrSpanIndex, 0, SdrSpans.Length - 1);
        SdrGainSlider.Value = Math.Clamp(_set.SdrGain, 0, 21);
        SdrGainText.Text = _set.SdrGain.ToString(It);
        SdrVolumeSlider.Value = Math.Clamp(_set.SdrVolume, 0, 100);
        SdrContrastSlider.Maximum = SdrContrasts.Length - 1;
        SdrContrastSlider.Value = Math.Clamp(_set.SdrContrastIndex, 0, SdrContrasts.Length - 1);
        Waterfall.RangeDb = SdrContrasts[(int)SdrContrastSlider.Value];
        SdrFloorSlider.Value = Math.Clamp(_set.SdrFloorDb, -10, 20);
        Waterfall.FloorOffsetDb = SdrFloorSlider.Value;
        ToolTip.SetTip(SdrFloorSlider, FloorTip());
        ShowSdrLevels();
        SdrSpanText.Text = SpanLabel(SdrSpans[(int)SdrSpanSlider.Value], _set.SdrSampleRate);
        ShowPpm();
        _sdrUpdating = false;
        Waterfall.Tuned += hz => ExternalTune((long)Math.Round(hz / 10) * 10);
        SdrToggle.IsChecked = _set.SdrPanel;
    }

    private void OnSdrToggle(object? sender, RoutedEventArgs e)
    {
        bool on = SdrToggle.IsChecked == true;
        // mappa −25%: la colonna sinistra si divide 3:1 fra mappa e cascata
        LeftColumn.RowDefinitions = RowDefinitions.Parse(on ? "3*,12,*" : "*,0,0");
        SdrPanel.IsVisible = on;
        // la mappa più bassa mostra meno latitudini: la fascia del QTH resta in vista
        Dispatcher.UIThread.Post(() => Map.CenterOn(Map.CenterLon, _set.Qth.LatDeg), DispatcherPriority.Loaded);
        if (!_ready && !on) return;
        _set.SdrPanel = on;
        if (on) StartSdr();
        else StopSdr();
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
        SdrSpanText.Text = SpanLabel(SdrSpans[_set.SdrSpanIndex], _sdr?.Source.SampleRate ?? _set.SdrSampleRate);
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
        SdrDopplerToggle.IsChecked = txUuid is null || !_set.SdrNoDopplerTx.Contains(txUuid);
        SdrDopplerToggle.IsEnabled = txUuid is not null;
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

    /// <summary>Gamma dei colori della cascata sopra il rumore (dB): da sinistra (piatta) a destra (contrastata).</summary>
    private static readonly double[] SdrContrasts = [60, 50, 40, 32, 25, 20, 16, 12];

    private void OnSdrContrast(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_sdrUpdating) return;
        _set.SdrContrastIndex = (int)SdrContrastSlider.Value;
        Waterfall.RangeDb = SdrContrasts[_set.SdrContrastIndex];
        ToolTip.SetTip(SdrContrastSlider, $"{Waterfall.RangeDb:0} dB dal rumore al colore pieno");
        ShowSdrLevels();
    }

    private void OnSdrFloor(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_sdrUpdating) return;
        _set.SdrFloorDb = (int)SdrFloorSlider.Value;
        Waterfall.FloorOffsetDb = _set.SdrFloorDb;
        ToolTip.SetTip(SdrFloorSlider, FloorTip());
        ShowSdrLevels();
    }

    /// <summary>
    /// Valori accanto ai cursori: AF 0…100, Contrasto in dB di gamma dei colori (meno dB = più contrasto),
    /// Floor in dB rispetto al rumore.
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
        SdrContrastText.Text = $"{Waterfall.RangeDb:0} dB";
        SdrFloorText.Text = $"{Signed(Waterfall.FloorOffsetDb, 0)} dB";
    }

    private void OnSdrFloorReset(object? sender, Avalonia.Input.TappedEventArgs e) => SdrFloorSlider.Value = 0;

    private string FloorTip() =>
        $"Fondo della cascata: nero {Signed(Waterfall.FloorOffsetDb, 0)} dB rispetto al rumore (a destra più scuro; doppio clic: zero)";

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
        _set.SdrGain = (int)SdrGainSlider.Value;
        SdrGainText.Text = _set.SdrGain.ToString(It);
        try { _sdr?.Source.SetGain(_set.SdrGain); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void StartSdr()
    {
        if (_sdr is not null) return;
        ISdrSource src;
        try
        {
            if (_set.SdrSource == "Sim")
            {
                src = _sim = new SimSource(_set.SdrSampleRate);
                _sdrInfo = $"Simulazione · {Rate(src.SampleRate)}";
            }
            else
            {
                var mode = _set.SdrGainMode == "Sensitivity" ? AirspyGainMode.Sensitivity : AirspyGainMode.Linearity;
                var a = new AirspySource((uint)_set.SdrSampleRate, mode, _set.SdrGain, _set.SdrBiasTee);
                src = a;
                _sdrInfo = $"{a.Name} · libairspy {AirspySource.LibraryVersion()} · {Rate(a.SampleRate)}"
                           + (_set.SdrBiasTee ? " · bias-tee acceso" : "");
            }
        }
        catch (DllNotFoundException)
        {
            StatusText.Text = "SDR: airspy.dll non trovata accanto a GroundSat.exe.";
            return;
        }
        catch (Exception ex)
        {
            StatusText.Text = "SDR: " + ex.Message.Replace("Airspy: ", "")
                              + (ex.Message.Contains("collegato") ? ". Controlla il cavo USB e che nessun altro programma lo usi." : "");
            return;
        }

        try
        {
            src.PpmCorrection = _set.SdrPpm;
        }
        catch { }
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
        SdrStartButton.Content = "STOP";
        SdrStartButton.Classes.Add("stop");
        SdrSpanText.Text = SpanLabel(SdrSpans[_set.SdrSpanIndex], src.SampleRate);
        ToolTip.SetTip(SdrCaption, _sdrInfo);
        ShowPpm();
        StatusText.Text = "SDR: " + _sdrInfo + (_audio is { } ao ? " · audio su " + ao.DeviceName : audioErr);
    }

    private void StopSdr()
    {
        _sdrTimer?.Stop();
        var rx = _sdr;
        _sdr = null;
        _sim = null;
        _sdrView = null;
        rx?.Dispose();
        _demod = null;
        _audio?.Dispose();
        _audio = null;
        SdrStartButton.Content = "START";
        SdrStartButton.Classes.Remove("stop");
        SdrCaption.Text = "fermo · Impostazioni › SDR per sorgente e preset";
        PlainCaption();
    }

    private DateTime _sdrRetuned;

    /// <summary>Ogni 50 ms: centro dell'SDR, NCO, ritaglio, scala e didascalia.</summary>
    private void SdrFollow()
    {
        if (_sdr is not { } rx) return;
        var t = SdrTargetNow();
        double fs = rx.Source.SampleRate;
        double span = SdrSpans[Math.Clamp(_set.SdrSpanIndex, 0, SdrSpans.Length - 1)];

        try
        {
            if (t is not null)
            {
                // centro fisso a un decimo della banda sotto il downlink nominale: lontano dalla riga in
                // continua, e il Doppler (±10 kHz in UHF) non porta mai il segnale fuori banda
                // (se l'RX si sposta fuori, a mano o con un clic sulla cascata, il centro segue l'RX). Mai due
                // risintonie in 0,5 s né una sullo stesso centro: airspy_set_freq a raffica blocca l'R2, che
                // poi va spento e riacceso
                static bool Inside(double rxHz, long c, double fs) => rxHz - c >= 0.02 * fs && rxHz - c <= 0.4 * fs;
                bool newSat = t.NominalHz != _sdrNominal;
                if (newSat || !Inside(t.RxHz, rx.Source.CenterHz, fs))
                {
                    long want = (long)(Math.Round((t.NominalHz - 0.1 * fs) / 1000) * 1000);
                    if (!Inside(t.RxHz, want, fs)) want = (long)(Math.Round((t.RxHz - 0.1 * fs) / 1000) * 1000);
                    var now = DateTime.UtcNow;
                    if (want != rx.Source.CenterHz && (now - _sdrRetuned).TotalSeconds >= 0.5)
                    {
                        rx.Source.SetCenter(want);
                        _sdrRetuned = now;
                        Waterfall.Clear();
                    }
                    if (want == rx.Source.CenterHz) _sdrNominal = t.NominalHz;
                }
                if (_sim is { } sim)
                {
                    sim.SetSignal("sat", t.RxHz, 0.02);                          // il satellite, con il suo Doppler
                    // con un decoder AX.25 sull'SDR la portante porta in FM (deviazione 3 kHz) i suoi pacchetti di prova
                    // (con il BPSK 1200 la portante è modulata in fase dalle sue trame, con il CW manipolata)
                    var (sa, baseband) = SimDecoderAudio();
                    if (baseband) sim.SetBaseband("sat", sa, 48000);
                    else sim.SetFmAudio("sat", sa, 48000, 3000);
                    sim.SetSignal("nota", t.RxHz + 1000, sa is null ? 0.004 : 0);  // una nota a 1 kHz in USB
                    sim.SetSignal("qrm", t.NominalHz + 12_000, 0.005);           // un disturbo terrestre fisso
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
        bool full = span <= 0 || span >= fs;
        bool zoom = !full && span <= ZoomMaxSpan && t is not null;
        double shown = full ? fs : span;
        double frame = full || t is null ? center : Frame(t, shown);
        if (zoom) rx.ZoomOffsetHz = frame - center;
        // risoluzione: circa 1024 righe FFT sull'ampiezza mostrata (almeno una per pixel). Zoom fino a
        // 8192 punti (5,9 Hz, finestra 170 ms sovrapposta); spettro largo fino a 65536 solo quando si vede
        rx.Zoom.RequestSize(zoom ? SpectrumAnalyzer.SizeFor(rx.ZoomRate, shown, 1024, 2048, 8192) : 2048);
        rx.Wide.RequestSize(zoom || full ? 8192 : SpectrumAnalyzer.SizeFor(fs, shown, 1024, 8192, 65536, up: true));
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
        _sdrView = new SdrView(frame, center, shown, zoom);

        Waterfall.CenterHz = frame;
        Waterfall.SpanHz = shown;
        Waterfall.RelativeScale = false;
        if (t is not null)
        {
            double dop = t.RxHz - t.NominalHz;
            ToolTip.SetTip(SdrCaption, $"Frequenza del cursore (RX), Doppler {Signed(dop / 1000, 3)} kHz"
                                       + (t.InView ? "" : " · sotto l'orizzonte")
                                       + (rx.DroppedSamples > 0 ? $" · campioni persi {rx.DroppedSamples:N0}" : "")
                                       + "\n" + t.Label + "\nModo " + t.ModeText + " · " + t.ModeWhy + "\n" + _sdrInfo);
            string auto = $"Auto ({t.AutoMode})";
            if (SdrModeAuto.Content as string != auto) SdrModeAuto.Content = auto;
            Waterfall.BandLowHz = t.BandLowHz;
            Waterfall.BandHighHz = t.BandHighHz;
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
            Waterfall.MarkerHz = Waterfall.BandLowHz = Waterfall.BandHighHz = double.NaN;
            SdrCaption.Text = "nessun downlink: scegli un satellite e un trasmettitore";
            PlainCaption();
        }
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
        if (!stale) Waterfall.Clear();          // salto del riquadro: le righe vecchie non sono più allineate
        _sdrFrame = f;
        _sdrFrameSpan = shown;
        _sdrFrameNominal = t.NominalHz;
        return f;
    }

    // ---- nel thread dei campioni: ritaglio della riga secondo l'ampiezza scelta

    private void OnZoomRow(float[] row)
    {
        if (_sdrView is not { UseZoom: true } v || _sdr is not { } rx) return;
        int n = row.Length;
        int keep = Math.Clamp((int)Math.Round(v.SpanHz / rx.ZoomRate * n), 16, n);
        Waterfall.PushRow(row.AsSpan(n / 2 - keep / 2, keep).ToArray());
    }

    private void OnWideRow(float[] row)
    {
        if (_sdrView is not { UseZoom: false } v || _sdr is not { } rx) return;
        double fs = rx.Source.SampleRate;
        if (v.SpanHz >= fs) { Waterfall.PushRow(row); return; }
        int n = row.Length;
        double binHz = fs / n;
        int keep = Math.Max(16, (int)Math.Round(v.SpanHz / binHz));
        int first = (int)Math.Round(n / 2 + (v.FrameHz - v.CenterHz) / binHz) - keep / 2;
        var outRow = new float[keep];
        float floor = row.Min();
        for (int i = 0; i < keep; i++)
        {
            int j = first + i;
            outRow[i] = j >= 0 && j < n ? row[j] : floor;      // oltre il bordo della banda: rumore minimo
        }
        Waterfall.PushRow(outRow);
    }

    private static string Rate(double sps) =>
        sps >= 1e6 ? (sps / 1e6).ToString("0.###", It) + " MS/s" : (sps / 1e3).ToString("0.#", It) + " kS/s";

    private static string SpanLabel(double span, double fs)
    {
        double s = span <= 0 ? fs : span;
        return s >= 1e6 ? (s / 1e6).ToString("0.##", It) + " MHz" : (s / 1e3).ToString("0", It) + " kHz";
    }
}
