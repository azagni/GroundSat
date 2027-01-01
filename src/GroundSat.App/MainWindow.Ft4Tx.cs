// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GroundSat.Core.Cat;
using GroundSat.Core.Decoders;
using GroundSat.Core.Geo;
using GroundSat.Core.Log;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

// Trasmissione FT4: tasti, messaggi, PTT e log. Con la sorgente SIM è tutto simulato: né PTT né audio.
public partial class MainWindow
{
    private Ft4Transmitter? _ftTx;
    private volatile Ft4Sequencer? _ftSeq;
    private string _ftTxKey = "";
    private bool _ftUi;
    private string _ftNote = "";
    private DateTime _ftNoteUntil;
    /// <summary>Messaggi trasmessi, mostrati fra quelli ricevuti.</summary>
    private readonly List<DecodedFrame> _ftSent = [];
    private const string FtTxTag = "FT4 TX";

    private static string QsoLog => Path.Combine(AppSettings.Folder, "groundsat_ft4.adi");
    private bool FtSim => _sim is not null && _set.DecoderInput == "SDR";
    private string FtGrid => Maidenhead.FromPoint(_set.QthLat, _set.QthLon, 4).ToUpperInvariant();

    private void InitFtTx()
    {
        _ftUi = true;
        FtLevel.Value = Math.Clamp(_set.FtTxLevelDb, -40, 0);
        FtWaterfall.TxMarkerHz = Math.Clamp(_set.FtTxHz, 200, 2800);
        FtEven.IsChecked = _set.FtTxEven;
        _ftUi = false;
        FtLog.DoubleTapped += (_, _) => { if (FtLog.SelectedItem is FtRow { Frame: { } f }) FtAnswer(f); };
        AppDomain.CurrentDomain.UnhandledException += (_, _) => { try { _ftTx?.Dispose(); } catch (Exception) { } };
        FtSequencer();
        ShowFtTx();
    }

    /// <summary>Sequenza per il nominativo e il locatore attuali: si rifà se cambiano.</summary>
    private Ft4Sequencer FtSequencer()
    {
        string call = _set.Callsign.Trim().ToUpperInvariant();
        if (_ftSeq is { } s && s.MyCall == call && s.MyGrid == FtGrid) return s;
        FtHalt();
        var q = new Ft4Sequencer(call, FtGrid);
        q.Stopped += why => Dispatcher.UIThread.Post(() => FtStopped(q, why));
        _ftSeq = q;
        return q;
    }

    /// <summary>Perché adesso non si può trasmettere; null se si può.</summary>
    private string? FtTxBlock()
    {
        if (_dec is not Ft4Decoder) return "accendi il decoder FT4 (ATTIVO)";
        if (!Ft4Sequencer.ValidStation(_set.Callsign.Trim().ToUpperInvariant(), FtGrid))
            return "serve un nominativo standard in Impostazioni › Stazione";
        if (_autoRun is not null) return "l'SDR sta seguendo un passaggio automatico: spegni AUTO";
        if (FtSim) return null;
        if (Math.Abs(_offset.TotalSeconds) >= 1) return "tempo simulato: premi «Ora»";
        if (_set.FtTxAudio.Length == 0) return "scegli l'uscita audio verso la radio in Impostazioni › Radio";
        if (_set.FtPtt != "Cat") return null;
        if (_set.SdrTerra) return "TERRA acceso: il CAT tiene la radio sul satellite, non sulla frequenza ascoltata. Spegni TERRA, o usa RTS, DTR o VOX";
        if (_cat is null) return "il PTT è via CAT ma la radio non è attiva: Impostazioni › Radio";
        if (CatToggle.IsChecked != true) return "accendi CAT: senza, la radio non è sulla frequenza del satellite";
        if (!_cat.Connected) return "radio non collegata";
        if (_netRig?.TxHz is null) return "il trasmettitore scelto non ha un uplink";
        if (ChosenTargetNow() is not { InView: true }) return "il satellite è sotto l'orizzonte";
        return null;
    }

