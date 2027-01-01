// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using GroundSat.Core.Decoders;
using GroundSat.Core.Orbit;
using GroundSat.Core.Geo;
using GroundSat.Core.Sdr;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

/// <summary>Riga della coda: un passaggio che sarà ascoltato da solo.</summary>
public sealed class AutoRow(AutoPass p, bool local, IBrush brush, string how, IReadOnlyList<string> with, bool outside = false) : Notifier
{
    /// <summary>In corso, ma adesso è il turno di un altro.</summary>
    public static readonly IBrush Waiting = new SolidColorBrush(Color.Parse("#ff9a00"));
    private static DateTime T(DateTime t, bool local) => local ? t.ToLocalTime() : t;
    public AutoPass Item { get; } = p;
    public string Time { get; } = T(p.Pass.Aos, local).ToString("HH:mm");
    public string Name => Item.Pass.Satellite.Name;
    public string Elevation => $"{Item.Pass.MaxElDeg:0}°";
    /// <summary>Durata del passaggio o, quando è in corso, quanto manca al LOS, con il segno meno.</summary>
    public string Length { get => _length; private set => Set(ref _length, value); }
    private string _length = Mmss(p.Pass.Duration);
    private static string Mmss(TimeSpan d) => $"{(int)d.TotalMinutes}:{d.Seconds:00}";
    public string Frequency => (Item.Tx.DownlinkHz!.Value / 1e6).ToString("0.000", System.Globalization.CultureInfo.GetCultureInfo("it-IT"));
    public string Tip => $"{Name} · {T(p.Pass.Aos, local):dd/MM HH:mm:ss}–{T(p.Pass.Los, local):HH:mm:ss} {(local ? "ora locale" : "UTC")} · {Mmss(p.Pass.Duration)}\n{Item.Tx.Label}"
        + (outside ? "\nFuori dalla finestra dell'SDR: non si ascolta. La finestra si sposta con FINESTRA" : "")
        + (with.Count == 0 ? "" : with.Count <= 4 ? $"\n{(How == "insieme" ? "Ricevuto insieme a" : "A turno con")} {string.Join(", ", with)}"
            : $"\n{(How == "insieme" ? "Ricevuto insieme ad" : "A turno con")} altri {with.Count} che passano in quel tempo");
    /// <summary>Rosso in ascolto, arancione in attesa del turno, verde in corso ma non ascoltato.</summary>
    public IBrush Brush { get => _brush; private set => Set(ref _brush, value); }
    private IBrush _brush = brush;
    /// <summary>Elevazione e durata: grigie come il resto se il satellite è fuori dalla finestra.</summary>
    public IBrush Plain { get; } = outside ? Palette.Dim : Palette.Text;
    /// <summary>Come divide l'SDR con quelli che gli si sovrappongono.</summary>
    public string How { get; } = how;
    public string Mark => outside ? "fuori" : How.Length == 0 ? "" : How == "insieme" ? "I" : "T";

    /// <summary>Ogni mezzo secondo: i passaggi in corso si distinguono da quelli che devono venire.</summary>
    public void Update(DateTime t)
    {
        if (t < Item.Pass.Aos || t >= Item.Pass.Los) return;
        var left = Item.Pass.Los - t;
        Length = "−" + (left.TotalMinutes >= 100 ? $"{(int)left.TotalHours}h{left.Minutes:00}m" : Mmss(left));
        if (Brush == Palette.Text) Brush = Palette.Green;
    }
}

/// <summary>Riga dei passaggi salvati.</summary>
public sealed class SavedPassRow(PassRecord r, bool local)
{
    private DateTime Start => local ? Rec.StartUtc.ToLocalTime() : Rec.StartUtc;
    public PassRecord Rec { get; } = r;
    public string Date => Start.ToString("dd/MM");
    public string Time => Start.ToString("HH:mm");
    public string Name => Rec.Satellite;
    public string Elevation => $"{Rec.MaxElDeg:0}°";
    /// <summary>Traccia ferma al centro: sotto 1 dB medio non si distingue dal rumore.</summary>
    public string Trace => Rec.TraceDb >= 1 ? Rec.TraceDb.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " dB" : Rec.Heard ? $"{Rec.Packets} pacch." : "—";
    public IBrush TraceBrush => Rec.Heard ? Palette.Green : Palette.Dim;
    public string Tip => $"{Rec.Transmitter}\n{Rec.StartUtc:dd/MM/yyyy HH:mm:ss}–{Rec.EndUtc:HH:mm:ss} UTC"
        + (Rec.TraceDb >= 1 ? $"\nTraccia al centro: {Trace} medi, a {Rec.TraceHz / 1000:+0.0;−0.0;0} kHz" : Rec.Heard ? $"\n{Rec.Packets} pacchetti alla stessa frequenza" : "\nNessun segnale al centro")
        + (Rec.HeardS > 0 && Rec.HeardS < 0.95 * (Rec.EndUtc - Rec.StartUtc).TotalSeconds ? $"\nA turno: ascoltato per {(int)Rec.HeardS / 60}:{(int)Rec.HeardS % 60:00}" : "")
        + "\nDoppio clic: apre l'immagine";
}

/// <summary>
/// Ascolto automatico, come una stazione SatNOGS: i passaggi di tutti i satelliti delle bande scelte, o dei soli preferiti, corretti per il Doppler, e per
/// ognuno l'immagine del waterfall. I passaggi che si
/// sovrappongono si ricevono insieme, se stanno nella stessa finestra dell'SDR, o a turno; oppure la finestra è fissa. Finché dura, l'SDR segue il passaggio e non il satellite selezionato, che resta com'è:
/// rotore, CAT e trasmissione non ne sanno niente.
/// </summary>
public partial class MainWindow
{
    /// <summary>Un passaggio in ascolto, da solo, insieme ad altri o a turno.</summary>
    private sealed class AutoRun(AutoPass item, DateTime start)
    {
        public AutoPass Item { get; } = item;
        public SatPass Pass => Item.Pass;
        public TrackedSatellite Sat => Item.Pass.Satellite;
        public Transmitter Tx => Item.Tx;
        public DateTime Start { get; } = start;
        public string Stem = "";
        public PassWaterfall? Waterfall;
        public DateTime? FirstAir;
        public PassChannel? Channel;                           // aperto solo nel suo turno
        public Demodulator? Demod;
        public MonoWavWriter? Audio;
        public volatile IqRecorder? Recorder;
    }

    /// <summary>L'SDR in mano all'ascolto automatico, e come rimetterlo.</summary>
    private sealed class AutoSession(TurnScheduler turns)
    {
        public TurnScheduler Turns { get; } = turns;
        public ListenTurn? Turn;
        public bool Terra, StartedSdr, OpenedPanel;
    }

