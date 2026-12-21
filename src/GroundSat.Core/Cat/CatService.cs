// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Cat;

/// <summary>
/// Frequenze (Hz) e modi che la radio deve avere adesso. <paramref name="DialSeq"/> è l'ultima sintonia
/// dalla manopola (<see cref="CatService.Dial"/>) di cui l'obiettivo tiene già conto: finché è più vecchia
/// il servizio non scrive, altrimenti rimetterebbe la frequenza appena cambiata dall'operatore.
/// </summary>
public sealed record CatTarget(long RxHz, long? TxHz, CatMode? RxMode, CatMode? TxMode, int DialSeq = 0);

public sealed class CatOptions
{
    /// <summary>Intervallo fra due cicli (lettura + eventuali scritture).</summary>
    public int IntervalMs { get; init; } = 500;
    /// <summary>Le frequenze si arrotondano a questo passo e si riscrivono solo se cambiano di almeno tanto.</summary>
    public int StepHz { get; init; } = 10;
    /// <summary>Scarto fra RX letto e RX scritto oltre il quale si considera mossa la manopola.</summary>
    public int DialToleranceHz { get; init; } = 50;
    /// <summary>
    /// Solo radio half duplex (IC-7000): il VFO B si scrive solo selezionandolo, e per quell'istante
    /// la radio riceve sul TX e lo mostra. Il TX si riscrive quindi solo quando si è spostato di
    /// almeno tanto (uplink SSB/CW); in FM vale <see cref="HalfDuplexTxStepFmHz"/>.
    /// </summary>
    public int HalfDuplexTxStepHz { get; init; } = 50;
    /// <summary>Come sopra per l'uplink FM, che tollera molto di più.</summary>
    public int HalfDuplexTxStepFmHz { get; init; } = 500;
    /// <summary>Imposta anche i modi (USB/LSB/FM/CW) al cambio di trasmettitore.</summary>
    public bool SetModes { get; init; } = true;
}

/// <summary>
/// Dialogo con la radio in un thread proprio. A ogni ciclo legge l'RX: se differisce da quanto scritto
/// l'operatore ha girato la manopola, e il nuovo valore si pubblica in <see cref="Dial"/> senza
/// sovrascriverlo (l'applicazione ne ricava la nuova frequenza lato satellite). Altrimenti scrive RX
/// e TX quando cambiano di almeno un passo. Con l'IC-7000 il TX (VFO B) non si tocca mentre trasmette.
/// </summary>
public sealed class CatService : IDisposable
{
    private readonly Func<ICatPort> _open;
    private readonly IRadioDriver _drv;
    private readonly CatOptions _opt;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly object _sync = new();
    private volatile bool _quit;
    private CatTarget? _target;
    private long? _rxWritten, _txWritten;
    private CatMode? _rxModeSet, _txModeSet;
    private int _dialSeq;

    public bool Connected { get; private set; }
    public string Status { get; private set; } = "collegamento…";
    /// <summary>Ultimo RX letto dalla radio.</summary>
    public long? RadioRxHz { get; private set; }
    /// <summary>Ultima sintonia dell'operatore (Hz) con numero progressivo: cambia a ogni giro di manopola.</summary>
    public (long Hz, int Seq)? Dial { get; private set; }
    public DateTime LastWriteUtc { get; private set; }

    /// <summary>Oltre questo tempo (s) il PTT acceso dal programma cade da solo.</summary>
    public const double MaxPttS = 10;
    private volatile bool _pttWant, _pttOn, _pttMaybe;   // _pttMaybe: comando di TX mandato, conferma o rilascio non ancora avuti
    private long _pttSince;
    /// <summary>Il PTT è stato comandato e la radio lo ha accettato.</summary>
    public bool PttOn => _pttOn;

    /// <summary>Trasmissione o ricezione: il comando parte subito, dal thread della radio.</summary>
    public void SetPtt(bool on)
    {
        if (on) Interlocked.Exchange(ref _pttSince, Environment.TickCount64);
        _pttWant = on;
        _wake.Set();
    }

    private void Ptt(ICatPort port)
    {
        if (_pttWant && Environment.TickCount64 - Interlocked.Read(ref _pttSince) > MaxPttS * 1000) _pttWant = false;
        bool want = _pttWant;
        if (want == _pttOn && want == _pttMaybe) return;
        _pttMaybe = true;
        _drv.SetPtt(port, want);
        _pttOn = _pttMaybe = want;
    }

    public RadioModel Model => _drv.Model;

    public CatService(Func<ICatPort> open, IRadioDriver driver, CatOptions? options = null)
    {
        _open = open;
        _drv = driver;
        _opt = options ?? new CatOptions();
        _thread = new Thread(Run) { IsBackground = true, Name = "GroundSat CAT" };
        _thread.Start();
    }

    /// <summary>Nuovo obiettivo; null sospende le scritture (la lettura continua).</summary>
    public void SetTarget(CatTarget? t)
    {
        lock (_sync)
        {
            if (t is not null && _target is not null && (t.RxMode != _target.RxMode || t.TxMode != _target.TxMode))
            { _rxModeSet = null; _txModeSet = null; }
            _target = t;
        }
        _wake.Set();
    }

