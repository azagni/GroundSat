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
    private const double PassTableW = 640 + 190;   // colonne fisse della tabella e lo stato per intero

    private SatPass? _driftChosen;                 // passaggio scelto con un clic (tabella o linea temporale)
    private (SatPass? Pass, Core.Geo.GeoPoint Qth) _driftKey;
    private DriftPoint[] _driftPoints = [];
    private double _driftWidth = 320;

    private void OnDrift(object? sender, RoutedEventArgs e)
    {
        if (DriftBox is null) return;
        DriftBox.IsVisible = DriftToggle.IsChecked == true;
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

    private void DriftColumn() =>
        PassesBody.ColumnDefinitions[1].Width = new GridLength(DriftBox.IsVisible ? _driftWidth + 12 : 0);

    /// <summary>Clic sulla linea temporale: seleziona il satellite e proprio quel passaggio.</summary>
    private void OnTimelinePass(TimelinePass p)
    {
        _driftChosen = FindPass(p.Id, p.Aos);
        Select(p.Id);
    }

    private SatPass? FindPass(int id, DateTime aos) =>
        _passRows.Select(r => r.Pass).FirstOrDefault(q => q.Satellite.NoradId == id && (q.Aos - aos).Duration() < TimeSpan.FromMinutes(5));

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
            DriftInfo.Text = "";
            return;
        }
        if (_driftKey != (pass, _set.Qth))
        {
            _driftKey = (pass, _set.Qth);
            _driftPoints = DriftCurve.Sample(pass, _set.Qth);
        }
        var aos = _set.UseLocalTime ? pass.Aos.ToLocalTime() : pass.Aos;
        DriftInfo.Text = $"{aos:dd/MM} · max {pass.MaxElDeg:0}°";
        Drift.SetData(_driftPoints, hz.Value, t, _set.UseLocalTime);
    }
}
