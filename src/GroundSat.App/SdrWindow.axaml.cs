// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using GroundSat.Core.Sdr;

namespace GroundSat.App;

/// <summary>
/// Cosa deve ascoltare l'SDR in questo istante: <paramref name="RxHz"/> è il downlink già corretto per
/// il Doppler (frequenza a terra), <paramref name="NominalHz"/> quella del trasmettitore a bordo.
/// </summary>
/// <paramref name="PassbandShiftHz"/>: centro della banda passante rispetto a RxHz (USB +1500, LSB −1500).
public sealed record SdrTarget(string Label, double NominalHz, double RxHz, double PassbandHz, double PassbandShiftHz, bool InView);

/// <summary>
/// Finestra SDR: la banda intorno al downlink del trasmettitore scelto e lo zoom con il Doppler corretto
/// nel DSP (il centro dell'SDR resta fermo, si sposta l'oscillatore numerico). Il Doppler è ricalcolato
/// ogni 50 ms, così il segnale nello zoom non fa scalini. Un clic su uno dei due sintonizza come la
/// manopola della radio.
/// </summary>
public partial class SdrWindow : Window
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8796a5"));
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#ff1744"));

    private readonly AppSettings _set;
    private readonly Func<SdrTarget?> _target;
    private readonly Action<double> _tune;
    private readonly DispatcherTimer _timer;
    private SdrReceiver? _rx;
    private SimSource? _sim;
    private string _info = "";
    private double _nominal = double.NaN;
    private int _statusTick;
    private bool _ready;

    public SdrWindow() : this(new AppSettings(), () => null, _ => { }) { }   // solo per il designer

    public SdrWindow(AppSettings set, Func<SdrTarget?> target, Action<double> tune)
    {
        _set = set;
        _target = target;
        _tune = tune;
        InitializeComponent();
        Width = set.SdrWindowWidth;
        Height = set.SdrWindowHeight;
        Select(SourceBox, set.SdrSource);
        Select(RateBox, set.SdrSampleRate.ToString(CultureInfo.InvariantCulture));
        Select(GainModeBox, set.SdrGainMode);
        GainSlider.Value = set.SdrGain;
        GainValue.Text = set.SdrGain.ToString(It);
        BiasBox.IsChecked = set.SdrBiasTee;
        WideView.Tuned += hz => _tune(hz);
        ZoomView.Tuned += hz => _tune(hz);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => Follow());
        _timer.Start();
        ShowSourceControls();
        StatusText.Text = "Premi START. Senza hardware si può provare con «Simulazione».";
        _ready = true;
        Follow();
    }

    private static void Select(ComboBox box, string tag)
    {
        foreach (var o in box.Items)
            if (o is ComboBoxItem i && (string?)i.Tag == tag) { box.SelectedItem = i; return; }
        box.SelectedIndex = 0;
    }

    private static string TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    private void ShowSourceControls()
    {
        bool airspy = TagOf(SourceBox) == "Airspy";
        GainModeBox.IsEnabled = GainSlider.IsEnabled = BiasBox.IsEnabled = airspy;
        bool idle = _rx is null;
        SourceBox.IsEnabled = RateBox.IsEnabled = idle;
    }

    private void OnSourceChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _set.SdrSource = TagOf(SourceBox);
        ShowSourceControls();
    }

    private void OnGainModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _set.SdrGainMode = TagOf(GainModeBox);
        if (_rx?.Source is AirspySource a) Try(() => a.SetGainMode(GainModeOf(_set)));
    }

    private void OnGainChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_ready) return;
        _set.SdrGain = (int)GainSlider.Value;
        GainValue.Text = _set.SdrGain.ToString(It);
        _rx?.Source.SetGain(_set.SdrGain);
    }

    private void OnBiasChanged(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _set.SdrBiasTee = BiasBox.IsChecked == true;
        if (_rx?.Source is AirspySource a) Try(() => a.SetBiasTee(_set.SdrBiasTee));
    }

    private static AirspyGainMode GainModeOf(AppSettings s) =>
        s.SdrGainMode == "Sensitivity" ? AirspyGainMode.Sensitivity : AirspyGainMode.Linearity;

    private void OnStartStop(object? sender, RoutedEventArgs e)
    {
        if (_rx is null) Start();
        else Stop("Fermo.");
    }

    private void Start()
    {
        _set.SdrSampleRate = int.Parse(TagOf(RateBox), CultureInfo.InvariantCulture);
        ISdrSource src;
        try
        {
            if (TagOf(SourceBox) == "Sim")
            {
                src = _sim = new SimSource(_set.SdrSampleRate);
                _info = $"Simulazione · {Rate(src.SampleRate)}";
            }
            else
            {
                var a = new AirspySource((uint)_set.SdrSampleRate, GainModeOf(_set), _set.SdrGain, _set.SdrBiasTee);
                src = a;
                _info = $"{a.Name} · libairspy {AirspySource.LibraryVersion()} · {Rate(a.SampleRate)}";
            }
        }
        catch (DllNotFoundException)
        {
            ShowError("airspy.dll non trovata accanto a GroundSat.exe.");
            return;
        }
        catch (ArgumentException ex)
        {
            ShowError(ex.Message + " (scegli un'altra velocità)");
            return;
        }
        catch (Exception ex)
        {
            ShowError(ex.Message + (ex.Message.Contains("collegato") ? ". Controlla il cavo USB e che nessun altro programma lo stia usando." : ""));
            return;
        }

        _rx = new SdrReceiver(src);
        _rx.Wide.Row += WideView.PushRow;
        _rx.Zoom.Row += ZoomView.PushRow;
        _info += $" · zoom {Rate(_rx.ZoomRate)} · FFT {_rx.Wide.Size}/{_rx.Zoom.Size}";
        _nominal = double.NaN;            // ricentra al primo giro
        WideView.Clear();
        ZoomView.Clear();
        Follow();
        try
        {
            _rx.Start();
        }
        catch (Exception ex)
        {
            Stop(ex.Message);
            ShowError(ex.Message);
            return;
        }
        StartButton.Content = "STOP";
        StartButton.Classes.Add("stop");
        ShowSourceControls();
        StatusText.Foreground = Dim;
    }

    private void Stop(string why)
    {
        var rx = _rx;
        _rx = null;
        _sim = null;
        rx?.Dispose();
        StartButton.Content = "START";
        StartButton.Classes.Remove("stop");
        ShowSourceControls();
        StatusText.Foreground = Dim;
        StatusText.Text = why;
    }

    private void ShowError(string msg)
    {
        StatusText.Foreground = Red;
        StatusText.Text = msg;
    }

    private void Try(Action a)
    {
        try { a(); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private static string Rate(double sps) =>
        sps >= 1e6 ? (sps / 1e6).ToString("0.###", It) + " MS/s" : (sps / 1e3).ToString("0.#", It) + " kS/s";

    private static string Khz(double hz) => (hz / 1000).ToString("#,0.0", It);

    /// <summary>Ogni 50 ms: centro dell'SDR, NCO dello zoom, marcatori e didascalie.</summary>
    private void Follow()
    {
        var t = _target();
        double fs = _rx?.Source.SampleRate ?? _set.SdrSampleRate;

        if (t is not null && _rx is { } rx)
        {
            // centro fisso a un decimo della banda sotto il downlink nominale: il segnale sta lontano
            // dalla riga in continua e il Doppler (±10 kHz in UHF) non lo porta mai fuori banda
            double off = t.RxHz - rx.Source.CenterHz;
            if (t.NominalHz != _nominal || off < 0.02 * fs || off > 0.4 * fs)
            {
                long c = (long)(Math.Round((t.NominalHz - 0.1 * fs) / 1000) * 1000);
                try
                {
                    rx.Source.SetCenter(c);
                }
                catch (Exception ex)
                {
                    Stop(ex.Message);
                    ShowError(ex.Message);
                    return;
                }
                _nominal = t.NominalHz;
                WideView.Clear();
                ZoomView.Clear();
            }
            rx.ZoomOffsetHz = t.RxHz - rx.Source.CenterHz;
            if (_sim is { } sim)
            {
                // il satellite con il suo Doppler, un disturbo terrestre fisso e un altro più lontano
                sim.SetSignal("sat", t.RxHz, 0.02);
                sim.SetSignal("qrm", t.NominalHz + 12_000, 0.005);
                sim.SetSignal("beacon", rx.Source.CenterHz - 0.25 * fs, 0.05);
            }
        }
        else if (_rx is { } idle && idle.Source.CenterHz == 0)
        {
            try { idle.Source.SetCenter(145_900_000); }       // nessun downlink: centro della banda satelliti 2 m
            catch (Exception ex) { Stop(ex.Message); ShowError(ex.Message); return; }
        }

        long center = _rx?.Source.CenterHz ?? 0;
        WideView.CenterHz = center;
        WideView.SpanHz = fs;
        double zoomRate = _rx?.ZoomRate ?? 48000;
        ZoomView.SpanHz = zoomRate;
        if (t is not null)
        {
            WideView.MarkerHz = ZoomView.MarkerHz = t.RxHz;
            WideView.MarkerWidthHz = ZoomView.MarkerWidthHz = t.PassbandHz;
            WideView.MarkerShiftHz = ZoomView.MarkerShiftHz = t.PassbandShiftHz;
            ZoomView.CenterHz = t.RxHz;
            double dop = t.RxHz - t.NominalHz;
            ZoomTitle.Text = "ZOOM · DOPPLER CORRETTO";
            ZoomCaption.Text = $"{t.Label} · RX {Khz(t.RxHz)} kHz · Doppler {(dop / 1000).ToString("+0.000;−0.000", It)} kHz"
                               + (t.InView ? "" : " · sotto l'orizzonte");
        }
        else
        {
            WideView.MarkerHz = ZoomView.MarkerHz = double.NaN;
            ZoomView.CenterHz = center;
            ZoomTitle.Text = "ZOOM";
            ZoomCaption.Text = "nessun downlink: scegli un satellite e un trasmettitore";
        }
        WideCaption.Text = _rx is null ? "" : $"centro {Khz(center)} kHz · ±{Rate(fs / 2).Replace("S/s", "Hz")}";

        if (_rx is { } r && ++_statusTick % 10 == 0 && StatusText.Foreground == Dim)
            StatusText.Text = _info + (r.DroppedSamples > 0 ? $" · campioni persi {r.DroppedSamples:N0}" : "");
        Title = t is null ? "GroundSat · SDR" : $"GroundSat · SDR · {t.Label}";
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _rx?.Dispose();
        _rx = null;
        if (WindowState == WindowState.Normal)
        {
            _set.SdrWindowWidth = Width;
            _set.SdrWindowHeight = Height;
        }
        base.OnClosed(e);
    }
}