    private const double AutoMinHz = 24e6, AutoMaxHz = 1.75e9;       // campo dell'Airspy; l'R820T dell'RTL-SDR arriva poco più in là
    private AutoSession? _auto;
    private readonly List<AutoRun> _autoRuns = [];
    private AutoRun? _autoRun;                                 // quello che si vede nel pannello SDR
    private string _autoShown = "";
    private List<AutoPass> _autoQueue = [];
    private List<AutoPass> _autoOut = [];                      // con la finestra fissa: chi passa ma ne è fuori, solo da mostrare
    private readonly ObservableCollection<AutoRow> _autoRows = [];
    private readonly ObservableCollection<SavedPassRow> _savedRows = [];
    private readonly Dictionary<int, DateTime> _autoDone = [];        // satellite → LOS del passaggio già ascoltato o interrotto
    private (DateTime From, int Version) _autoKey = (DateTime.MinValue, -1);
    private bool _autoDirty = true, _autoPlanning, _autoInTick, _autoUpdating;
    private DateTime _autoRetry;
    private FixedWindow? _autoWindow;                          // ricalcolata ogni mezzo secondo
    private string _autoNote = "";
    private readonly ListenLog _heard = new(Path.Combine(AppSettings.Folder, "ascolti.json"));
    private List<TrackedSatellite>? _autoPool;                 // chi si può ascoltare
    private DateTime _autoPoolAt;
    /// <summary>Previsioni di 24 ore già fatte: la coda si rifà a ogni passaggio, il calcolo solo ogni mezz'ora.</summary>
    private (DateTime From, GeoPoint Qth, double MinEl, System.Collections.Concurrent.ConcurrentDictionary<TrackedSatellite, List<SatPass>> By)? _autoSky;

    private void InitAuto()
    {
        AutoQueue.ItemsSource = _autoRows;
        AutoSaved.ItemsSource = _savedRows;
        _autoUpdating = true;
        AutoToggle.IsChecked = _set.AutoListen;
        AutoIqToggle.IsChecked = _set.AutoIq;
        AutoAudioToggle.IsChecked = _set.AutoAudio;
        AutoTurnToggle.IsChecked = _set.AutoTurns;
        _autoUpdating = false;
        AutoElText.Text = $"{_set.AutoMinElDeg}°";
        InitAutoBands();
        ShowWindowButton();
        StayAwake(_set.AutoListen);
        RefreshSaved();
    }

    // ---- coda