    /// <summary>Riscrive tutto al prossimo ciclo (es. cambio di satellite o di trasmettitore).</summary>
    public void Invalidate()
    {
        lock (_sync) { _rxWritten = null; _txWritten = null; _rxModeSet = null; _txModeSet = null; }
        _wake.Set();
    }

    private long Round(long hz) => _opt.StepHz <= 1 ? hz : (long)Math.Round(hz / (double)_opt.StepHz) * _opt.StepHz;

    private void Run()
    {
        ICatPort? port = null;
        while (!_quit)
        {
            try
            {
                if (port is null || !port.IsOpen)
                {
                    port?.Dispose();
                    port = _open();
                    lock (_sync) { _rxWritten = null; _txWritten = null; _rxModeSet = null; _txModeSet = null; }
                    // il collegamento è caduto con il PTT acceso: prima di tutto si torna in ricezione
                    if (_pttMaybe) { _pttWant = false; _drv.SetPtt(port, false); _pttOn = _pttMaybe = false; }
                    _drv.Init(port);
                    Connected = true;
                    Status = "collegata";
                }
                Ptt(port);
                Cycle(port);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                Connected = false;
                RadioRxHz = null;
                Status = ex switch
                {
                    TimeoutException => "nessuna risposta dalla radio",
                    FileNotFoundException => "porta non trovata (radio spenta o cavo scollegato?)",
                    UnauthorizedAccessException => "porta occupata da un altro programma",
                    _ => ex.Message,
                };
                try { port?.Dispose(); } catch (IOException) { }
                port = null;
                _wake.Reset();
                _wake.Wait(_pttMaybe ? 200 : 3000);   // forse in trasmissione: si riprova subito a tornare in ricezione
                _wake.Reset();
                continue;
            }
            _wake.Wait(_opt.IntervalMs);
            _wake.Reset();
        }
        if (_pttMaybe)
            for (int i = 0; i < 3 && _pttMaybe; i++)
                try
                {
                    if (port is not { IsOpen: true }) port = _open();
                    _drv.SetPtt(port, false);
                    _pttOn = _pttMaybe = false;
                }
                catch (Exception) { }
        try { port?.Dispose(); } catch (IOException) { }
        Connected = false;
    }

    private void Cycle(ICatPort port)
    {
        // half duplex (IC-7000 in split): durante la trasmissione la radio mostra il VFO B, quindi
        // la lettura sembrerebbe un giro di manopola e il VFO B non va toccato: si salta il ciclo
        if (!_drv.FullDuplex && _drv.Transmitting(port) == true)
        {
            Status = "in trasmissione";
            return;
        }
        long? read = _drv.ReadRx(port);
        RadioRxHz = read;

        CatTarget? t;
        long? rxW, txW;
        lock (_sync) { t = _target; rxW = _rxWritten; txW = _txWritten; }

        // manopola: l'RX letto non è più quello che abbiamo scritto
        if (read is long r && rxW is long w && Math.Abs(r - w) > _opt.DialToleranceHz)
        {
            Dial = (r, ++_dialSeq);
            lock (_sync) _rxWritten = r;
            Status = "sintonia dalla radio";
            return; // il nuovo obiettivo arriva dall'applicazione al prossimo giro
        }
        if (t is null) { Status = "collegata, CAT in pausa"; return; }
        if (t.DialSeq < _dialSeq) return;   // l'applicazione non ha ancora visto l'ultima sintonia

        bool wrote = false;
        long rx = Round(t.RxHz);
        CatMode? rxMode = _opt.SetModes ? t.RxMode : null;
        bool rxModeDue = rxMode is not null && _rxModeSet != rxMode;
        if (rxW is null || Math.Abs(rx - rxW.Value) >= _opt.StepHz || rxModeDue)
        {
            _drv.SetRx(port, rx, rxModeDue ? rxMode : null);
            lock (_sync) { _rxWritten = rx; if (rxModeDue) _rxModeSet = rxMode; }
            wrote = true;
        }

        if (t.TxHz is long txHz)
        {
            long tx = Round(txHz);
            CatMode? txMode = _opt.SetModes ? t.TxMode : null;
            bool txModeDue = txMode is not null && _txModeSet != txMode;
            int txStep = _drv.FullDuplex ? _opt.StepHz
                       : Math.Max(_opt.StepHz, t.TxMode == CatMode.Fm ? _opt.HalfDuplexTxStepFmHz : _opt.HalfDuplexTxStepHz);
            if (txW is null || Math.Abs(tx - txW.Value) >= txStep || txModeDue)
            {
                _drv.SetTx(port, tx, txModeDue ? txMode : null);
                lock (_sync) { _txWritten = tx; if (txModeDue) _txModeSet = txMode; }
                wrote = true;
            }
        }
        if (wrote) { LastWriteUtc = DateTime.UtcNow; Status = "collegata, CAT attivo"; }
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        _thread.Join(2500);
        _wake.Dispose();
    }
}
