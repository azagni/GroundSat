// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GroundSat.Core.Cat;
using GroundSat.Core.Sdr;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

/// <summary>
/// Sintonia dell'SDR con il mouse e modalità TERRA. Con un satellite, clic e rotella spostano la frequenza lato
/// satellite come la manopola della radio (l'uplink e il CAT seguono); con TERRA spostano solo la frequenza libera
/// dell'SDR: satellite, rotore e radio non ne sanno nulla.
/// </summary>
public partial class MainWindow
{
    private const string TerraUuid = "groundsat-terra";
    private static readonly string TerraTip =
        $"Frequenza ascoltata, in kHz. Si scrive in MHz, kHz o Hz ({ManualTuning.MinHz / 1e6:0}–{ManualTuning.MaxHz / 1e6:0} MHz) e Invio; Esc annulla.\n"
        + "Rotella, qui o sulla cascata: 10 Hz (FM 1 kHz), Maiusc ×10, Ctrl ×100";

    /// <summary>Ultima frequenza scritta: il riquadro della cascata resta fermo su questa mentre la rotella muove il cursore.</summary>
    private double _terraAnchor;

    private string TerraName => (_set.SdrTerraHz / 1e6).ToString("0.000", It) + " MHz";

    /// <summary>La frequenza libera come trasmettitore, per la scelta del modo e del decoder.</summary>
    private Transmitter TerraTx => new()
    {
        Uuid = TerraUuid, Description = "terrestre", DownlinkLow = _set.SdrTerraHz,
        Mode = _set.SdrModeByTx.TryGetValue(TerraUuid, out var m) ? m.ToUpperInvariant() : "USB",
    };

    private void InitTerra()
    {
        if (!(_set.SdrTerraHz is >= ManualTuning.MinHz and <= ManualTuning.MaxHz)) _set.SdrTerraHz = 144_300_000;
        _terraAnchor = _set.SdrTerraHz;
        SdrTerraToggle.IsChecked = _set.SdrTerra;
        ShowTerra();
    }

    private SdrTarget TerraTarget()
    {
        bool manual = _set.SdrModeByTx.TryGetValue(TerraUuid, out var m) && Enum.TryParse(m, out CatMode _);
        var mode = manual ? Enum.Parse<CatMode>(m!) : CatMode.Usb;
        var (name, pb) = HamlibModes[mode];
        double shift = mode == CatMode.Usb ? 1500 : mode == CatMode.Lsb ? -1500 : 0;
        string text = $"{name} {(pb >= 1000 ? (pb / 1000.0).ToString("0.#", It) + " kHz" : pb.ToString(It) + " Hz")}";
        return new SdrTarget("Ascolto terrestre, senza Doppler", _terraAnchor, _set.SdrTerraHz, pb, shift, true, TerraUuid, text,
                             "USB", manual ? "scelto a mano" : "predefinito", mode, SignalHz: _terraAnchor);
    }

    private void OnSdrTerra(object? sender, RoutedEventArgs e)
    {
        bool on = SdrTerraToggle.IsChecked == true;
        if (on == _set.SdrTerra) return;
        if (AutoHolds())
        {
            Dispatcher.UIThread.Post(() => SdrTerraToggle.IsChecked = _set.SdrTerra);      // qui dentro il tasto resterebbe acceso
            return;
        }
        ExploreTerra(on);                                   // in Candidati: banda ferma, o satellite
        _set.SdrTerra = on;
        _terraAnchor = _set.SdrTerraHz;
        _decView = null;                                    // tornando al satellite non è un AOS
        ShowTerra();
        Tick();
        SdrFollow();
    }

    private void ShowTerra()
    {
        SdrCaption.IsVisible = !_set.SdrTerra;
        SdrFreqBox.IsVisible = _set.SdrTerra;
        SdrDopplerToggle.IsVisible = !_set.SdrTerra;
        ShowTerraHz();
        if (_sdr is null)
            Avalonia.Controls.ToolTip.SetTip(SdrFreq, _set.SdrTerra ? TerraTip : "SDR fermo: START per avviarlo; sorgente e preset in Impostazioni › SDR");
        CompactSdrHeader(SdrHeader.Bounds.Width);
    }

    private void ShowTerraHz() => SdrFreqBox.Text = (_set.SdrTerraHz / 1000).ToString("#,0.00", It) + " kHz";