    /// <summary>Il trasmettitore per le impostazioni attuali; apre PTT e audio solo la prima volta che servono.</summary>
    private Ft4Transmitter FtTransmitter()
    {
        string key = FtSim ? "sim" : $"{_set.FtPtt}|{_set.FtPttPort}|{_set.FtTxAudio}|{_catKey}";
        if (_ftTx is { } old && key == _ftTxKey) return old;
        FtClose();
        var (ptt, audio) = OpenTx();
        var tx = new Ft4Transmitter(ptt, audio, () => _ftSeq?.Current);
        tx.Started += (text, utc, hz) => Dispatcher.UIThread.Post(() => FtSentRow(text, utc, hz));
        tx.Completed += text =>
        {
            _ftSeq?.Sent(text);
            Dispatcher.UIThread.Post(() => FtSimReply(text));
        };
        tx.Failed += why => Dispatcher.UIThread.Post(() => FtNote("TX fermato: " + why));
        _ftTxKey = key;
        return _ftTx = tx;
    }

    /// <summary>PTT e uscita audio secondo le impostazioni, per FT4 e APRS; con la sorgente SIM finti.</summary>
    private (IPtt, ITxAudio) OpenTx()
    {
        IPtt ptt = new NoPtt();
        ITxAudio audio = new SilentTxAudio();
        if (!FtSim)
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("trasmissione solo su Windows");
            audio = new TxAudio(_set.FtTxAudio);
            try
            {
                ptt = _set.FtPtt switch
                {
                    "Rts" or "Dtr" => new SerialPtt(_set.FtPttPort, _set.FtPtt == "Dtr"),
                    "Vox" => new NoPtt(),
                    _ => new CatPtt(_cat ?? throw new InvalidOperationException("radio non attiva")),
                };
            }
            catch (UnauthorizedAccessException) { audio.Dispose(); throw new InvalidOperationException($"{_set.FtPttPort} è occupata da un altro programma o dal CAT"); }
            catch (Exception) { audio.Dispose(); throw; }
        }
        return (ptt, audio);
    }

    private void FtHalt() => _ftTx?.Halt();

    private void FtClose()
    {
        _ftTx?.Dispose();
        _ftTx = null;
        _ftTxKey = "";
        ApClose();
    }

    private void FtNote(string text)
    {
        _ftNote = text;
        _ftNoteUntil = DateTime.UtcNow.AddSeconds(8);
        StatusText.Text = "FT4: " + text;
        ShowFtTx();
    }

    // ---- ricezione → sequenza (dal filo del decoder, senza passare dalla finestra: i tempi sono stretti)

    private void FtHeard(DecodedFrame f)
    {
        // ignora ciò che riemerge da una ridecodifica di un periodo ormai vecchio
        if (f.Decoder == DecoderCatalog.Ft4 && (DateTime.UtcNow - f.Utc).TotalSeconds < 16) _ftSeq?.Received(f.Text, f.SnrDb, f.Utc);
    }

    private static bool FtIsEven(DateTime slotUtc) => (long)Math.Round((slotUtc - DateTime.UnixEpoch).TotalSeconds / Ft4Codec.SlotS) % 2 == 0;

    private void FtSlotHeard(DateTime slotUtc)
    {
        if (_ftTx is { } tx && FtIsEven(slotUtc) != tx.Even) _ftSeq?.ListenDone();
    }

    // ---- comandi

    private bool FtStart(Action<Ft4Transmitter> go)
    {
        FtSequencer();
        if (FtTxBlock() is { } why) { FtNote(why); return false; }
        try
        {
            var tx = FtTransmitter();
            tx.FreqHz = FtWaterfall.TxMarkerHz;
            tx.Even = FtEven.IsChecked == true;
            tx.Level = Math.Pow(10, FtLevel.Value / 20);
            go(tx);
            return true;
        }
        catch (Exception ex) { FtNote("TX: " + ex.Message); return false; }
    }

    private void OnFtEnable(object? sender, RoutedEventArgs e)
    {
        if (_ftUi) return;
        if (FtEnable.IsChecked == true)
            FtStart(tx => { _ftSeq!.Rearm(); tx.Enabled = true; _simFt4 = null; });
        else if (_ftTx is { } tx) tx.Enabled = false;                    // il messaggio in aria arriva in fondo; HALT TX lo tronca
        ShowFtTx();
    }

    private void OnFtHalt(object? sender, RoutedEventArgs e) { FtHalt(); ShowFtTx(); }

    private void OnFtTune(object? sender, RoutedEventArgs e)
    {
        if (_ftUi) return;
        if (FtTune.IsChecked == true) FtStart(tx => { tx.Enabled = false; tx.Tune(); });
        else if (_ftTx is { Tuning: true }) FtHalt();
        ShowFtTx();
    }

    private void OnFtEven(object? sender, RoutedEventArgs e)
    {
        FtEven.Content = FtEven.IsChecked == true ? "1°" : "2°";
        if (_ftUi) return;
        _set.FtTxEven = FtEven.IsChecked == true;
        if (_ftTx is { } tx) tx.Even = _set.FtTxEven;
    }

    private void OnFtLevel(object? sender, RangeBaseValueChangedEventArgs e)
    {
        ToolTip.SetTip(FtLevel, $"Livello dell'audio verso la radio: {FtLevel.Value:0} dB. Si regola con TUNE, fino a che l'ALC resta a zero");
        if (_ftUi) return;
        _set.FtTxLevelDb = FtLevel.Value;
        if (_ftTx is { } tx) tx.Level = Math.Pow(10, FtLevel.Value / 20);
    }

    private void OnFtMessage(object? sender, SelectionChangedEventArgs e)
    {
        if (_ftUi || FtMessages.SelectedIndex < 0) return;
        _ftSeq?.Select(FtMessages.SelectedIndex + 1);
        ShowFtTx();
    }

    private void FtSetTxHz(double hz)
    {
        FtWaterfall.TxMarkerHz = _set.FtTxHz = Math.Clamp(Math.Round(hz), 200, 2800);
        if (_ftTx is { } tx) tx.FreqHz = _set.FtTxHz;
    }

    /// <summary>Doppio clic su un messaggio: si risponde a chi lo ha trasmesso, nell'altro periodo.</summary>
    private void FtAnswer(DecodedFrame f)
    {
        if (f.Decoder != DecoderCatalog.Ft4) return;
        if (!FtSequencer().Answer(f.Text, f.SnrDb, f.Utc)) { FtNote("a questo messaggio non si può rispondere"); return; }
        FtWaterfall.MarkerHz = Math.Round(f.FreqHz);
        FtEven.IsChecked = !FtIsEven(f.Utc);
        FtStart(tx => { tx.Enabled = true; _simFt4 = null; });
        ShowFtTx();
    }

    // ---- avvenimenti

    private void FtSentRow(string text, DateTime utc, double hz)
    {
        var f = new DecodedFrame(utc, true, FtTxTag, [], text, 0) { FreqHz = hz };
        _ftSent.Add(f);
        if (_ftSent.Count > 500) _ftSent.RemoveAt(0);
        if (_logDecoder == DecoderCatalog.Ft4) AddFtRow(f);
        ShowDecoderState();
        ShowFtTx();
    }

    private void FtStopped(Ft4Sequencer q, string why)
    {
        if (q != _ftSeq) return;
        if (_ftTx is { } tx) tx.Enabled = false;
        if (q.CanLog && why.EndsWith("completato", StringComparison.Ordinal)) why += FtWriteLog(q);
        FtNote(why);
    }

    private void OnFtLogQso(object? sender, RoutedEventArgs e)
    {
        if (_ftSeq is { CanLog: true } q) FtNote($"QSO con {q.DxCall}{FtWriteLog(q)}");
    }

    private string FtWriteLog(Ft4Sequencer q)
    {
        if (FtSim) { q.MarkLogged(); return " (simulato: non va a log)"; }
        try
        {
            // satellite e frequenze solo se è davvero in vista: altrimenti il QSO è fatto altrove e la frequenza non si sa
            bool sat = !_set.SdrTerra && Selected is { } s && s.NoradId != TestSatellite.NoradId && ChosenTargetNow() is { InView: true };
            double terraRx = _set.SdrTerra && _set.DecoderInput == "SDR" ? _set.SdrTerraHz : 0;   // di sicuro si sa solo l'ascolto
            Adif.Append(QsoLog, new QsoRecord(q.DxCall, q.DxGrid, q.ReportSent, q.ReportReceived, q.StartUtc, DateTime.UtcNow, q.MyCall, q.MyGrid,
                                              sat ? _netRig?.TxHz ?? 0 : 0, sat ? _netRig?.RxHz ?? 0 : terraRx, sat ? Adif.SatName(Selected!.Name) : ""));
            q.MarkLogged();
            return ", a log";
        }
        catch (Exception ex) { return $", ma il log non si scrive: {ex.Message}"; }
    }

    // ---- stato dei comandi

    /// <summary>Ogni 100 ms, anche con la scheda chiusa: ferma tutto se manca una condizione.</summary>
    private void FtTxTick()
    {
        if (_ftTx is { } tx && (tx.Enabled || tx.Transmitting) && FtTxBlock() is { } why)
        {
            FtHalt();
            FtNote("TX fermato: " + why);
        }
        if (_dec is Ft4Decoder d) d.EarlyDecode = _ftTx?.Enabled == true;
        if (_ftSimUntil is { } u && DateTime.UtcNow > u) { _ftSimUntil = null; _simFt4 = null; }
        if (FtPanel.IsVisible) ShowFtTx();
    }

    private void ShowFtTx()
    {
        if (_ftSeq is not { } q) return;
        bool wasUi = _ftUi;
        _ftUi = true;
        bool air = _ftTx?.Transmitting == true, tune = _ftTx?.Tuning == true;
        FtEnable.IsChecked = _ftTx?.Enabled == true;
        FtEnable.Classes.Set("onair", air && !tune);
        FtTune.IsChecked = tune;
        FtTune.Classes.Set("onair", tune);
        FtLogQso.IsEnabled = q.CanLog;
        var m = q.Messages();
        for (int i = 0; i < 6; i++)
        {
            if (FtMessages.Items.Count <= i) FtMessages.Items.Add(new ComboBoxItem());
            var it = (ComboBoxItem)FtMessages.Items[i]!;
            string s = m[i].Length > 0 ? m[i] : "—";
            if (!Equals(it.Content, s)) it.Content = s;
            it.IsEnabled = m[i].Length > 0;
        }
        if (FtMessages.SelectedIndex != q.Next - 1) FtMessages.SelectedIndex = q.Next - 1;
        _ftUi = wasUi;
        FtTitle.Text = tune ? "TUNE" : air ? "IN TRASMISSIONE" : "CASCATA";
        FtTitle.Foreground = air ? Palette.Red : Palette.Dim;
        if (FtSim && air) FtTitle.Text += " (SIM)";
    }

    // ---- corrispondente simulato (sorgente SIM)

    private Ft4Sequencer? _ftSimDx;
    private DateTime? _ftSimUntil;
    /// <summary>Chi risponde: il corrispondente scelto o, al CQ, PA9XYZ. Tace negli altri messaggi di prova.</summary>
    private string FtSimPartner => _ftSeq?.DxCall is { Length: > 0 } dx ? dx : "PA9XYZ";

    /// <summary>Con la sorgente SIM chi riceve il nostro messaggio risponde nel periodo seguente: serve a provare la sequenza.</summary>
    private void FtSimReply(string text)
    {
        if (!FtSim || _ftSeq is not { } me) return;
        string dx = FtSimPartner;
        if (_ftSimDx?.MyCall != dx) _ftSimDx = new Ft4Sequencer(dx, me.DxGrid.Length > 0 ? me.DxGrid : "JO22");
        _ftSimDx.Rearm();
        if (text.StartsWith("CQ ", StringComparison.Ordinal)) _ftSimDx.Answer(text, -8, DateTime.UtcNow);
        else _ftSimDx.Received(text, -8, DateTime.UtcNow);
        if (_ftSimDx.Current is not { } reply || reply.StartsWith("CQ ", StringComparison.Ordinal)) return;
        _ftSimDx.Sent(reply);
        long next = (long)Math.Floor((DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds / Ft4Codec.SlotS) + 1;
        _simFt4 = BuildSimFt4(false, dx, ((int)(next % 4), reply, me.DxCall.Length > 0 ? FtWaterfall.MarkerHz : 1000, 0.3));
        _ftSimUntil = DateTime.UnixEpoch.AddSeconds((next + 1) * Ft4Codec.SlotS);
    }
}
