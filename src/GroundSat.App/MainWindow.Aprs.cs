// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using GroundSat.Core.Cat;
using GroundSat.Core.Decoders;
using GroundSat.Core.Log;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

// Terminale APRS: messaggi via digipeater con il decoder AX.25 AFSK 1200. Si trasmette solo premendo un tasto; PTT, uscita audio
// e sorgente simulata sono quelli dell'FT4.
public partial class MainWindow
{
    private sealed record ApSent(DecodedFrame Frame, AprsMessage? Message, DateTime End);

    private PacketTransmitter? _apTx;
    private string _apTxKey = "";
    private readonly ObservableCollection<AprsRow> _apRows = [];
    private readonly List<ApSent> _apSent = [];
    /// <summary>Locatori letti nei messaggi, e prima volta che si è sentita ogni stazione.</summary>
    private readonly Dictionary<string, (string Grid, DateTime Since)> _apHeard = [];
    private bool _apUi;
    private string _apNote = "";
    private DateTime _apNoteUntil;
    private int _apViaSat = -2;
    private Button[] _apButtons = [];
    private readonly List<(TextBox Label, TextBox Text)> _apEdit = [];

    private string ApMyCall => _set.Callsign.Trim().ToUpperInvariant();
    private static string ApQsoLog => Path.Combine(AppSettings.Folder, "groundsat_aprs.adi");
    private bool ApOn => _set.ApTerminal && EffectiveDecoder(CurrentTx) == DecoderCatalog.Ax25Afsk1200;

