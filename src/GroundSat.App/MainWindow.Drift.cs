// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GroundSat.App.Controls;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

/// <summary>Scheda Passaggi: grafico della curva Doppler (tasto DRIFT) a destra della tabella.</summary>
public partial class MainWindow
{
    private const double PassTableW = 696 + 190;   // colonne fisse della tabella e lo stato per intero

    private SatPass? _driftChosen;                 // passaggio scelto con un clic (tabella o linea temporale)
    private (SatPass? Pass, Core.Geo.GeoPoint Qth) _driftKey;
    private DriftPoint[] _driftPoints = [];
    private (DateTime T, double RangeKm)? _driftTca;
    private double _driftWidth = 320;

    private void OnDrift(object? sender, RoutedEventArgs e)
    {
        if (DriftBox is null) return;
        if (DriftToggle.IsChecked == true) ExtToggle.IsChecked = false;
        DriftBox.IsVisible = DriftToggle.IsChecked == true && !_multi;
        DriftColumn();
        if (_ready) UpdateDrift(Now);
    }

    private void OnDriftClose(object? sender, RoutedEventArgs e) => DriftToggle.IsChecked = false;

    /// <summary>Largo quanto resta dopo la tabella, fra 320 e 480 px.</summary>
    private void OnPassesSize(object? sender, SizeChangedEventArgs e)
    {
        _driftWidth = Math.Clamp(Math.Floor(e.NewSize.Width - PassTableW - 12), 320, 480);
        Dispatcher.UIThread.Post(DriftColumn);   // non durante l'impaginazione in corso
    }

    private void DriftColumn()
    {
        double w = DriftBox.IsVisible ? _driftWidth + 12 : 0;
        PassesBody.ColumnDefinitions[1].Width = new GridLength(w);
        PassesBody.Classes.Set("tight", PassesTight = PassesBody.Bounds.Width - w < (w > 0 ? PassTableW : PassTableW + 30));   // senza DRIFT i tasti stanno sull'intestazione
        PassesBody.Classes.Set("narrow", PassesBody.Bounds.Width - w < 600);      // restano nome, AOS, LOS, durata, elevazione, Sole, AMSAT
        FitPassesCaption();
    }

    /// <summary>Poco posto: colonne strette e stato abbreviato.</summary>
    private bool PassesTight { get; set; }

    /// <summary>Clic sulla linea temporale: seleziona il satellite e proprio quel passaggio.</summary>
    private void OnTimelinePass(TimelinePass p)
    {
        _driftChosen = FindPass(p.Id, p.Aos);
        Select(p.Id);
    }

    private SatPass? FindPass(int id, DateTime aos) =>
        _allPasses.Select(r => r.Pass).FirstOrDefault(q => q.Satellite.NoradId == id && (q.Aos - aos).Duration() < TimeSpan.FromMinutes(5));

    /// <summary>
    /// Passaggio del grafico: quello scelto con un clic finché non finisce, altrimenti quello in corso o il
    /// prossimo del satellite selezionato.
    /// </summary>
    private SatPass? DriftPass(DateTime t)
    {
        if (_driftChosen is { } c)
        {
            if (c.Satellite.NoradId != _set.SelectedId || t > c.Los) _driftChosen = null;
            else return _driftChosen = FindPass(_set.SelectedId, c.Aos) ?? c;   // la tabella può essere stata ricalcolata
        }
        return _radarPass is { } r && r.Satellite.NoradId == _set.SelectedId ? r : null;
    }

    private string Hms(DateTime utc) => (_set.UseLocalTime ? utc.ToLocalTime() : utc).ToString("HH:mm:ss");

    private void UpdateDrift(DateTime t)
    {
        if (!DriftBox.IsVisible) return;
        var pass = DriftPass(t);
        var tx = (TxCombo.SelectedItem as TxItem)?.Tx;
        // transponder: la frequenza scelta nella banda, altrimenti il centro; beacon: la nominale
        double? hz = tx?.DownlinkHz is double d ? (tx.IsTransponder ? _satDownHz ?? d : d) : null;
        DriftTitle.Text = Selected is { } s ? $"DOPPLER · {s.Name}" : "DOPPLER";
        Drift.IsVisible = pass is not null && hz is not null;
        DriftNone.IsVisible = !Drift.IsVisible;
        if (pass is null || hz is null)
        {
            DriftNone.Text = pass is null ? "nessun passaggio nelle 24 h" : "scegliere un trasmettitore\ncon una frequenza di downlink";
            DriftInfo.Text = DriftOffset.Text = DriftDelay.Text = "";
            return;
        }
        if (_driftKey != (pass, _set.Qth))
        {
            _driftKey = (pass, _set.Qth);
            _driftPoints = DriftCurve.Sample(pass, _set.Qth);
            _driftTca = DriftCurve.ClosestApproach(_driftPoints, pass, _set.Qth);
        }
        var aos = _set.UseLocalTime ? pass.Aos.ToLocalTime() : pass.Aos;
        DriftInfo.Text = $"{aos:dd/MM} · max {pass.MaxElDeg:0}°";
        var seen = _measured.Where(m => m.Sat == pass.Satellite.NoradId && m.Tx == tx!.Uuid && m.T >= pass.Aos && m.T <= pass.Los).ToList();
        var fit = DriftFit.Solve(seen.Select(m => (m.DiffHz, m.SlopeHzS)).ToList());
        // TCA dalle misure: istante del Doppler zero e frequenza ricevuta in quel momento
        (DateTime T, double Hz)? tca = fit is { } q && _driftTca is { } calc && q.MeasuredTca(calc.T, seen.Min(m => m.T), seen.Max(m => m.T)) is { } at
            ? (at, hz.Value + q.OffsetHz) : null;
        Drift.SetData(_driftPoints, hz.Value, t, _set.UseLocalTime, seen.Select(m => (m.T, m.ShiftHz)).ToArray(), tca);
        ToolTip.SetTip(Drift, _driftTca is not { } ca ? null
            : (tca is { } mis ? $"TCA misurato {Hms(mis.T)}, a {(mis.Hz / 1e6).ToString("0.00000", It)} MHz\n"
                              : "TCA misurato: servono misure dell'SDR prima e dopo il massimo avvicinamento\n")
            + $"TCA calcolato dai TLE {Hms(ca.T)}, distanza minima {ca.RangeKm.ToString("N0", It)} km");
        DriftOffset.Text = fit is { } f ? $"scarto {Signed(f.OffsetHz / 1000, 2)} kHz" : "";
        DriftDelay.Text = fit is { } g && !double.IsNaN(g.DelayS) ? $"{(g.DelayS < -0.05 ? "anticipo" : "ritardo")} {Math.Abs(g.DelayS).ToString("0.0", It)} s" : "";
        ToolTip.SetTip(DriftOffset, fit is { } h ? $"Differenza media fra segnale misurato e curva: {h.OffsetHz.ToString("+0;−0;0", It)} Hz = "
            + $"{(h.OffsetHz / hz.Value * 1e6).ToString("+0.0;−0.0;0", It)} ppm, errore dell'oscillatore di bordo più quello del Clock dell'SDR.\n{h.Count} misure, dispersione {h.RmsHz:0} Hz" : null);
    }
}