    private void AutoPlanRefresh(DateTime t)
    {
        if (!_set.AutoListen && !AutoBody.IsVisible) return;
        if (_autoPlanning || !_autoDirty && _autoKey.Version == _passesVersion && t >= _autoKey.From && t - _autoKey.From < TimeSpan.FromMinutes(30)) return;
        _autoDirty = false;
        _autoPlanning = true;
        _autoKey = (t, _passesVersion);
        var window = AutoWindow();
        ShowWindowButton();
        var pool = AutoPool().Where(s => !_set.AutoExcluded.Contains(s.NoradId)).Select(s => (Sat: s, Tx: AutoTx(s.NoradId, window))).ToList();
        var sats = pool.Where(x => x.Tx is not null).ToList();
        var beyond = window is null ? [] : pool.Where(x => x.Tx is null).Select(x => (x.Sat, Tx: AutoTx(x.Sat.NoradId))).Where(x => x.Tx is not null).ToList();
        var (qth, min, top, shared, rate) = (_set.Qth, _set.MinElevationDeg, (double)_set.AutoMinElDeg, _set.AutoTurns || window is not null, AutoRate);
        var run = _autoRuns.Select(r => r.Item).ToList();
        var sunOnly = _set.SunOnly.ToHashSet();
        if (_autoSky is not { } sky || sky.Qth != qth || sky.MinEl != min || t < sky.From || t - sky.From > TimeSpan.FromMinutes(30))
            _autoSky = sky = (t, qth, min, []);
        Task.Run(() =>
        {
            // un core resta libero: l'SDR può essere già in ascolto
            List<AutoPass> Passes(List<(TrackedSatellite Sat, Transmitter? Tx)> of) => of.AsParallel().WithDegreeOfParallelism(Math.Max(1, Environment.ProcessorCount / 2)).SelectMany(x =>
                sky.By.GetOrAdd(x.Sat, s => PassPredictor.Predict(s, qth, sky.From, TimeSpan.FromHours(24), min))
                    .Where(p => p.Los > t && !(sunOnly.Contains(x.Sat.NoradId) && PassLight.Of(p).SunS(p) < 60))      // spento per tutto il passaggio
                    .Select(p => new AutoPass(p, x.Tx!))).ToList();
            var all = Passes(sats);
            return (Queue: shared ? AutoPlan.BuildShared(all, t, top, rate, run, window) : AutoPlan.Build(all, t, top, [.. run.Select(r => r.Pass)]),
                    Out: Passes(beyond).Where(p => p.Pass.Los - t >= AutoPlan.MinLeft && p.Pass.MaxElDeg >= top).OrderBy(p => p.Pass.Aos).ToList());
        })
            .ContinueWith(task =>
            {
                _autoPlanning = false;
                if (task.IsFaulted) { _autoNote = "calcolo dei passaggi non riuscito"; return; }
                (_autoQueue, _autoOut) = task.Result;
                FillAutoRows();
            }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private double AutoRate => _sdr?.Source.SampleRate ?? (_set.SdrSource == "RtlSdr" ? _set.SdrRate : Math.Max(2_500_000, _set.SdrRate));

    /// <param name="window">Con una finestra fissa contano solo i trasmettitori che ci stanno.</param>
    private Transmitter? AutoTx(int norad, FixedWindow? window = null)
    {
        IEnumerable<Transmitter> all = _tx.ForSatellite(norad);
        if (window is not null && norad == _set.AutoWindowId) return AutoTx(norad);
        if (window is not null) all = all.Where(x => x.DownlinkHz is double hz && window.Hears(hz));
        return AutoPlan.PickTx(all, _set.SelectedTransmitter.GetValueOrDefault(norad), AutoMinHz, AutoMaxHz, _set.AutoBands);
    }

    /// <summary>
    /// Satelliti fra cui ascoltare, esclusi compresi: tutti quelli con un trasmettitore attivo nelle bande scelte, o i soli
    /// preferiti. Con TLE più vecchi di due settimane (di solito oggetti rientrati) soltanto i preferiti.
    /// </summary>
    private List<TrackedSatellite> AutoPool()
    {
        if (_autoPool is { } p && (DateTime.UtcNow - _autoPoolAt).TotalSeconds < 10) return p;
        _autoPoolAt = DateTime.UtcNow;
        if (_set.AutoFavoritesOnly) return _autoPool = AutoFavorites().ToList();
        var fav = _set.Favorites.ToHashSet();
        var now = Now;
        return _autoPool = _catalog.Satellites.Where(s => s.NoradId != TestSatellite.NoradId
            && (fav.Contains(s.NoradId) || Math.Abs((now - s.Tle.EpochUtc).TotalDays) <= SatIdentifier.MaxTleAgeDays)
            && AutoTx(s.NoradId) is not null).ToList();
    }

    /// <summary>Cambiata una scelta: la coda si rifà subito.</summary>
    private void AutoChanged()
    {
        _autoPool = null;
        _autoDirty = true;
    }

    /// <summary>I preferiti in catalogo, senza il satellite di prova.</summary>
    private IEnumerable<TrackedSatellite> AutoFavorites() =>
        _set.Favorites.Distinct().Where(id => id != TestSatellite.NoradId).Select(id => _catalog.Find(id)).OfType<TrackedSatellite>();

    /// <summary>La finestra fissa in uso; null con A TURNO acceso o se non c'è una scelta valida.</summary>
    private FixedWindow? AutoWindow() => _set.AutoTurns ? null : WindowFrom(_set.AutoWindowId);

    /// <summary>La finestra con quel satellite al bordo inferiore, spostata quanto basta perché nessuno cada sulla riga al centro.</summary>
    private FixedWindow? WindowFrom(int norad)
    {
        if (AutoFavorites().All(s => s.NoradId != norad) || AutoTx(norad)?.DownlinkHz is not double low) return null;
        var mine = DownlinkBand.All.Where(b => _set.AutoBands.Contains(b.Code)).ToList();
        var others = AutoPool().Select(s => s.NoradId).Where(id => id != norad && !_set.AutoExcluded.Contains(id))
            .Select(id => (IReadOnlyList<double>)_tx.ForSatellite(id).Where(x => x.IsActive).Select(x => x.DownlinkHz ?? 0)
                .Where(hz => mine.Count == 0 || mine.Any(b => hz >= b.LowHz && hz <= b.HighHz)).ToList()).ToList();
        return FixedWindow.From(low, others, AutoRate, MeasuredBand());
    }

    private void ShowWindowButton() => AutoWindowButton.Classes.Set("on", AutoWindow() is not null);

    private const int MaxRows = 150;                           // con tutta la banda sono circa 1400 passaggi al giorno

    private void FillAutoRows()
    {
        _autoRows.Clear();
        var next = _autoQueue.Where(p => !AutoSkipped(p)).Take(MaxRows).ToList();
        var all = _autoRuns.Select(r => r.Item).Concat(next).ToList();
        bool window = AutoWindow() is not null;
        var rows = all.Select(p => (Pass: p, Out: false)).ToList();
        if (window) rows = [.. rows.Take(_autoRuns.Count), .. rows.Skip(_autoRuns.Count).Concat(_autoOut.Where(p => p.Pass.Los > Now).Select(p => (Pass: p, Out: true)))
                                                              .OrderBy(x => x.Pass.Pass.Aos).Take(MaxRows)];
        foreach (var (p, outside) in rows)
        {
            if (outside)
            {
                _autoRows.Add(new AutoRow(p, _set.UseLocalTime, Palette.Dim, "", [], outside: true));
                _autoRows[^1].Update(Now);
                continue;
            }
            var with = AutoPlan.Together(p, all);
            string how = with.Count == 0 ? "" : window || ListenWindow.Groups([.. with, p], AutoRate).Count == 1 ? "insieme" : "a turno";
            var run = _autoRuns.FirstOrDefault(r => r.Item == p);
            _autoRows.Add(new AutoRow(p, _set.UseLocalTime, run is null ? Palette.Text : OnAir(run) ? Palette.Red : AutoRow.Waiting,
                                      how, with.Select(w => w.Pass.Satellite.Name).ToList()));
            _autoRows[^1].Update(Now);
        }
        AutoQueueEmpty.IsVisible = _autoRows.Count == 0;
    }

    private bool AutoSkipped(AutoPass p) =>
        p.Pass.Satellite.NoradId is var id && (_autoRuns.Any(r => r.Sat.NoradId == id && p.Pass.Aos < r.Pass.Los)
                                               || _autoDone.TryGetValue(id, out var los) && p.Pass.Aos < los);

    // ---- ascolto

    /// <summary>Con l'ora spostata un ricevitore vero ascolterebbe il satellite nel posto sbagliato.</summary>
    private bool AutoTimeOff => _offset != TimeSpan.Zero && _set.SdrSource != "Sim";

    /// <summary>Cosa impedisce di prendere l'SDR adesso; null se è libero.</summary>
    private string? AutoBusy() =>
        _replay is not null ? "riascolto in corso"
        : _rec is not null ? "registrazione in corso"
        : _idOn ? "Identifica in corso"
        : _noise is not null ? "Noise Meter in corso"
        : _bandTest ? "misura della banda in corso"
        : _dec is Ft4Decoder && _ftTx is not null ? "FT4 in trasmissione"
        : _apTx is not null && (_apTx.Active || _apSent.Count > 0 && DateTime.UtcNow - _apSent[^1].End < TimeSpan.FromMinutes(5)) ? "terminale APRS in uso"
        : AutoTimeOff ? "tempo simulato: premi «Ora»" : null;

    /// <summary>Ogni mezzo secondo.</summary>
    private void AutoTick(DateTime t)
    {
        if (_autoInTick) return;                               // avviando e fermando l'SDR si ripassa di qui
        _autoInTick = true;
        try
        {
            // finito un passaggio non ascoltato: può essersi liberato il posto per uno che gli si sovrapponeva
            if (_autoQueue.RemoveAll(p => p.Pass.Los <= t.AddSeconds(30)) > 0) _autoDirty = true;
            var window = _autoWindow = AutoWindow();
            AutoPlanRefresh(t);
            if (_auto is not null && (AutoTimeOff || _autoRuns.Any(r => t < r.Start.AddSeconds(-2)))) EndAuto("ora spostata");
            foreach (var r in _autoRuns.Where(r => t >= r.Pass.Los).ToList()) EndRun(r, "LOS");
            if (_auto is not null && _autoRuns.Count == 0) EndSession();

            string wait = "";
            var due = _set.AutoListen ? _autoQueue.Where(p => p.Pass.Aos <= t && !AutoSkipped(p)).ToList() : [];
            if (window is not null) due = due.Where(p => window.Hears(p.Tx.DownlinkHz ?? 0)).ToList();
            else if (!_set.AutoTurns) due = _autoRuns.Count > 0 ? [] : due.Take(1).ToList();
            if (due.Count > 0 && _auto is null)
            {
                if (AutoBusy() is { } why) wait = why;
                else if (DateTime.UtcNow < _autoRetry) wait = _autoNote;
                else StartSession(due[0], t);
            }
            if (_auto is { } session)
            {
                // cambiata a metà ascolto: subito, a meno che non tagli fuori un passaggio già cominciato
                if (session.Turns.Fixed != window && (window is null || _autoRuns.All(r => window.Hears(r.Tx.DownlinkHz ?? 0)))) session.Turns.Fixed = window;
                foreach (var p in due) AddRun(p, t);
                session.Turn = session.Turns.Update(_autoRuns.Select(r => r.Item).ToList(), t);
                ShowRun();
                CheckMedia();
                SdrFollow();
            }
            ShowAuto(t, wait);
        }
        finally { _autoInTick = false; }
    }

    /// <summary>Prende l'SDR, accendendolo se serve. Il primo passaggio fa da bersaglio finché non c'è il turno.</summary>
    private void StartSession(AutoPass first, DateTime t)
    {
        bool terra = _set.SdrTerra, started = false, opened = false;
        _autoRun = new AutoRun(first, t);                      // da qui l'SDR segue il passaggio
        if (terra) SetTerra(false);
        string? err = null;
        try
        {
            Directory.CreateDirectory(_set.AutoFolderPath);
            if (FreeGb(_set.AutoFolderPath) < 1) err = "disco quasi pieno";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { err = ex.Message; }
        if (err is null && _sdr is null)
        {
            started = true;
            opened = !_set.SdrPanel;
            if (opened) SdrToggle.IsChecked = true;
            else StartSdr();
            if (_sdr is null) err = StatusText.Text ?? "SDR non disponibile";
        }
        if (err is not null || _sdr is not { } rx)
        {
            _autoRun = null;
            _autoNote = err ?? "SDR non disponibile";
            _autoRetry = DateTime.UtcNow.AddSeconds(30);
            if (opened) SdrToggle.IsChecked = false;
            if (terra) SetTerra(true);
            return;
        }
        _autoNote = "";
        rx.HoldDecoder = true;
        _auto = new AutoSession(new TurnScheduler(rx.Source.SampleRate)) { Terra = terra, StartedSdr = started, OpenedPanel = opened };
    }

    private void AddRun(AutoPass p, DateTime t)
    {
        if (_sdr is not { } rx) return;
        _autoRuns.Add(new AutoRun(p, t)
        {
            Waterfall = new PassWaterfall(rx.ZoomRate, t, p.Pass.Los),
            // il suffisso la distingue dalla registrazione I/Q
            Stem = Path.Combine(_set.AutoFolderPath, $"{t:yyyyMMdd_HHmmss}Z_{SafeName(p.Pass.Satellite.Name)}_{p.Tx.DownlinkHz / 1000:0}kHz_auto"),
        });
        _autoDirty = true;
        StatusText.Text = $"Ascolto automatico: {p.Pass.Satellite.Name}, {p.Tx.Label}";
    }

    /// <summary>Nel pannello SDR si vede e si sente il più alto fra quelli in ascolto adesso, prima i preferiti.</summary>
    private void ShowRun()
    {
        var on = _autoRuns.Where(OnAir).ToList();
        string key = string.Join("|", on.Select(r => r.Stem));
        var best = on.MaxBy(r => r.Pass.MaxElDeg + (_set.Favorites.Contains(r.Sat.NoradId) ? 1000 : 0));
        if (best is not null && best != _autoRun)
        {
            _autoRun = best;
            _sdrModeTx = null;
        }
        if (key == _autoShown) return;
        _autoShown = key;
        FillAutoRows();
    }

    private bool OnAir(AutoRun r) => _auto?.Turn?.Passes.Contains(r.Item) == true;

    /// <summary>Ogni 50 ms: centro dell'SDR del turno, canali aperti e correzione Doppler di ognuno.</summary>
    private void AutoTune(SdrReceiver rx)
    {
        if (_auto?.Turn is not { } turn) return;
        double since = (DateTime.UtcNow - _sdrRetuned).TotalSeconds;
        if (rx.Source.CenterHz != turn.CentreHz)
        {
            CloseChannels(rx);
            if (since < 0.5) return;                           // mai due risintonie ravvicinate: l'R2 si blocca
            rx.Source.SetCenter(turn.CentreHz);
            _sdrRetuned = DateTime.UtcNow;
            _sdrNominal = 0;
            Waterfall.Clear();
            return;
        }
        if (since < 0.3) return;                               // in arrivo ci sono ancora campioni del centro di prima
        bool changed = false;
        foreach (var r in _autoRuns)
        {
            if (!OnAir(r))
            {
                changed |= r.Channel is not null;
                r.Channel = null;
                continue;
            }
            if (SatTarget(r.Sat, r.Tx, auto: true) is not { } target) continue;
            if (r.Channel is null)
            {
                if (r.FirstAir is null) OpenMedia(r, rx, target);
                r.Channel = OpenChannel(r, rx);
                changed = true;
            }
            r.Channel.OffsetHz = target.RxHz - turn.CentreHz;
        }
        if (changed) rx.Channels = _autoRuns.Select(r => r.Channel).OfType<PassChannel>().ToArray();
    }

    private void CloseChannels(SdrReceiver rx)
    {
        if (rx.Channels.Count > 0) rx.Channels = [];
        foreach (var r in _autoRuns) r.Channel = null;
    }

    private PassChannel OpenChannel(AutoRun r, SdrReceiver rx)
    {
        var (wf, off, first, rate) = (r.Waterfall!, _offset, r.FirstAir!.Value, rx.ZoomRate);
        bool resume = true;
        return new PassChannel(rx, (iq, refHz) =>
        {
            var utc = DateTime.UtcNow + off;
            if (resume)
            {
                // dopo una pausa: silenzio al suo posto, così la durata dei file resta quella vera
                resume = false;
                wf.Resume();
                double s = (utc - first).TotalSeconds;
                if (s > 1)
                {
                    r.Recorder?.FillTo((long)(s * rate));
                    r.Audio?.FillTo((long)(s * 48000));
                }
            }
            wf.Process(iq, utc);
            r.Recorder?.Process(iq, refHz);
            r.Demod?.Process(iq);
        });
    }

    /// <summary>Audio e I/Q, se richiesti, dal primo momento in cui il satellite è in ascolto.</summary>
    private void OpenMedia(AutoRun r, SdrReceiver rx, SdrTarget target)
    {
        var now = Now;
        r.FirstAir = now;
        // con tutta la banda sarebbero oltre 100 GB al giorno
        if (!_set.Favorites.Contains(r.Sat.NoradId)) return;
        if (_set.AutoAudio)
        {
            try
            {
                var wav = r.Audio = new MonoWavWriter(r.Stem + "_audio.wav", 48000);
                r.Demod = new Demodulator(rx.ZoomRate, 48000) { Volume = 0.5f };
                r.Demod.SetMode(ToDemod(target.Mode));
                r.Demod.Audio += m => wav.Write(m.Span);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _autoNote = "audio: " + ex.Message; }
        }
        if (!_set.AutoIq) return;
        if (FreeGb(_set.RecordFolderPath) < 2) { _autoNote = "I/Q: meno di 2 GB liberi"; return; }
        try
        {
            r.Recorder = new IqRecorder(new IqRecording
            {
                WavPath = Path.Combine(_set.RecordFolderPath, $"{now:yyyyMMdd_HHmmss}Z_{SafeName(r.Sat.Name)}_{target.NominalHz / 1000:0}kHz.wav"),
                Satellite = r.Sat.Name, NoradId = r.Sat.NoradId, TleLine1 = r.Sat.Tle.Line1, TleLine2 = r.Sat.Tle.Line2,
                TransmitterUuid = r.Tx.Uuid, Transmitter = r.Tx.Label, NominalHz = target.NominalHz, Mode = target.Mode.ToString(),
                StartUtc = now, SampleRate = rx.ZoomRate, Source = rx.Source.Name,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { _autoNote = "I/Q: " + ex.Message; }
    }

    private void CheckMedia()
    {
        var open = _autoRuns.Where(r => r.Recorder is not null).ToList();
        if (open.Count == 0) return;
        bool full = FreeGb(_set.RecordFolderPath) < 1;
        foreach (var r in open.Where(r => full || r.Recorder!.Error is not null))
        {
            _autoNote = "I/Q: " + (r.Recorder!.Error ?? "disco quasi pieno");
            r.Recorder.Dispose();
            r.Recorder = null;
            RefreshRecordings();
        }
    }

    /// <summary>Interrompe tutto salvando quello che c'è, e rimette l'SDR com'era.</summary>
    private void EndAuto(string why, bool sdrStopping = false)
    {
        if (_auto is null) return;
        foreach (var r in _autoRuns.ToList()) EndRun(r, why);
        EndSession(sdrStopping);
    }

    private void EndRun(AutoRun r, string why)
    {
        _autoRuns.Remove(r);
        if (_sdr is { } rx) rx.Channels = _autoRuns.Select(k => k.Channel).OfType<PassChannel>().ToArray();
        _sim?.SetSignal("sat" + r.Sat.NoradId, 0, 0);
        _autoDone[r.Sat.NoradId] = r.Pass.Los;
        r.Audio?.Dispose();
        if (r.Recorder is { } rec)
        {
            rec.Dispose();
            RefreshRecordings();
        }
        SaveAuto(r, why);
        _autoDirty = true;
    }

    private void EndSession(bool sdrStopping = false)
    {
        if (_auto is not { } a) return;
        _auto = null;
        _autoRun = null;
        _autoShown = "";
        if (_sdr is { } rx)
        {
            rx.Channels = [];
            rx.HoldDecoder = false;
        }
        if (!sdrStopping)
        {
            if (a.StartedSdr) StopSdr();
            if (a.OpenedPanel) SdrToggle.IsChecked = false;
        }
        if (a.Terra) SetTerra(true);
        _sdrModeTx = null;
        SdrFollow();
        FillAutoRows();
    }

    private void SaveAuto(AutoRun run, string why)
    {
        var wf = run.Waterfall!;
        var rows = wf.Snapshot();
        double heard = rows.Count(r => r is not null) * wf.RowS;
        if (heard < 20)
        {
            StatusText.Text = $"Ascolto automatico: {run.Sat.Name}, troppo breve per salvarlo ({why})";
            try { if (run.Audio is not null) File.Delete(run.Stem + "_audio.wav"); }
            catch (IOException) { }
            return;
        }
        double Doppl(int row) => run.Sat.Compute(wf.StartUtc.AddSeconds((row + 0.5) * wf.RowS), _set.Qth) is { } st
            ? Doppler.Downlink(run.Tx.DownlinkHz ?? 0, st.Look.RangeRateKmS) - (run.Tx.DownlinkHz ?? 0) : 0;
        var (db, hz) = PassWaterfall.CentreTrace(rows, wf.BinHz, dopplerHz: Doppl);
        int packets = PassWaterfall.CentrePackets(rows, wf.BinHz, Doppl);
        var rec = new PassRecord
        {
            PngPath = run.Stem + ".png", Satellite = run.Sat.Name, NoradId = run.Sat.NoradId, Transmitter = run.Tx.Label,
            NominalHz = run.Tx.DownlinkHz ?? 0, Mode = run.Tx.Mode ?? "", StartUtc = wf.StartUtc,
            EndUtc = wf.StartUtc.AddSeconds(rows.Length * wf.RowS), AosUtc = run.Pass.Aos, TcaUtc = run.Pass.Tca, LosUtc = run.Pass.Los,
            MaxElDeg = run.Pass.MaxElDeg, TraceDb = Math.Round(db, 2), TraceHz = Math.Round(hz), Packets = packets, HeardS = Math.Round(heard),
        };
        // in ombra un satellite con le batterie guaste è spento: quel tempo non dice se è muto
        double lit = heard;
        if (_set.SunOnly.Contains(rec.NoradId))
        {
            var light = PassLight.Of(run.Pass);
            lit = rows.Where((r, i) => r is not null && !light.IsDark(wf.StartUtc.AddSeconds((i + 0.5) * wf.RowS))).Count() * wf.RowS;
        }
        _heard.Add(rec.NoradId, rec.Heard, rec.MaxElDeg, lit, rec.EndUtc);
        if (!rec.Heard && !_set.AutoSaveAll && !_set.Favorites.Contains(rec.NoradId))
        {
            StatusText.Text = $"Ascolto automatico: {run.Sat.Name}, nessun segnale ({why})";
            return;
        }
        try
        {
            var qth = _set.Qth;
            PassImage.Save(rec.PngPath, rec, rows, wf.Columns, wf.BinHz, wf.RowS, _set.Callsign.Trim(), u => run.Sat.Elevation(u, qth));
            rec.Save();
            StatusText.Text = $"Ascolto automatico: salvato {run.Sat.Name} ({why})" + (run.Audio?.Error is { } e ? ", audio incompleto: " + e : "");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ascolto automatico: immagine non salvata, " + ex.Message;
            return;
        }
        _savedRows.Insert(0, new SavedPassRow(rec, _set.UseLocalTime));
        AutoSavedEmpty.IsVisible = false;
    }

    // ---- scheda

    private void ShowAuto(DateTime t, string wait = "")
    {
        TabAuto.Classes.Set("rec", _autoRun is not null);
        if (!AutoBody.IsVisible) return;
        static string Mmss(TimeSpan d) => d.TotalHours >= 1 ? $"{(int)d.TotalHours} h {d.Minutes:00} m" : $"{(int)d.TotalMinutes}:{d.Seconds:00}";
        (string text, IBrush brush) = _autoRun is { } a
            ? ((_autoRuns.Count > 1 ? (_autoRuns.All(OnAir) || _auto!.Turns.Fixed is not null ? "" : $"turno {Mmss(_auto!.Turn!.End > t ? _auto.Turn.End - t : TimeSpan.Zero)} · ")
                    + OnAirNames()
                    : $"{a.Sat.Name} · {Mmss(t - a.Start)} di {Mmss(a.Pass.Los - a.Start)}") + (_autoNote.Length > 0 ? " · " + _autoNote : ""), Palette.Red)
            : !_set.AutoListen ? ("spento", Palette.Dim)
            : wait.Length > 0 ? ("in attesa: " + wait, Palette.Text)
            : _autoQueue.FirstOrDefault(p => p.Pass.Aos > t && !AutoSkipped(p)) is { } n
                ? ($"{n.Pass.Satellite.Name} fra {Mmss(n.Pass.Aos - t)}", Palette.Green)
                : (_autoPlanning ? "calcolo…" : "nessun passaggio nelle 24 ore", Palette.Dim);
        AutoStatus.Text = text;
        // che cosa riceve l'SDR, e quanti passano adesso senza essere ricevuti
        string range = "";
        if (AutoWindow() is { } w)
        {
            int inside = Math.Max(_autoRuns.Count, _autoQueue.Count(p => p.Pass.Aos <= t && p.Pass.Los > t)), beyond = _autoOut.Count(p => p.Pass.Aos <= t && p.Pass.Los > t);
            range = $"Ricevo {(w.LowHz / 1e6).ToString("0.000", It)}–{(w.HighHz / 1e6).ToString("0.000", It)} MHz · in vista adesso {inside} dentro, {beyond} fuori (in grigio)";
        }
        AutoRange.Text = range;
        AutoBody.RowDefinitions[1].Height = new GridLength(range.Length > 0 ? 22 : 8);
        AutoStatus.Foreground = brush;
        ToolTip.SetTip(AutoStatus, text);
        // passaggi finiti, o iniziati e ormai troppo corti
        for (int i = _autoRows.Count - 1; i >= 0; i--)
            if (_autoRows[i].Item.Pass.Los <= t) _autoRows.RemoveAt(i);
            else _autoRows[i].Update(t);
        AutoAosHead.Text = _set.UseLocalTime ? "AOS loc." : "AOS UTC";
        AutoQueueEmpty.IsVisible = _autoRows.Count == 0;
    }

    /// <summary>I primi tre, da quello che si vede nella cascata, e quanti altri.</summary>
    private string OnAirNames()
    {
        var on = _autoRuns.Where(OnAir).OrderBy(r => r == _autoRun ? 0 : 1).ThenByDescending(r => r.Pass.MaxElDeg).Select(r => r.Sat.Name).ToList();
        return on.Count <= 3 ? string.Join(" + ", on) : $"{on.Count} insieme: {string.Join(" + ", on.Take(3))} + altri {on.Count - 3}";
    }

    private void OnAutoToggle(object? sender, RoutedEventArgs e)
    {
        if (_autoUpdating || !_ready) return;
        _set.AutoListen = AutoToggle.IsChecked == true;
        StayAwake(_set.AutoListen);
        _autoRetry = DateTime.MinValue;
        if (_set.AutoListen) _autoDone.Clear();                // riacceso: anche il passaggio interrotto prima
        else EndAuto("fermato");
        FillAutoRows();
        Tick();
    }

    private void OnAutoOption(object? sender, RoutedEventArgs e)
    {
        if (_autoUpdating || !_ready) return;
        _set.AutoIq = AutoIqToggle.IsChecked == true;
        _set.AutoAudio = AutoAudioToggle.IsChecked == true;
        if (_set.AutoTurns == (AutoTurnToggle.IsChecked == true)) return;
        _set.AutoTurns = AutoTurnToggle.IsChecked == true;
        ShowWindowButton();
        _autoDirty = true;
        Tick();
    }

    private void OnAutoEl(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string s }) return;
        _set.AutoMinElDeg = Math.Clamp(_set.AutoMinElDeg + 5 * int.Parse(s, It), 0, 80);
        AutoElText.Text = $"{_set.AutoMinElDeg}°";
        _autoDirty = true;
        Tick();
    }

    private readonly List<(DownlinkBand Band, TextBlock Count)> _autoBandRows = [];

    /// <summary>Un tasto per banda, come in FILTRA; quelle oltre il campo dell'SDR non ci sono.</summary>
    private void InitAutoBands()
    {
        foreach (var b in DownlinkBand.All.Where(b => b.LowHz < AutoMaxHz))
        {
            var toggle = new Avalonia.Controls.Primitives.ToggleButton
            {
                Content = b.Code, Width = 72, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                IsChecked = _set.AutoBands.Contains(b.Code),
            };
            toggle.Classes.Add("pill");
            toggle.Classes.Add("small");
            toggle.IsCheckedChanged += (_, _) =>
            {
                _set.AutoBands.RemoveAll(c => c == b.Code);
                if (toggle.IsChecked == true) _set.AutoBands.Add(b.Code);
                AutoBandButton.Classes.Set("on", _set.AutoBands.Count > 0);
                AutoChanged();
                Tick();
            };
            var range = new TextBlock { Text = b.HighHz > AutoMaxHz ? "1–1,75 GHz" : b.Range, Margin = new Avalonia.Thickness(12, 0, 0, 0) };
            var count = new TextBlock { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
            range.Classes.Add("label");
            count.Classes.Add("label");
            Grid.SetColumn(range, 1);
            Grid.SetColumn(count, 2);
            AutoBandRows.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("72,*,76"), Children = { toggle, range, count } });
            _autoBandRows.Add((b, count));
        }
        AutoBandButton.Classes.Set("on", _set.AutoBands.Count > 0);
    }

    private void OnAutoBandsOpened(object? sender, EventArgs e)
    {
        foreach (var (band, count) in _autoBandRows)
        {
            int n = (_set.AutoFavoritesOnly ? AutoFavorites() : _catalog.Satellites).Select(s => s.NoradId).Count(id => id != TestSatellite.NoradId
                && AutoPlan.PickTx(_tx.ForSatellite(id), null, AutoMinHz, AutoMaxHz, [band.Code]) is not null);
            count.Text = n == 1 ? "1 satellite" : $"{n} satelliti";
        }
    }

    /// <summary>I preferiti ricevibili in ordine di frequenza: quello scelto sta al bordo inferiore, in verde chi si riceve con lui.</summary>
    private void OnAutoWindowOpened(object? sender, EventArgs e)
    {
        AutoWindowRows.Children.Clear();
        var w = WindowFrom(_set.AutoWindowId);
        var pool = AutoPool().Where(s => !_set.AutoExcluded.Contains(s.NoradId)).ToList();
        int heard = w is null ? 0 : pool.Count(s => AutoTx(s.NoradId, w) is not null);
        var sats = AutoFavorites().Select(s => (Id: s.NoradId, s.Name, Tx: AutoTx(s.NoradId))).Where(x => x.Tx is not null)
            .Select(x => (x.Id, x.Name, Tx: (w is null ? null : AutoTx(x.Id, w)) ?? x.Tx!)).OrderBy(x => x.Tx.DownlinkHz).ToList();
        AddRow(0, "Nessuna: solo il passaggio più alto", "", Palette.Text);
        foreach (var (id, name, tx) in sats)
        {
            bool skipped = _set.AutoExcluded.Contains(id), inside = !skipped && w?.Hears(tx.DownlinkHz ?? 0) == true;
            AddRow(id, name, skipped ? "escluso" : (tx.DownlinkHz!.Value / 1e6).ToString("0.000", It) + " " + tx.Mode, inside ? Palette.Green : Palette.Dim);
        }
        ShowRates();
        ShowBand();
        AutoWindowText.Text = w is null ? "Un solo passaggio per volta."
            : $"{(w.LowHz / 1e6).ToString("0.000", It)}–{(w.HighHz / 1e6).ToString("0.000", It)} MHz, SDR a {(w.CentreHz / 1e6).ToString("0.000", It)}: "
              + $"{heard} satelliti su {pool.Count}" + (_set.AutoTurns ? ". Non in uso: A TURNO è acceso" : "");

        void AddRow(int id, string name, string freq, IBrush brush)
        {
            var label = new TextBlock { Text = name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = brush };
            var right = new TextBlock { Text = freq, FontSize = 12, Foreground = brush };
            var box = new CheckBox { IsChecked = id == (w is null ? 0 : _set.AutoWindowId), IsHitTestVisible = false, Focusable = false };
            if (this.TryFindResource("GsCheck", out var theme) && theme is Avalonia.Styling.ControlTheme ct) box.Theme = ct;
            Grid.SetColumn(label, 1);
            Grid.SetColumn(right, 2);
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("24,*,Auto"), Margin = new Avalonia.Thickness(0, 0, 14, 0),
                Background = Brushes.Transparent, Children = { box, label, right },
            };
            row.Tapped += (_, _) =>
            {
                _set.AutoWindowId = id;
                if (id != 0) AutoTurnToggle.IsChecked = false;
                ShowWindowButton();
                _autoDirty = true;
                Tick();
                OnAutoWindowOpened(null, EventArgs.Empty);
            };
            AutoWindowRows.Children.Add(row);
        }
    }

    /// <summary>Le velocità dell'SDR, da cambiare senza passare dalle Impostazioni.</summary>
    private void ShowRates()
    {
        AutoRatePills.Children.Clear();
        IReadOnlyList<int> rates = _sdr?.Source is AirspySource a ? a.SampleRates.Select(x => (int)x).ToList()
            : _set.SdrSource == "RtlSdr" ? RtlSdrSource.SampleRates
            : _set.SdrSampleRate is 3_000_000 or 6_000_000 ? [3_000_000, 6_000_000] : [2_500_000, 10_000_000];
        foreach (int rate in rates)
        {
            var b = new Button { Content = Rate(rate), MinWidth = 72, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
            b.Classes.Add("pill");
            b.Classes.Add("small");
            b.Classes.Set("on", rate == (int)AutoRate);
            b.Click += (_, _) =>
            {
                if (rate == (int)AutoRate) return;
                if (_sdr is not null && _auto is null && AutoBusy() is { } why) { StatusText.Text = "Campioni I/Q non cambiati: " + why; return; }
                _set.SdrRate = rate;
                if (_set.Save() is string err) StatusText.Text = "Impostazioni non salvate: " + err;
                RestartSdr();
                Tick();
                OnAutoWindowOpened(null, EventArgs.Empty);
            };
            AutoRatePills.Children.Add(b);
        }
    }

    // ---- satelliti da ascoltare

    private enum SatView { All, Mute, Excluded }
    private SatView _satView;

    private void OnAutoSatsOpened(object? sender, EventArgs e)
    {
        AutoSearch.Text = "";
        _satView = SatView.All;
        FillSats();
    }

    private void OnAutoSearch(object? sender, TextChangedEventArgs e) => FillSats();

    /// <summary>Tutta la banda o solo i preferiti.</summary>
    private void OnAutoScope(object? sender, RoutedEventArgs e)
    {
        _set.AutoFavoritesOnly = sender == AutoScopeFav;
        AutoChanged();
        FillSats();
        Tick();
    }

    private void OnAutoSaveAll(object? sender, RoutedEventArgs e)
    {
        _set.AutoSaveAll = !_set.AutoSaveAll;
        FillSats();
    }

    private void OnAutoSatView(object? sender, RoutedEventArgs e)
    {
        var v = sender == AutoViewMute ? SatView.Mute : SatView.Excluded;
        _satView = _satView == v ? SatView.All : v;
        FillSats();
    }

    /// <summary>Esclude tutti i muti, o riammette tutti gli esclusi: quelli elencati in quel momento.</summary>
    private void OnAutoSatBulk(object? sender, RoutedEventArgs e)
    {
        var ids = ListedSats().Select(s => s.NoradId).ToList();
        if (_satView == SatView.Mute) _set.AutoExcluded.AddRange(ids.Except(_set.AutoExcluded).ToList());
        else if (_satView == SatView.Excluded) _set.AutoExcluded.RemoveAll(ids.Contains);
        _autoDirty = true;
        FillSats();
    }

    private bool Muted(TrackedSatellite s) => _heard.IsMute(s.NoradId) && !_set.AutoExcluded.Contains(s.NoradId);

    private List<TrackedSatellite> ListedSats()
    {
        string find = (AutoSearch.Text ?? "").Trim();
        return AutoPool().Where(s => _satView switch { SatView.Mute => Muted(s), SatView.Excluded => _set.AutoExcluded.Contains(s.NoradId), _ => true })
            .Where(s => find.Length == 0 || s.Name.Contains(find, StringComparison.CurrentCultureIgnoreCase) || s.NoradId.ToString(It).StartsWith(find))
            .OrderBy(s => _set.Favorites.Contains(s.NoradId) ? 0 : 1).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private void FillSats()
    {
        var window = AutoWindow();
        var pool = AutoPool();
        AutoScopeAll.Classes.Set("on", !_set.AutoFavoritesOnly);
        AutoScopeFav.Classes.Set("on", _set.AutoFavoritesOnly);
        AutoSaveAllButton.Classes.Set("on", _set.AutoSaveAll);
        AutoViewMute.Classes.Set("on", _satView == SatView.Mute);
        AutoViewOut.Classes.Set("on", _satView == SatView.Excluded);
        var list = ListedSats();
        AutoSatRows.Children.Clear();
        foreach (var sat in list) AutoSatRows.Children.Add(SatRow(sat, window));
        AutoSatEmpty.IsVisible = list.Count == 0;
        AutoSatEmpty.Text = _satView switch
        {
            SatView.Mute => $"Nessuno: è muto chi non dà segnali in {ListenLog.MutePasses} passaggi.", SatView.Excluded => "Nessun satellite escluso.", _ => "Nessun satellite.",
        };
        AutoSatBulk.IsVisible = _satView != SatView.All && list.Count > 0;
        AutoSatBulk.Content = _satView == SatView.Mute ? $"ESCLUDI TUTTI ({list.Count})" : $"RIAMMETTI TUTTI ({list.Count})";
        SatCounts(pool, window);
    }

    private void SatCounts(List<TrackedSatellite> pool, FixedWindow? window)
    {
        int excluded = pool.Count(s => _set.AutoExcluded.Contains(s.NoradId));
        int outside = window is null ? 0 : pool.Count(s => !_set.AutoExcluded.Contains(s.NoradId) && AutoTx(s.NoradId, window) is null);
        AutoSatCount.Text = $"{pool.Count - excluded - outside} da ascoltare · {pool.Count(Muted)} muti · {excluded} esclusi" + (outside > 0 ? $" · {outside} fuori finestra" : "");
    }

    private Grid SatRow(TrackedSatellite sat, FixedWindow? window)
    {
        int id = sat.NoradId;
        var tx = AutoTx(id, window);
        var log = _heard.Of(id);
        var name = new TextBlock
        {
            Text = sat.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = _set.Favorites.Contains(id) ? Palette.Green : Palette.Text,
        };
        var freq = new TextBlock
        {
            Text = tx is null ? (window is not null && AutoTx(id) is not null ? "fuori finestra" : _set.AutoBands.Count > 0 ? "non in queste bande" : "non ricevibile")
                : (tx.DownlinkHz!.Value / 1e6).ToString("0.000", It) + " " + tx.Mode,
            FontSize = 12, Foreground = Palette.Dim, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
        };
        var seen = new TextBlock
        {
            Text = log is null ? "—" : $"{log.Heard}/{log.Passes}", FontSize = 12, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Foreground = log?.Heard > 0 ? Palette.Green : _heard.IsMute(id) ? Palette.Red : Palette.Dim,
        };
        var box = new CheckBox { IsChecked = tx is not null && !_set.AutoExcluded.Contains(id), IsEnabled = tx is not null };
        if (this.TryFindResource("GsCheck", out var theme) && theme is Avalonia.Styling.ControlTheme ct) box.Theme = ct;
        box.IsCheckedChanged += (_, _) =>
        {
            _set.AutoExcluded.Remove(id);
            if (box.IsChecked != true) _set.AutoExcluded.Add(id);
            _autoDirty = true;
            SatCounts(AutoPool(), AutoWindow());
        };
        Grid.SetColumn(name, 1);
        Grid.SetColumn(freq, 2);
        Grid.SetColumn(seen, 3);
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("24,*,Auto,44"), Margin = new Avalonia.Thickness(0, 0, 14, 0),
            Background = Brushes.Transparent, Children = { box, name, freq, seen },
        };
        ToolTip.SetTip(row, $"{sat.Name} · NORAD {id}" + (tx is null ? "" : "\n" + tx.Label) + (log is null ? "\nMai ascoltato"
            : $"\nSegnale in {log.Heard} passaggi su {log.Passes}" + (log.LastHeardUtc is { } last ? $", l'ultimo il {last:dd/MM/yyyy HH:mm} UTC" : "")));
        row.Tapped += (_, e) => { if (box.IsEnabled && (e.Source == row || e.Source == name || e.Source == freq || e.Source == seen)) box.IsChecked = box.IsChecked != true; };
        return row;
    }

    private void RefreshSaved()
    {
        _savedRows.Clear();
        foreach (var r in PassRecord.List(_set.AutoFolderPath)) _savedRows.Add(new SavedPassRow(r, _set.UseLocalTime));
        AutoSavedEmpty.IsVisible = _savedRows.Count == 0;
    }

    private static void OpenPath(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    private void OnAutoFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_set.AutoFolderPath);
            OpenPath(_set.AutoFolderPath);
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void OnSavedDouble(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if ((e.Source as Avalonia.Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        if (AutoSaved.SelectedItem is not SavedPassRow r) return;
        try { OpenPath(r.Rec.PngPath); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private long _savedDeletedAt = long.MinValue / 2;

    /// <summary>Cestino della riga: immagine, dati ed eventuale audio nel Cestino di Windows.</summary>
    private void OnSavedDelete(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as Control)?.DataContext is not SavedPassRow row || Environment.TickCount64 - _savedDeletedAt < 700) return;
        if (!OperatingSystem.IsWindows()) { StatusText.Text = "Cestino disponibile solo su Windows: usare CARTELLA."; return; }
        nint owner = TryGetPlatformHandle()?.Handle ?? 0;
        string png = row.Rec.PngPath;
        if (!RecycleBin.Send(png, owner)) { StatusText.Text = $"Immagine non cancellata: {row.Name} (file in uso o operazione annullata)."; return; }
        RecycleBin.Send(PassRecord.JsonPath(png), owner);
        RecycleBin.Send(Path.ChangeExtension(png, null) + "_audio.wav", owner);
        _savedDeletedAt = Environment.TickCount64;
        _savedRows.Remove(row);
        AutoSavedEmpty.IsVisible = _savedRows.Count == 0;
        StatusText.Text = $"Nel Cestino di Windows: {row.Name} del {row.Date} {row.Time}";
    }

    /// <summary>Con l'ascolto automatico acceso il PC non si sospende da solo (lo schermo può spegnersi).</summary>
    private static void StayAwake(bool on)
    {
        if (OperatingSystem.IsWindows()) SetThreadExecutionState(on ? 0x80000001u : 0x80000000u);
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