    /// <summary>Frequenza terrestre; <paramref name="anchor"/>: scritta a mano, il riquadro si centra lì.</summary>
    private void SetTerraHz(double hz, bool anchor)
    {
        _set.SdrTerraHz = Math.Clamp(hz, ManualTuning.MinHz, ManualTuning.MaxHz);
        if (anchor) _terraAnchor = _set.SdrTerraHz;
        ShowTerraHz();
        SdrFollow();
    }

    /// <summary>Durante un passaggio automatico la sintonia non si tocca.</summary>
    private bool AutoHolds()
    {
        if (_auto is null) return false;
        StatusText.Text = $"L'SDR sta seguendo {_autoRun?.Sat.Name} (ascolto automatico): per usarlo spegni AUTO nella scheda Auto";
        return true;
    }

    /// <summary>Clic sulla cascata: il cursore va dove si è cliccato, quale che sia la strategia Doppler.</summary>
    private void SdrTune(double hz)
    {
        if (AutoHolds()) return;
        hz = Math.Round(hz / 10) * 10;
        if (_set.SdrTerra) { SetTerraHz(hz, false); return; }
        if (SdrTargetNow() is not { } t) return;
        ShiftSatellite(hz - t.RxHz);
        _cat?.Invalidate();
        Tick();
        SdrFollow();
    }

    /// <summary>Rotella: sintonia fine.</summary>
    private void SdrWheel(int dir, KeyModifiers keys)
    {
        if (AutoHolds() || SdrTargetNow() is not { } t) return;
        double step = ManualTuning.StepHz(t.Mode == CatMode.Fm, keys.HasFlag(KeyModifiers.Shift), keys.HasFlag(KeyModifiers.Control));
        if (_set.SdrTerra) { SetTerraHz(ManualTuning.Next(_set.SdrTerraHz, dir, step), false); return; }
        ShiftSatellite(dir * step);                         // pannello e CAT al prossimo giro, entro mezzo secondo
        SdrFollow();
    }

    /// <summary>Sposta di <paramref name="deltaHz"/> la frequenza ascoltata: l'RX fisso in ISO, altrimenti quella lato satellite.</summary>
    private void ShiftSatellite(double deltaHz)
    {
        if ((TxCombo.SelectedItem as TxItem)?.Tx is not { DownlinkHz: double nominal } tx) return;
        if (DopplerPlan.Effective(tx, _dopMode) == DopplerMode.Iso && _isoRxHz is double iso) _isoRxHz = iso + deltaHz;
        else _satDownHz = (_satDownHz ?? nominal) + deltaHz;
    }

    // ---- casella della frequenza

    private void OnSdrFreqWheel(object? sender, PointerWheelEventArgs e)
    {
        double d = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        if (d != 0) SdrWheel(Math.Sign(d), e.KeyModifiers);
        e.Handled = true;
    }

    /// <summary>Doppio clic sulla frequenza del satellite: di nuovo la nominale.</summary>
    private void OnSdrFreqReset(object? sender, TappedEventArgs e)
    {
        if (!_set.SdrTerra) OnTuningReset(sender, e);
    }

    /// <summary>Doppio clic sullo scostamento nella casella RX (anche con TERRA, che è un'altra frequenza).</summary>
    private void OnTuningReset(object? sender, TappedEventArgs e)
    {
        if (_autoRun is not null || _satDownHz is null && _isoRxHz is null) return;
        _satDownHz = _isoRxHz = null;
        Tick();
        SdrFollow();
    }

    private void OnSdrFreqEnter(object? sender, GotFocusEventArgs e) => Dispatcher.UIThread.Post(SdrFreqBox.SelectAll);

    private void OnSdrFreqLeft(object? sender, RoutedEventArgs e) => ShowTerraHz();

    private void OnSdrFreqKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) ShowTerraHz();
        else if (e.Key != Key.Enter) return;
        else if (ManualTuning.TryParse(SdrFreqBox.Text, out double hz)) SetTerraHz(hz, true);
        else
        {
            StatusText.Text = $"Frequenza non valida: da {ManualTuning.MinHz / 1e6:0} a {ManualTuning.MaxHz / 1e6:0} MHz, per esempio 144,800.";
            e.Handled = true;
            return;
        }
        e.Handled = true;
        FocusManager?.ClearFocus();
    }
}
