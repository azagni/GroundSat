// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later
// Termini aggiuntivi, sezione 7(b) e 7(c) della licenza: vedi NOTICE.md / Additional terms: see NOTICE.md

using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using GroundSat.Core.Cat;
using GroundSat.Core.Sdr;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

/// <summary>Riga dei candidati all'identificazione.</summary>
public sealed class IdRow(IdCandidate c)
{
    private static readonly System.Globalization.CultureInfo It = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
    public IdCandidate Candidate { get; } = c;
    public string Name => Candidate.Satellite.Name;
    public string Verdict { get; } = c.OrbitOnly ? c.Verdict == IdVerdict.Likely ? "solo orbita" : "orbita simile" : c.Verdict switch
    {
        IdVerdict.Strong => "quasi certo", IdVerdict.Likely => "probabile", IdVerdict.Possible => "possibile", _ => "improbabile",
    };
    public IBrush Brush { get; } = c.OrbitOnly ? c.Verdict == IdVerdict.Likely ? Palette.Amber : Palette.Text : c.Verdict switch
    {
        IdVerdict.Strong or IdVerdict.Likely => Palette.Green, IdVerdict.Possible => Palette.Text, _ => Palette.Dim,
    };
    public FontWeight Weight { get; } = c.Verdict == IdVerdict.Strong ? FontWeight.Bold : FontWeight.Normal;
    public string Diff { get; } = c.OrbitOnly ? "—" : c.DiffHz == 0 ? "in banda" : (c.DiffHz / 1000).ToString("+0.00;−0.00;0.00", It);
    public string Shape { get; } = double.IsNaN(c.ShapeHz) ? "—" : c.ShapeHz.ToString("0", It);
    public string Elevation { get; } = $"{c.State.Look.ElDeg:0}°";
    private static string Unknown(IdCandidate c) => $"↓{(c.Tx.DownlinkLow!.Value / 1e6).ToString("0.0000", It)} non in catalogo";
    public string Tx { get; } = c.OrbitOnly ? Unknown(c) : c.Tx.Label + (c.Tx.IsActive ? "" : " (dato per spento)");
    public string Tip { get; } = $"{c.Satellite.Name} · NORAD {c.Satellite.NoradId}\n{(c.OrbitOnly ? "riconosciuto dalla sola curva Doppler\n" + Unknown(c) : c.Tx.Label)}{(c.Tx.IsActive ? "" : "\nSatNOGS lo dà per spento")}\n"
        + $"azimut {c.State.Look.AzDeg:0}°, elevazione {c.State.Look.ElDeg:0}°, distanza {c.State.Look.RangeKm:0} km · TLE di {c.TleAgeDays.ToString("0.0", It)} giorni"
        + (double.IsNaN(c.DelayS) ? "" : $"\n{(c.DelayS < 0 ? "anticipo" : "ritardo")} sul TLE {Math.Abs(c.DelayS).ToString("0.0", It)} s");
}

/// <summary>
/// Scheda Identifica: quale satellite si sta ascoltando (o si è ascoltato). Da ora e frequenza, oppure inseguendo il
/// segnale con l'SDR: la curva Doppler misurata distingue i satelliti sulla stessa frequenza.
/// </summary>
public partial class MainWindow
{
    private readonly ObservableCollection<IdRow> _idRows = [];
    private readonly List<(DateTime Utc, double Hz)> _idTrack = [];
    private bool _idOn, _idUpdating;
    private DateTime _idSearched, _idLast;

    private void InitIdentify()
    {
        IdList.ItemsSource = _idRows;
        IdTimeLabel.Text = _set.UseLocalTime ? "Ora locale" : "Ora UTC";
        ShowIdentify();
    }

    private DateTime IdClock(DateTime utc) => _set.UseLocalTime ? utc.ToLocalTime() : utc;

    private void FillIdFields(DateTime utc, double hz)
    {
        IdTimeBox.Text = IdClock(utc).ToString("dd/MM/yyyy HH:mm:ss");
        IdFreqBox.Text = (hz / 1e6).ToString("0.0000", It);
    }

    /// <summary>Ora attuale e frequenza del cursore dell'SDR, o quella del trasmettitore scelto, e ricerca.</summary>
    private void OnIdNow(object? sender, RoutedEventArgs e)
    {
        StopIdTrack();
        double? hz = SdrTargetNow()?.RxHz;
        IdTimeBox.Text = IdClock(Now).ToString("dd/MM/yyyy HH:mm:ss");
        if (hz is double f) FillIdFields(Now, f);
        else { IdStatus.Text = "SDR senza frequenza: scriverla a mano"; return; }
        SearchTyped();
    }

