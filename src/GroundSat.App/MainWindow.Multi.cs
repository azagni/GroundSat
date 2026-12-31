// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later
// Termini aggiuntivi, sezione 7(b) e 7(c) della licenza: vedi NOTICE.md / Additional terms: see NOTICE.md

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using GroundSat.App.Controls;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

/// <summary>
/// Scheda Candidati: al posto della tabella dei passaggi una linea per ogni downlink dei satelliti dell'intero catalogo in
/// vista o in arrivo entro un'ora, con lo stesso asse di frequenza della cascata SDR che sta sopra.
/// </summary>
public partial class MainWindow
{
    private bool _multi;
    private List<WatchedPass> _watch = [];
    private (DateTime From, int Version) _watchKey = (DateTime.MinValue, -1);
    private bool _watchBusy;
    private bool _multiApart;                                // il filtro chiede una banda che la cascata non mostra

    private void ShowMulti(bool on)
    {
        _multi = on;
        if (!on) Waterfall.SetInView([]);
        PassHeader.IsVisible = PassTable.IsVisible = DriftToggle.IsVisible = ExtToggle.IsVisible = !on;
        Multi.IsVisible = MultiLegend.IsVisible = on;
        // senza DRIFT ed EXT, FILTRA va nell'angolo
        foreach (var (col, w) in new[] { (3, 6), (4, 60), (5, 6), (6, 48) })
            PassesHead.ColumnDefinitions[col].Width = new GridLength(on ? 0 : w);
        // i nomi vogliono righe: la linea temporale cede un po' di altezza
        ShowExt();
        DriftBox.IsVisible = !on && DriftToggle.IsChecked == true;
        DriftColumn();
        if (_ready) Tick();
    }

    /// <summary>Satelliti che si vedono entro un'ora con un trasmettitore nella banda.</summary>
    private int WatchCount(string band) =>
        BandWatch.Signals(_watch, [band], _set.Qth, Now, 0, 0).Select(s => s.Satellite.NoradId).Distinct().Count();

    private void UpdateMulti(DateTime t)
    {
        if (!_multi) return;
        // la previsione copre un quarto d'ora più dell'ora mostrata: si rifà ogni 10 minuti, o quando la rifà la tabella
        if (!_watchBusy && (_watchKey.Version != _passesVersion || t < _watchKey.From || t - _watchKey.From > TimeSpan.FromMinutes(10)))
        {
            _watchBusy = true;
            _watchKey = (t, _passesVersion);
            var sats = IdSatellites().ToList();
            var (qth, minEl) = (_set.Qth, _set.MinElevationDeg);
            Task.Run(() => BandWatch.Find(sats, _tx, qth, t, BandWatch.Horizon + TimeSpan.FromMinutes(15), minEl)).ContinueWith(task =>
            {
                _watchBusy = false;
                if (task.IsFaulted) return;
                _watch = task.Result;
                UpdateMulti(Now);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        MultiAxis();
        var signals = BandWatch.Signals(_watch, _set.PassBands, _set.Qth, t, Multi.LowHz, Multi.HighHz);
        Multi.SetData(signals, t, _set.SelectedId, _set.UseLocalTime);
        Waterfall.SetInView(_sdr is not null && !_multiApart ? Multi.InViewHz : []);

        var by = signals.DistinctBy(s => s.Satellite.NoradId).GroupBy(s => s.Arrival).ToDictionary(g => g.Key, g => g.Count());
        bool tight = PassesBody.Bounds.Width < 620;
        var runs = MultiLegend.Inlines ??= [];
        runs.Clear();
        foreach (var (a, text, brief) in new[] { (Arrival.InView, "in vista", "in vista"), (Arrival.Soon, "entro 10 minuti", "10 min"), (Arrival.Hour, "entro un'ora", "1 h") })
            runs.Add(new Run($"{(runs.Count > 0 ? "     " : "")}{by.GetValueOrDefault(a)} {(tight ? brief : text)}") { Foreground = BandWatchView.BrushOf(a) });
        string bands = string.Join(" ", DownlinkBand.All.Where(b => _set.PassBands.Contains(b.Code)).Select(b => b.Code));
        PassesCaption.IsVisible = true;
        PassesCaption.Text = (bands.Length > 0 ? bands : "tutte le bande")
                             + (_explore ? " · banda ferma" : _sdr is not null && _picked ? " · segue il satellite" : "")
                             + (_multiApart ? $" · SDR su {(Waterfall.CenterHz / 1e6).ToString("0.0", It)} MHz" : "");
    }

    /// <summary>
    /// Asse di frequenza: quello della cascata, colonna per colonna. A SDR fermo quello che l'SDR riceverebbe nella prima banda
    /// scelta nel filtro (UHF se non ce n'è), attorno al satellite selezionato. Lo stesso se la cascata è fuori dalle bande del
    /// filtro: comanda il filtro.
    /// </summary>
    private void MultiAxis()
    {
        if (!_multi) return;
        double half = Waterfall.SpanHz / 2;
        bool live = _sdr is not null && SdrPanel.IsVisible;
        _multiApart = live && !DownlinkBand.Touches(_set.PassBands, Waterfall.CenterHz - half, Waterfall.CenterHz + half);
        if (live && !_multiApart && Waterfall.Bounds.Width > 20 && Waterfall.TranslatePoint(default, Multi) is { } p)
        {
            Multi.SetAxis(Waterfall.CenterHz, Waterfall.SpanHz, p.X, Waterfall.Bounds.Width);
            return;
        }
        var band = DownlinkBand.All.FirstOrDefault(b => _set.PassBands.Contains(b.Code)) ?? DownlinkBand.All.First(b => b.Code == "UHF");
        double? around = CurrentTx is { DownlinkLow: double lo } tx ? (lo + Math.Max(lo, tx.DownlinkHigh ?? lo)) / 2 : null;
        var (low, high) = band.Window(_sdr?.Source.SampleRate ?? _set.SdrRate, around);
        Multi.SetAxis((low + high) / 2, high - low, 0, Multi.Bounds.Width);
    }

    private void OnMultiPick(BandSignal s)
    {
        if (_replay is not null) { StatusText.Text = "Durante il riascolto il satellite non si cambia: prima STOP in Registrazioni"; return; }
        _picked = true;                                      // da qui si segue lui
        _exploreOn = false;
        _sdrRetuned = DateTime.UtcNow;                       // niente giro sul satellite di prima
        SelectHeard(s.Satellite, s.Tx);
        StatusText.Text = $"Selezionato {s.Satellite.Name}: {s.Tx.Label}. TERRA per tornare a esplorare la banda";
    }
}