    private void InitAprs()
    {
        _apUi = true;
        ApLog.ItemsSource = _apRows;
        ApLevel.Value = Math.Clamp(_set.ApTxLevelDb, -40, 0);
        ApPlain.IsChecked = _set.ApPlainText;
        while (_set.ApMacros.Count < 6) _set.ApMacros.Add(new ApMacro());
        _apButtons = Enumerable.Range(0, 6).Select(i =>
        {
            var b = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new(4, 0), MinWidth = 0 };
            b.Classes.Add("pill");
            b.Classes.Add("small");
            b.Click += (_, _) => ApMacroSend(i);
            ApMacroGrid.Children.Add(b);
            var label = new TextBox { Width = 92, Height = 26, MinHeight = 26, Padding = new(8, 3), FontSize = 12, MaxLength = 12 };
            var text = new TextBox { Width = 240, Height = 26, MinHeight = 26, Padding = new(8, 3), FontSize = 12, MaxLength = AprsMessage.MaxText };
            ApMacroRows.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { label, text } });
            _apEdit.Add((label, text));
            return b;
        }).ToArray();
        ShowApMacros();
        _apUi = false;
        // F1…F6 solo con il terminale davanti
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is < Key.F1 or > Key.F6 || e.KeyModifiers != KeyModifiers.None || !DecoderBody.IsVisible || !ApPanel.IsVisible) return;
            e.Handled = true;
            ApMacroSend(e.Key - Key.F1);
        }, RoutingStrategies.Tunnel);
        ShowAprs();
    }

    // ---- tasti dei messaggi pronti

    private void ShowApMacros()
    {
        for (int i = 0; i < 6; i++)
        {
            var m = _set.ApMacros[i];
            bool on = m.Text.Trim().Length > 0;
            _apButtons[i].Content = on ? m.Label.Trim().Length > 0 ? m.Label.Trim() : m.Text.Trim() : "—";
            _apButtons[i].IsEnabled = on;
            ToolTip.SetTip(_apButtons[i], $"F{i + 1} · {ApExpand(m.Text)}");
        }
    }

    private string ApExpand(string text) => text.Replace("<LOC>", FtGrid, StringComparison.OrdinalIgnoreCase)
        .Replace("<MIO>", ApMyCall, StringComparison.OrdinalIgnoreCase).Replace("<A>", ApTo.Text?.Trim().ToUpperInvariant() ?? "", StringComparison.OrdinalIgnoreCase);

    private void ApMacroSend(int i)
    {
        string text = ApExpand(_set.ApMacros[i].Text).Trim();
        if (text.Length == 0) return;
        bool cq = text.Equals("CQ", StringComparison.OrdinalIgnoreCase) || text.StartsWith("CQ ", StringComparison.OrdinalIgnoreCase);
        ApSend(cq ? "CQ" : ApTo.Text ?? "", text);
    }

    private void OnApMacrosOpened(object? sender, EventArgs e)
    {
        for (int i = 0; i < 6; i++) (_apEdit[i].Label.Text, _apEdit[i].Text.Text) = (_set.ApMacros[i].Label, _set.ApMacros[i].Text);
    }

    private void OnApMacrosClosed(object? sender, EventArgs e)
    {
        for (int i = 0; i < 6; i++) _set.ApMacros[i] = new ApMacro { Label = _apEdit[i].Label.Text?.Trim() ?? "", Text = _apEdit[i].Text.Text?.Trim() ?? "" };
        ShowApMacros();
    }

    private void OnApMacrosReset(object? sender, RoutedEventArgs e)
    {
        var d = ApMacro.Defaults();
        for (int i = 0; i < 6; i++) (_apEdit[i].Label.Text, _apEdit[i].Text.Text) = (d[i].Label, d[i].Text);
    }

    private void OnApMacrosDone(object? sender, RoutedEventArgs e) => ApMacroButton.Flyout?.Hide();

    // ---- trasmissione

    private string? ApTxBlock()
    {
        if (_dec is not Afsk1200Decoder { Name: DecoderCatalog.Ax25Afsk1200 }) return "accendi il decoder (ATTIVO)";
        if (!AprsMessage.ValidCall(ApMyCall)) return "serve il nominativo in Impostazioni › Stazione";
        if (_autoRun is not null) return "l'SDR sta seguendo un passaggio automatico: spegni AUTO";
        if (FtSim) return null;
        if (Math.Abs(_offset.TotalSeconds) >= 1) return "tempo simulato: premi «Ora»";
        if (_set.FtTxAudio.Length == 0) return "scegli l'uscita audio verso la radio in Impostazioni › Radio";
        // le radio in modo satellite non accettano salita e discesa nella stessa banda: il TX resterebbe su un'altra frequenza
        bool satRadio = CatModel() is RadioModel.Ts2000 or RadioModel.Ic9700 || CatModel() == RadioModel.Hamlib && _set.HamlibVfo == "MainSub";
        if (!_set.SdrTerra && _cat is not null && CatToggle.IsChecked == true && satRadio && _netRig is { TxHz: { } t } n && Adif.Band(t) == Adif.Band(n.RxHz))
            return "la radio in modo satellite non tiene TX e RX nella stessa banda: spegni CAT, mettila a mano in FM e usa RTS, DTR o VOX";
        if (_set.FtPtt != "Cat") return null;
        if (_set.SdrTerra) return "TERRA acceso: spegnilo, o usa RTS, DTR o VOX";
        if (_cat is null) return "il PTT è via CAT ma la radio non è attiva: Impostazioni › Radio";
        if (CatToggle.IsChecked != true) return "accendi CAT: senza, la radio non è sulla frequenza del satellite";
        if (!_cat.Connected) return "radio non collegata";
        if (_netRig?.TxHz is null) return "il trasmettitore scelto non ha un uplink";
        if (ChosenTargetNow() is not { InView: true }) return "il satellite è sotto l'orizzonte";
        return null;
    }

    private PacketTransmitter ApTransmitter()
    {
        string key = FtSim ? "sim" : $"{_set.FtPtt}|{_set.FtPttPort}|{_set.FtTxAudio}|{_catKey}";
        if (_apTx is { } old && key == _apTxKey) return old;
        FtClose();                                                        // stessa porta e stessa scheda audio (chiude anche questo)
        var (ptt, audio) = OpenTx();
        var tx = new PacketTransmitter(ptt, audio, () => _dec?.Stats.Locked == true);
        tx.Started += (f, utc) => Dispatcher.UIThread.Post(() => ApSentRow(f, utc));
        tx.Completed += (f, utc) => Dispatcher.UIThread.Post(() => ApDone(f, utc));
        tx.Failed += why => Dispatcher.UIThread.Post(() => ApNote("TX fermato: " + why));
        _apTxKey = key;
        return _apTx = tx;
    }

    private void ApClose()
    {
        _apTx?.Dispose();
        _apTx = null;
        _apTxKey = "";
    }

    private void ApSend(string to, string text, bool position = false)
    {
        to = to.Trim().ToUpperInvariant();
        if (ApTxBlock() is { } why) { ApNote(why); return; }
        if (AprsMessage.Path(ApVia.Text ?? "") is not { } via) { ApNote("il percorso «Via» non è valido"); return; }
        if (!position && to != "CQ" && !AprsMessage.ValidCall(to)) { ApNote(to.Length == 0 ? "scrivi il destinatario, o clic su un messaggio ricevuto" : $"«{to}» non è un nominativo"); return; }
        if (!position && AprsMessage.Clean(text).Length == 0) { ApNote("messaggio vuoto"); return; }
        try
        {
            var tx = ApTransmitter();
            tx.Level = Math.Pow(10, ApLevel.Value / 20);
            var f = position ? AprsMessage.BuildPosition(ApMyCall, _set.QthLat, _set.QthLon, text, via)
                             : AprsMessage.Build(ApMyCall, to, text, via, ApPlain.IsChecked != true);
            if (!tx.Send(f)) { ApNote("sta ancora trasmettendo"); return; }
            if (!position && to != "CQ") ApTo.Text = to;
            _apNote = "";
        }
        catch (Exception ex) { ApNote("TX: " + ex.Message); }
        ShowAprs();
    }

    private void OnApSend(object? sender, RoutedEventArgs e) => ApSendText();

    private void OnApTextKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        ApSendText();
    }

    private void ApSendText()
    {
        bool was = _apTx?.Active == true;
        ApSend(ApTo.Text ?? "", ApText.Text ?? "");
        if (!was && _apTx?.Active == true) ApText.Text = "";
    }

    private void OnApPosition(object? sender, RoutedEventArgs e) => ApSend("", "GroundSat " + FtGrid, position: true);

    private void OnApHalt(object? sender, RoutedEventArgs e) { _apTx?.Halt(); ShowAprs(); }

    private void OnApLevel(object? sender, RangeBaseValueChangedEventArgs e)
    {
        ToolTip.SetTip(ApLevel, $"Livello dell'audio verso la radio: {ApLevel.Value:0} dB. Troppo alto distorce e il satellite non ripete: il minimo che basta");
        if (_apUi) return;
        _set.ApTxLevelDb = ApLevel.Value;
        if (_apTx is { } tx) tx.Level = Math.Pow(10, ApLevel.Value / 20);
    }

    private void OnApPlain(object? sender, RoutedEventArgs e) { if (!_apUi) _set.ApPlainText = ApPlain.IsChecked == true; }

    private void OnApView(object? sender, RoutedEventArgs e)
    {
        _set.ApTerminal = !_set.ApTerminal;
        FillApRows();
        ShowDecoderState();
    }

    private void OnApVia(object? sender, RoutedEventArgs e)
    {
        if (_apUi || AprsMessage.Path(ApVia.Text ?? "") is not { } p) return;
        _set.ApVia[ApSat] = string.Join(',', p);
    }

    // ---- avvenimenti

    private void ApSentRow(byte[] frame, DateTime utc)
    {
        var f = new DecodedFrame(utc, true, DecoderCatalog.AprsTx, frame, Ax25.ToText(frame), double.NaN);
        _apSent.Add(new ApSent(f, AprsMessage.Parse(frame), utc.AddSeconds(1.2)));
        if (_apSent.Count > 500) _apSent.RemoveAt(0);
        if (ApOn) AddApRow(f);
        if (!FtSim)
        {
            string file = DecodeLog.FileName(f.Decoder, f.Text);
            if (!_logPending.TryGetValue(file, out var lines)) _logPending[file] = lines = [];
            lines.Add(DecodeLog.Line(utc, _set.SdrTerra ? TerraName : Selected?.Name ?? "", f.Decoder, double.NaN, f.Text, Convert.ToHexString(frame)));
            FlushDecodeLog();
        }
        ShowDecoderState();
        ShowAprs();
    }

    private void ApDone(byte[] frame, DateTime end)
    {
        int i = _apSent.FindLastIndex(s => ReferenceEquals(s.Frame.Bytes, frame));
        if (i >= 0) _apSent[i] = _apSent[i] with { End = end };
        ShowAprs();
        if (FtSim) ApSimReply(frame);
    }

    private void ApHeard(DecodedFrame f)
    {
        if (f.Decoder != DecoderCatalog.Ax25Afsk1200) return;
        if (AprsMessage.Parse(f.Bytes) is { } m && m.From != ApMyCall)
        {
            var old = _apHeard.GetValueOrDefault(m.From, ("", f.Utc));
            _apHeard[m.From] = (m.Grid.Length > 0 ? m.Grid : old.Item1, old.Item2);
        }
        if (ApOn && _logDecoder == f.Decoder) AddApRow(f);
    }

    /// <summary>Riga per una trama ricevuta o trasmessa; null per le proprie riascoltate senza passare dal satellite.</summary>
    private AprsRow? ApRowOf(DecodedFrame f)
    {
        var m = AprsMessage.Parse(f.Bytes);
        if (f.Decoder == DecoderCatalog.AprsTx) return new AprsRow(f, m, ApKind.Tx, double.NaN, _set.UseLocalTime);
        if (m is null) return new AprsRow(f, null, ApKind.Other, double.NaN, _set.UseLocalTime);
        if (m.From == ApMyCall)
        {
            if (m.Repeater.Length == 0) return null;
            var sent = _apSent.LastOrDefault(s => s.Frame.Utc <= f.Utc && (f.Utc - s.Frame.Utc).TotalSeconds < 30 && s.Message is { } x && x.Text == m.Text && x.To == m.To);
            return new AprsRow(f, m, ApKind.Digi, sent is null ? double.NaN : Math.Max(0, (f.Utc - sent.End).TotalSeconds), _set.UseLocalTime);
        }
        bool me = ApMyCall.Length > 0 && m.To.Length > 0 && AprsMessage.BaseCall(m.To) == AprsMessage.BaseCall(ApMyCall);
        return new AprsRow(f, m, me ? ApKind.ToMe : m.IsCq ? ApKind.Cq : ApKind.Other, double.NaN, _set.UseLocalTime);
    }

    private void AddApRow(DecodedFrame f)
    {
        if (ApRowOf(f) is not { } row || ApMineOnly.IsChecked == true && row.Kind is ApKind.Other) return;
        _apRows.Add(row);
        while (_apRows.Count > 1000) _apRows.RemoveAt(0);
        ApLog.ScrollIntoView(row);
    }

    private void FillApRows()
    {
        _apRows.Clear();
        if (!ApOn || _logDecoder != DecoderCatalog.Ax25Afsk1200) return;
        foreach (var f in _packets.Select(r => r.Frame).Concat(_apSent.Select(s => s.Frame)).OrderBy(f => f.Utc).ToList()) AddApRow(f);
    }

    private void OnApMineOnly(object? sender, RoutedEventArgs e) { if (!_apUi) { FillApRows(); ShowDecoderState(); } }

    /// <summary>Clic su una riga: si risponde a quella stazione.</summary>
    private void OnApRow(object? sender, SelectionChangedEventArgs e)
    {
        if (ApLog.SelectedItem is not AprsRow { Message: { } m } r) return;
        string call = r.Kind is ApKind.Tx or ApKind.Digi ? m.To : m.From;
        if (AprsMessage.ValidCall(call)) ApTo.Text = call;
    }

    private void OnApLogQso(object? sender, RoutedEventArgs e)
    {
        string call = ApTo.Text?.Trim().ToUpperInvariant() ?? "";
        if (!AprsMessage.ValidCall(call)) { ApNote("scrivi il corrispondente in «A», o clic su un suo messaggio"); return; }
        if (FtSim) { ApNote($"QSO con {call} (simulato: non va a log)"); return; }
        try
        {
            bool sat = !_set.SdrTerra && Selected is { } s && s.NoradId != TestSatellite.NoradId && ChosenTargetNow() is { InView: true };
            var since = DateTime.UtcNow.AddMinutes(-20);                  // il QSO è di questo passaggio
            var start = _apSent.Where(x => x.Message?.To == call && x.Frame.Utc > since).Select(x => x.Frame.Utc).DefaultIfEmpty(DateTime.UtcNow).Min();
            double hz = sat ? CurrentTx?.DownlinkHz ?? 0 : 0, up = sat ? _netRig?.TxHz ?? CurrentTx?.UplinkLow ?? 0 : 0;
            Adif.Append(ApQsoLog, new QsoRecord(call, _apHeard.GetValueOrDefault(call).Grid ?? "", "599", "599", start, DateTime.UtcNow, ApMyCall, FtGrid,
                                                up, sat ? _netRig?.RxHz ?? hz : 0, sat ? Adif.SatName(Selected!.Name) : "") { Mode = "PKT", Submode = "" });
            ApNote($"QSO con {call} a log");
        }
        catch (Exception ex) { ApNote("il log non si scrive: " + ex.Message); }
    }

    // ---- stato

    private string ApSat => _set.SdrTerra ? "terra" : (Selected?.NoradId ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Digipeater predefinito: SONATE-2 vuole il suo nominativo, in terrestre nessuno, per gli altri si parte da ARISS, quello della ISS.</summary>
    private static string ApDefaultVia(string sat) => sat switch
    {
        "59112" => "DP0SNX",
        "terra" => "",
        _ when sat == TestSatellite.NoradId.ToString(System.Globalization.CultureInfo.InvariantCulture) => "",
        _ => "ARISS",
    };

    private void ApNote(string text)
    {
        _apNote = text;
        _apNoteUntil = DateTime.UtcNow.AddSeconds(8);
        StatusText.Text = "APRS: " + text;
        ShowAprs();
    }

    /// <summary>Ogni 100 ms, anche con la scheda chiusa.</summary>
    private void ApTick()
    {
        if (_apTx is { Active: true } tx && ApTxBlock() is { } why)
        {
            tx.Halt();
            ApNote("TX fermato: " + why);
        }
        if (ApPanel.IsVisible) ShowAprs();
    }

    private void ShowAprs()
    {
        int sat = _set.SdrTerra ? -1 : Selected?.NoradId ?? 0;
        if (sat != _apViaSat)
        {
            _apViaSat = sat;
            _apUi = true;
            ApVia.Text = _set.ApVia.GetValueOrDefault(ApSat, ApDefaultVia(ApSat));
            _apUi = false;
        }
        bool air = _apTx?.OnAir == true, wait = _apTx?.Active == true && !air;
        ApTitle.Text = air ? "IN TRASMISSIONE" + (FtSim ? " (SIM)" : "") : "TERMINALE APRS";
        ApTitle.Foreground = air ? Palette.Red : Palette.Dim;
        ApState.Text = DateTime.UtcNow < _apNoteUntil && _apNote.Length > 0 ? _apNote
            : wait ? "canale occupato: aspetto…"
            : _dec is null ? "decoder spento" : _dec.Stats.Locked ? "segnale in arrivo"
            : DecoderDeaf() is { } deaf ? deaf[0] : "in ascolto";
        ApState.Foreground = DateTime.UtcNow < _apNoteUntil && _apNote.Length > 0 ? Palette.Amber : Palette.Dim;
        ToolTip.SetTip(ApState, ApState.Text);
    }

    // ---- corrispondente simulato (sorgente SIM)

    /// <summary>Con la sorgente SIM il satellite ripete la trama e PA9XYZ (o il destinatario scelto) risponde: serve a provare il terminale.</summary>
    private void ApSimReply(byte[] frame)
    {
        if (AprsMessage.Parse(frame) is not { } m) return;
        string via = (AprsMessage.Path(ApVia.Text ?? "") is { Length: > 0 } p ? p[0] : "ARISS") + "*";
        string text = m.Text.ToUpperInvariant(), who = m.To is "" or "CQ" ? "PA9XYZ" : m.To;
        string? reply = m.To == "CQ" ? "JO22 599" : m.To.Length == 0 ? null : text.StartsWith("73", StringComparison.Ordinal) ? null
            : text.Contains("R73", StringComparison.Ordinal) ? "73 TU" : "R73";
        void Hear(byte[] f) => OnDecodedFrame(new DecodedFrame(DateTime.UtcNow, true, DecoderCatalog.Ax25Afsk1200, f, Ax25.ToText(f), 15));
        void Later(double s, Action a) { var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(s) }; t.Tick += (_, _) => { t.Stop(); if (FtSim) a(); }; t.Start(); }
        string mine = ApMyCall;
        Later(0.5, () => Hear(m.To.Length == 0 ? AprsMessage.BuildPosition(mine, _set.QthLat, _set.QthLon, "GroundSat " + FtGrid, [via]) : AprsMessage.Build(mine, m.To, m.Text, [via])));
        if (reply is not null) Later(3, () => Hear(AprsMessage.Build(who, mine, reply, [via])));
    }
}