    private void OnIdSearch(object? sender, RoutedEventArgs e) { StopIdTrack(); SearchTyped(); }

    private void OnIdKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        StopIdTrack();
        SearchTyped();
    }

    private void SearchTyped()
    {
        if (!HeardTime.TryParse(IdTimeBox.Text, IdClock(Now), out var t)) { IdStatus.Text = "ora non valida: per esempio 21:34 o 23/12 21:34"; return; }
        if (!ManualTuning.TryParse(IdFreqBox.Text, out double hz)) { IdStatus.Text = "frequenza non valida: per esempio 435,612"; return; }
        _idTrack.Clear();
        // l'ora scritta è quella locale o UTC secondo le impostazioni
        var utc = _set.UseLocalTime ? DateTime.SpecifyKind(t, DateTimeKind.Local).ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc);
        FillIdFields(utc, hz);
        ShowCandidates(SatIdentifier.Find(IdSatellites(), _tx, _set.Qth, utc, hz), utc);
    }

    // il satellite di prova non è un candidato
    private IEnumerable<TrackedSatellite> IdSatellites() => _catalog.Satellites.Where(s => s.NoradId != TestSatellite.NoradId);

    private void ShowCandidates(List<IdCandidate> list, DateTime utc)
    {
        int? keep = (IdList.SelectedItem as IdRow)?.Candidate.Satellite.NoradId;
        _idRows.Clear();
        foreach (var c in list.Take(40)) _idRows.Add(new IdRow(c));
        IdList.SelectedItem = _idRows.FirstOrDefault(r => r.Candidate.Satellite.NoradId == keep);
        int old = _catalog.Satellites.Count(s => Math.Abs((utc - s.Tle.EpochUtc).TotalDays) <= SatIdentifier.MaxTleAgeDays);
        IdStatus.Text = old < 100 ? "i TLE in catalogo sono lontani da quella data"
            : list.Count switch { 0 => "nessun candidato", 1 => "1 candidato", _ => $"{list.Count} candidati" }
              + (list.Count(c => c.OrbitOnly) is > 0 and var n ? $" · {n} dalla sola orbita" : "");
        IdEmpty.Text = "Nessun satellite noto era sopra l'orizzonte\ncon un downlink compatibile.";
        ShowIdentify();
    }

    // ---- misura

    private void OnIdTrack(object? sender, RoutedEventArgs e)
    {
        if (_idUpdating || !_ready) return;
        if (IdTrackToggle.IsChecked != true) { StopIdTrack(); return; }
        string? err = _autoRun is not null ? "ascolto automatico in corso"
            : _noise is not null ? "Noise Meter in corso (scheda Misure)"
            : _sdr is null ? "l'SDR è fermo"
            : _offset != TimeSpan.Zero && _sim is null && _replay is null ? "tempo simulato: premere «Ora»"
            : SdrTargetNow() is null ? "l'SDR non ha una frequenza" : null;
        if (err is null)
        {
            _idTrack.Clear();
            _idRows.Clear();
            _idOn = true;
            _meter = null;                                    // si riparte dal cursore
            _idLast = DateTime.UtcNow;
        }
        else IdStatus.Text = err;
        ShowIdentify();
    }

    private void StopIdTrack()
    {
        if (!_idOn) return;
        _idOn = false;
        _meter = null;                                        // il prossimo giro lo rifà per il DRIFT
        ShowIdentify();
    }

    /// <summary>
    /// Il misuratore segue il segnale più forte vicino al cursore e poi il segnale stesso, dovunque il Doppler lo porti
    /// dentro il canale (±19 kHz). In USB e LSB si parte dal centro della banda audio.
    /// </summary>
    private void IdMeterSync(SdrReceiver rx, SdrTarget? t)
    {
        if (t is null) { rx.Meter = _meter = null; return; }
        if (_meter is null || rx.Meter != _meter) rx.Meter = _meter = new CarrierMeter(rx.ZoomRate);
        _meter.HalfBandHz = t.Mode == CatMode.Cw ? 0 : t.Mode == CatMode.Fm ? 6000 : 1200;
        bool locked = _idTrack.Count > 0 && (DateTime.UtcNow - _idLast).TotalSeconds < 15;
        _meter.TrackHz = _idTrack.Count > 0 ? _idTrack[^1].Hz : t.RxHz + t.PassbandShiftHz;
        _meter.SearchHz = locked ? 1500 : 5000;
    }

    private void IdDrain()
    {
        while (_meter is { } m && m.Readings.TryDequeue(out var r))
        {
            var t = r.Utc + _offset;
            // salto dell'orologio, o un altro passaggio: le misure di prima non valgono più
            if (_idTrack.Count > 0 && ((_idTrack[^1].Utc - t).TotalSeconds > 5 || (t - _idTrack[^1].Utc).TotalMinutes > 10)) _idTrack.Clear();
            _idTrack.Add((t, r.Hz));
            _idLast = DateTime.UtcNow;
        }
        // un disturbo fermo si riconosce dopo un po': le sue letture si tolgono
        if (_meter is { Interference.Length: > 0 } meter) _idTrack.RemoveAll(p => meter.IsSpoiled(p.Utc - _offset, p.Hz));
    }

    /// <summary>Ogni mezzo secondo: raccoglie le misure e ogni 2 s rifà la graduatoria.</summary>
    private void IdentifyTick()
    {
        if (!_idOn) return;
        if (_sdr is null || _offset != TimeSpan.Zero && _sim is null && _replay is null) { StopIdTrack(); return; }
        if (_idTrack.Count > 0 && (DateTime.UtcNow - _idSearched).TotalSeconds >= 2)
        {
            _idSearched = DateTime.UtcNow;
            var last = _idTrack[^1];
            if (!IdTimeBox.IsFocused && !IdFreqBox.IsFocused) FillIdFields(last.Utc, last.Hz);
            var known = SatIdentifier.Find(IdSatellites(), _tx, _set.Qth, _idTrack);
            // nessuna frequenza nota spiega la curva: si prova con la sola orbita, e chi torna va in cima
            var orbit = SatIdentifier.FindByOrbit(IdSatellites(), _set.Qth, _idTrack, known);
            ShowCandidates([.. orbit, .. known.Where(k => orbit.All(o => o.Satellite.NoradId != k.Satellite.NoradId))], last.Utc);
        }
        else ShowIdentify();
    }

    private void ShowIdentify()
    {
        _idUpdating = true;
        IdTrackToggle.IsChecked = _idOn;
        _idUpdating = false;
        IdEmpty.IsVisible = _idRows.Count == 0;
        IdSelectButton.IsEnabled = IdList.SelectedItem is IdRow;
        if (_idOn && _idTrack.Count == 0)
        {
            IdTrackInfo.Text = "cerco un segnale vicino al cursore…";
            IdEmpty.Text = "Misura in corso: servono alcuni secondi di segnale.";
        }
        else if (_idTrack.Count > 0)
        {
            double s = (_idTrack[^1].Utc - _idTrack[0].Utc).TotalSeconds;
            IdTrackInfo.Text = $"{_idTrack.Count} misure in {(int)s / 60}:{(int)s % 60:00}\nderiva {Signed((_idTrack[^1].Hz - _idTrack[0].Hz) / 1000, 2)} kHz"
                + (_idOn && (DateTime.UtcNow - _idLast).TotalSeconds is > 5 and var q
                    ? _meter is { HalfBandHz: > 0 } ? $"\nultimo pacchetto {q:0} s fa" : "\nsegnale perso" : s < SatIdentifier.MinSpanS ? "\nancora pochi secondi" : "");
        }
        else IdTrackInfo.Text = "Con l'SDR sul segnale, MISURA ne\nsegue la deriva Doppler: un paio di\nminuti distinguono i satelliti vicini.";
    }

    private void OnIdSelected(object? sender, SelectionChangedEventArgs e) => IdSelectButton.IsEnabled = IdList.SelectedItem is IdRow;

    private void OnIdDouble(object? sender, TappedEventArgs e) => ChooseIdentified();
    private void OnIdSelect(object? sender, RoutedEventArgs e) => ChooseIdentified();

    /// <summary>Seleziona un satellite, anche non preferito, con il trasmettitore ascoltato; TERRA si spegne.</summary>
    private void SelectHeard(TrackedSatellite sat, Transmitter? tx)
    {
        if (tx is not null) _set.SelectedTransmitter[sat.NoradId] = tx.Uuid;
        _txShownFor = -1;
        SetTerra(false);
        Select(sat.NoradId);
    }

    /// <summary>Passa al satellite scelto, con quel trasmettitore; TERRA si spegne.</summary>
    private void ChooseIdentified()
    {
        if (IdList.SelectedItem is not IdRow { Candidate: var c }) return;
        if (_replay is not null) { StatusText.Text = "Durante il riascolto il satellite non si cambia: prima STOP in Registrazioni"; return; }
        StopIdTrack();
        SelectHeard(c.Satellite, c.OrbitOnly ? null : c.Tx);
        StatusText.Text = c.OrbitOnly
            ? $"Selezionato {c.Satellite.Name}: la frequenza {(c.Tx.DownlinkLow!.Value / 1e6).ToString("0.0000", It)} MHz non è fra le sue in catalogo"
            : $"Selezionato {c.Satellite.Name}: {c.Tx.Label}";
    }
}
