// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using GroundSat.Core.Decoders;
using GroundSat.Core.Tracking;

// AudioIn è solo Windows: si crea dopo il controllo OperatingSystem.IsWindows()
#pragma warning disable CA1416

namespace GroundSat.App;

/// <summary>
/// Fascia bassa a schede (Passaggi · Decoder · Altro) e decoder interni.
/// <list type="bullet">
/// <item>Il decoder si sceglie per trasmettitore: Auto (dal modo SatNOGS), uno dei decoder interni, o un
/// programma esterno (Impostazioni › App), che il tasto APRI avvia.</item>
/// <item>Ingresso SDR: il canale complesso sintonizzato sul downlink corretto per il Doppler, attraverso il
/// discriminatore FM. Ingresso audio: l'uscita della radio su una scheda audio.</item>
/// <item>Il decoder si ricostruisce da solo quando cambia qualcosa (decoder, ingresso, SDR acceso o spento):
/// a ogni Tick si confronta la chiave voluta con quella in uso.</item>
/// <item>I pacchetti vanno nel registro a video e, una riga per pacchetto, in pacchetti\AAAA-MM-GG.txt.</item>
/// </list>
/// </summary>
public partial class MainWindow
{
    private IAudioDecoder? _dec;
    private AudioIn? _decAudio;
    private string _decKey = "";
    private string _decError = "";
    private string? _decTx;
    private bool _decUpdating;
    private int _decGood, _decBadBase;
    private double _decLastSnr = double.NaN;
    private DecodedFrame? _decLastFrame;
    private bool _pkLive;                                   // il riquadro mostra l'immagine SSTV in arrivo
    // SSTV: immagine a video, versione già copiata, file salvati
    private Avalonia.Media.Imaging.WriteableBitmap? _sstvBmp;
    private SstvImage? _sstvShown;
    private int _sstvVersion = -1;
    private string? _lastSstvFile;
    private readonly Dictionary<DecodedFrame, string> _sstvFiles = [];
    private (int Id, bool InView)? _decView;
    private float[]? _simAfsk, _simG3ruh, _simBpsk, _simCw, _simSstv, _simText;
    private readonly ObservableCollection<PacketRow> _packets = [];         // il registro a video: solo il decoder in uso
    private readonly List<PacketRow> _allPackets = [];                     // tutti, di tutti i decoder di questa sessione
    private string _logDecoder = "";
    private List<string> _galleryFiles = [];

    private string PacketFolder => _set.DecodeFolderPath;

    private void InitDecoder()
    {
        DecoderLog.ItemsSource = _packets;
        try { DecodeLog.Import(Path.Combine(AppSettings.Folder, "pacchetti"), PacketFolder); }      // il registro fino alla 0.17.1
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = "Registro dei pacchetti: " + ex.Message; }
        // il testo CW in arrivo si aggiorna ogni 100 ms: a 20 wpm una lettera dura circa mezzo secondo
        var live = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        // (e l'immagine SSTV riga per riga)
        live.Tick += (_, _) =>
        {
            FtTxTick();
            ApTick();
            if (!DecoderBody.IsVisible) return;
            ShowCwSignal();
            ShowCwText();
            ShowSstv(_dec as SstvDecoder);
            FtTick();
        };
        live.Start();
        SstvBox.Tapped += (_, _) => OpenSstv(_lastSstvFile);
        LogPanel.SizeChanged += (_, _) => SizeGallery();
        CwText.Inlines = [_cwDone, _cwLive];
        FtLog.ItemsSource = _ftRows;
        FtWaterfall.MarkerHz = 1500;
        FtWaterfall.TxTuned += FtSetTxHz;
        // 4,2 dB in più del nero automatico: la mediana del rumore sta a zero della scala, nel nero
        void FtFloor() => FtWaterfall.FloorOffsetDb = 0.12 * FtWaterfall.RangeDb + (_set.FtFloorDb = Math.Clamp(_set.FtFloorDb, -15, 15));
        FtFloor();
        FtWaterfall.Wheel += (d, _) =>
        {
            _set.FtFloorDb -= d;
            FtFloor();
            FtNote($"fondo della cascata {(_set.FtFloorDb > 0 ? "+" : "")}{_set.FtFloorDb} dB");
        };
        InitFtTx();
        InitAprs();
        InitRecord();
        InitIdentify();
        InitMeasure();
        InitAuto();
        FtWaterfall.Tuned += hz => FtWaterfall.MarkerHz = Math.Clamp(Math.Round(hz), 100, 2900);
        DecoderLog.DoubleTapped += (_, _) =>
        {
            if (DecoderLog.SelectedItem is PacketRow { Frame: var f } && _sstvFiles.TryGetValue(f, out var path)) OpenSstv(path);
        };
        _decUpdating = true;
        SstvModeBox.Items.Add(new ComboBoxItem { Content = "Auto (VIS)", Tag = "" });
        foreach (var m in SstvModes.All) SstvModeBox.Items.Add(new ComboBoxItem { Content = m.Name, Tag = m.Name });
        SstvModeBox.SelectedItem = SstvModeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag! == _set.SstvMode)
                                   ?? SstvModeBox.Items[0];
        SstvFilterBox.SelectedItem = SstvFilterBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag! == _set.SstvFilter)
                                     ?? SstvFilterBox.Items[0];
        SstvSlantToggle.IsChecked = _set.SstvSlant;
        DecoderToggle.IsChecked = _set.DecoderActive;
        FillDecoderInputs();
        _decUpdating = false;
        DecoderHead.SizeChanged += (_, e) => CompactDecoderHead(e.NewSize.Width);
        DecoderFolderButton.Click += (_, _) => OpenPacketFolder();
        ToolTip.SetTip(DecoderFolderButton, $"Apre {PacketFolder}: il testo decodificato, un file per tipo di decoder");
        (_set.BottomTab switch { 1 => TabDecoder, 2 => TabOther, 3 => TabIdentify, 4 => TabMulti, 5 => TabAuto, 6 => TabMeasure, _ => TabPasses }).IsChecked = true;
        SyncDecoderChoices(force: true);
        DecoderSync();
    }

    // ---- schede

    private void OnBottomTab(object? sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { IsChecked: true } rb || IdBody is null || AutoBody is null || MeasureBody is null) return;   // anche durante il caricamento
        // la scheda da chi accende: quella spenta lo segnala dopo, quindi rileggere le tre darebbe la vecchia
        int i = rb == TabDecoder ? 1 : rb == TabOther ? 2 : rb == TabIdentify ? 3 : rb == TabMulti ? 4 : rb == TabAuto ? 5 : rb == TabMeasure ? 6 : 0;
        PassesBody.IsVisible = i is 0 or 4;
        DecoderBody.IsVisible = i == 1;
        OtherBody.IsVisible = i == 2;
        IdBody.IsVisible = i == 3;
        AutoBody.IsVisible = i == 5;
        MeasureBody.IsVisible = i == 6;
        if (_ready) _set.BottomTab = i;
        ExploreTab(i);
        ShowMulti(i == 4);
        if (i == 1) DecoderTick();
        if (i == 6 && _ready) ShowGuide();
        if (_ready) ShowSky();
    }

    /// <summary>Testata stretta: prima spariscono le etichette, poi il contatore (resta nel suggerimento).</summary>
    private void CompactDecoderHead(double width)
    {
        DecLabel.IsVisible = DecInLabel.IsVisible = width >= 700;
        DecoderCount.IsVisible = width >= 640;
        DecoderFolderButton.IsVisible = width >= 394;
        DecoderFolderButton.Content = width >= 560 ? "CARTELLA" : "FILE";
        DecoderFolderButton.MinWidth = width >= 560 ? 80 : 44;
        // al minimo della finestra anche i due selettori si stringono
        bool tight = width < 460;
        var c = DecoderHead.ColumnDefinitions;
        c[1].Width = c[5].Width = new GridLength(width >= 700 ? 8 : 0);         // spazio delle etichette, se ci sono
        bool min = width < 426;
        c[3].Width = new GridLength(min ? 8 : 14);
        c[7].Width = new GridLength(min ? 8 : 12);
        c[9].Width = new GridLength(min ? 8 : 12);
        c[11].Width = new GridLength(DecoderCount.IsVisible ? 12 : 0);
        c[2].Width = new GridLength(min ? 150 : tight ? 160 : 190);
        c[6].Width = new GridLength(min ? 104 : tight ? 110 : 130);
    }

    // ---- scelta del decoder e dell'ingresso

    /// <summary>Quello che si ascolta: il trasmettitore scelto oppure, con TERRA, la frequenza libera.</summary>
    private Transmitter? CurrentTx => _set.SdrTerra ? TerraTx : (TxCombo.SelectedItem as TxItem)?.Tx;

    private static (string Name, string Why) AutoDecoder(Transmitter? tx) =>
        tx is null ? ("", "nessun trasmettitore selezionato")
        : tx.Uuid == TerraUuid ? ("", "Con TERRA acceso il decoder si sceglie a mano")
        : DecoderCatalog.ForMode(tx.Mode, tx.Baud, tx.NoradId);

    /// <summary>Scelta per il trasmettitore: "" automatico, il nome di un decoder, "ext:N" un programma esterno.</summary>
    private string DecoderTag(Transmitter? tx) =>
        tx is not null && _set.DecoderByTx.TryGetValue(tx.Uuid, out var t) ? DecoderCatalog.Normalize(t) : "";

    private string EffectiveDecoder(Transmitter? tx)
    {
        string tag = DecoderTag(tx);
        return tag.Length == 0 ? AutoDecoder(tx).Name : tag;
    }

    private static int ExternalIndex(string tag) =>
        tag.StartsWith("ext:", StringComparison.Ordinal) && int.TryParse(tag.AsSpan(4), out int i) && i is >= 0 and < AppButton.Count ? i : -1;

    /// <summary>Voci del selettore per il trasmettitore corrente (si rifà solo quando cambia, o dopo le impostazioni).</summary>
    private void SyncDecoderChoices(bool force = false)
    {
        var tx = CurrentTx;
        string key = tx?.Uuid ?? "";
        if (!force && key == _decTx) return;
        _decTx = key;
        _decUpdating = true;
        var (auto, why) = AutoDecoder(tx);
        DecoderBox.Items.Clear();
        var autoItem = new ComboBoxItem { Content = auto.Length > 0 ? $"Auto · {auto}" : "Auto · nessuno", Tag = "" };
        if (auto.Length == 0) ToolTip.SetTip(autoItem, why);
        DecoderBox.Items.Add(autoItem);
        foreach (var d in DecoderCatalog.Available)
            DecoderBox.Items.Add(new ComboBoxItem { Content = d, Tag = d });
        for (int i = 0; i < AppButton.Count; i++)
        {
            var a = _set.Apps[i];
            if (a.Command.Trim().Length == 0) continue;
            string name = a.Name.Trim().Length > 0 ? a.Name.Trim() : $"App {i + 1}";
            DecoderBox.Items.Add(new ComboBoxItem { Content = $"Esterno · {name}", Tag = $"ext:{i}" });
        }
        string tag = DecoderTag(tx);
        DecoderBox.SelectedItem = DecoderBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == tag) ?? autoItem;
        DecoderBox.IsEnabled = tx is not null;
        _decUpdating = false;
        ShowDecoderState();
    }

    private void OnDecoderChoice(object? sender, SelectionChangedEventArgs e)
    {
        if (_decUpdating || CurrentTx is not { } tx) return;
        string tag = (DecoderBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        if (tag.Length == 0) _set.DecoderByTx.Remove(tx.Uuid);
        else _set.DecoderByTx[tx.Uuid] = tag;
        DecoderSync();
        ShowDecoderState();
    }

    private void FillDecoderInputs()
    {
        DecoderInputBox.Items.Clear();
        DecoderInputBox.Items.Add(new ComboBoxItem { Content = "SDR", Tag = "SDR" });
        IReadOnlyList<string> devs = [];
        try { if (OperatingSystem.IsWindows()) devs = AudioIn.Devices(); }
        catch (Exception) { }
        foreach (var d in devs)
            DecoderInputBox.Items.Add(new ComboBoxItem { Content = d, Tag = d });
        if (_set.DecoderInput != "SDR" && !devs.Contains(_set.DecoderInput))
            DecoderInputBox.Items.Add(new ComboBoxItem { Content = _set.DecoderInput + " (assente)", Tag = _set.DecoderInput });
        DecoderInputBox.SelectedItem = DecoderInputBox.Items.OfType<ComboBoxItem>().First(i => (i.Tag as string) == _set.DecoderInput);
        ToolTip.SetTip(DecoderInputBox, _set.DecoderInput == "SDR"
            ? "SDR: il canale sintonizzato sul downlink con il Doppler corretto, attraverso il discriminatore FM"
            : $"Ingresso audio: {_set.DecoderInput} (l'uscita della radio)");
    }

    private void OnDecoderInput(object? sender, SelectionChangedEventArgs e)
    {
        if (_decUpdating || (DecoderInputBox.SelectedItem as ComboBoxItem)?.Tag is not string tag) return;
        _set.DecoderInput = tag;
        _decError = "";
        ToolTip.SetTip(DecoderInputBox, tag == "SDR" ? "SDR: il canale sintonizzato sul downlink con il Doppler corretto" : $"Ingresso audio: {tag}");
        DecoderSync();
    }

    private void OnDecoderToggle(object? sender, RoutedEventArgs e)
    {
        if (_decUpdating) return;
        _set.DecoderActive = DecoderToggle.IsChecked == true;
        _decError = "";
        DecoderSync();
    }

    private async void OnDecoderOpen(object? sender, RoutedEventArgs e)
    {
        int i = ExternalIndex(DecoderTag(CurrentTx));
        if (i >= 0) await LaunchApp(i);
    }

    // ---- costruzione del decoder

    /// <summary>Porta il decoder in uso a quello voluto (non fa nulla se coincidono).</summary>
    private void DecoderSync()
    {
        string name = _set.DecoderActive ? EffectiveDecoder(CurrentTx) : "";
        if (ExternalIndex(name) >= 0) name = "";
        bool sdr = _set.DecoderInput == "SDR";
        string key = name.Length == 0 ? ""
            : sdr ? $"{name}|SDR|{(_sdr is { } r ? RuntimeHelpers.GetHashCode(r) : 0)}"
            : $"{name}|{_set.DecoderInput}";
        if (name.Length > 0) ShowLogOf(name);
        if (key == _decKey) return;
        StopDecoder();
        _decKey = key;
        if (name.Length > 0)
        {
            try
            {
                if (sdr)
                {
                    if (_sdr is { } rx)
                    {
                        var dec = DecoderCatalog.Create(name, rx.ZoomRate) ?? throw new InvalidOperationException($"decoder «{name}» non disponibile");
                        ApplySstvParams(dec);
                        AttachFt4(dec);
                        dec.Frame += OnDecodedFrame;
                        _dec = dec;
                        if (dec is IIqDecoder iqd)
                            rx.ChannelTap = iq => iqd.ProcessIq(iq);                // modulazioni di fase: il canale complesso
                        else
                        {
                            var disc = new FmDiscriminator(rx.ZoomRate, DecoderCatalog.ChannelHalfBandHz(name));
                            rx.ChannelTap = iq => dec.Process(disc.Process(iq));
                        }
                    }
                }
                else
                {
                    if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("ingresso audio solo su Windows");
                    var dec = DecoderCatalog.Create(name, 48000) ?? throw new InvalidOperationException($"decoder «{name}» non disponibile");
                    ApplySstvParams(dec);
                    AttachFt4(dec);
                    dec.Frame += OnDecodedFrame;
                    _dec = dec;
                    _decAudio = new AudioIn(_set.DecoderInput, b => dec.Process(b));
                }
                _decError = "";
            }
            catch (Exception ex)
            {
                StopDecoder();
                _decError = ex.Message;
                StatusText.Text = "Decoder: " + ex.Message;
            }
        }
        ShowDecoderState();
    }

    private void StopDecoder()
    {
        FtHalt();
        if (_sdr is { } rx) rx.ChannelTap = null;
        _decAudio?.Dispose();
        _decAudio = null;
        if (_dec is { } d)
        {
            d.Frame -= OnDecodedFrame;
            if (d is Ft4Decoder ft) { ft.Row -= FtWaterfall.PushRow; ft.SlotDone -= OnFtSlot; }
            _decBadBase += d.Stats.BadFrames;
        }
        _dec = null;
        Eye.Clear();
    }

    // ---- pacchetti

    private void OnDecodedFrame(DecodedFrame f)
    {
        FtHeard(f);
        Dispatcher.UIThread.Post(() => AddPacket(f));
    }

    private void AddPacket(DecodedFrame f)
    {
        var row = new PacketRow(f, _set.UseLocalTime);
        _allPackets.Add(row);
        if (_allPackets.Count > 5000) _allPackets.RemoveAt(0);
        if (f.Decoder == _logDecoder)
        {
            _packets.Add(row);
            while (_packets.Count > 1000) _packets.RemoveAt(0);
            DecoderLog.ScrollIntoView(row);
            if (f.Decoder == DecoderCatalog.Ft4) AddFtRow(f);
        }
        ApHeard(f);
        _decGood++;
        _decLastSnr = f.SnrDb;
        _decLastFrame = f;
        _pkLive = false;
        ShowLastPacket(f);
        SavePacket(f);
        ShowDecoderState();
    }

    /// <summary>CW: velocità, nota, SNR e livello del momento; senza nota restano gli ultimi, in grigio.</summary>
    private void ShowCwSignal()
    {
        if (!CwPanel.IsVisible) return;
        var cw = _dec as CwDecoder;
        CwScope.Source = cw;
        bool on = cw is { Stats.Locked: true };
        foreach (var t in new[] { CwWpm, CwNote, CwSnr }) t.Foreground = on ? Palette.Green : Palette.Dim;
        bool any = cw is not null && double.IsFinite(cw.LastToneHz);
        CwNote.Text = !any ? "—" : $"{cw!.HeardHz(cw.LastToneHz):0} Hz";
        if (!any) CwWpm.Text = CwSnr.Text = "—";
        else if (on)
        {
            CwWpm.Text = $"{cw!.Wpm:0} wpm";
            CwSnr.Text = double.IsFinite(cw.SnrDb) ? $"{cw.SnrDb:0} dB" : "—";
        }
        float lv = cw?.Stats.Level ?? 0;
        CwLevel.Text = lv > 0 ? $"{20 * Math.Log10(lv):0} dB" : "—";
        CwLevel.Foreground = lv > 0 ? Palette.Green : Palette.Dim;
    }

    /// <summary>
    /// SSTV: copia l'immagine nel riquadro a sinistra del registro quando cambia; mentre arriva, il riquadro
    /// dell'ultimo pacchetto diventa «IN RICEZIONE · modo» con le righe ricevute.
    /// </summary>
    private void ShowSstv(SstvDecoder? sd)
    {
        SstvBox.IsVisible = sd is not null;
        SstvFinishButton.IsEnabled = sd?.Image is { Done: false };
        if (sd?.Image is not { } img) return;
        if (!ReferenceEquals(img, _sstvShown) || _sstvBmp is null)
        {
            _sstvBmp = new Avalonia.Media.Imaging.WriteableBitmap(new Avalonia.PixelSize(img.Width, img.Height), new Avalonia.Vector(96, 96),
                                                                  Avalonia.Platform.PixelFormat.Rgba8888, Avalonia.Platform.AlphaFormat.Opaque);
            _sstvShown = img;
            _sstvVersion = -1;
            SstvView.Source = _sstvBmp;
        }
        int v = img.Version;
        if (v != _sstvVersion)
        {
            _sstvVersion = v;
            using (var fb = _sstvBmp.Lock())
            {
                var row = new byte[4 * img.Width];
                for (int y = 0; y < img.Height; y++)
                {
                    for (int x = 0; x < img.Width; x++)
                    {
                        int i = 3 * (y * img.Width + x);
                        row[4 * x] = img.Rgb[i];
                        row[4 * x + 1] = img.Rgb[i + 1];
                        row[4 * x + 2] = img.Rgb[i + 2];
                        row[4 * x + 3] = 255;
                    }
                    System.Runtime.InteropServices.Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, row.Length);
                }
            }
            SstvView.InvalidateVisual();
        }
        if (!img.Done)
        {
            _pkLive = true;
            PkTitle.Text = $"IN RICEZIONE · {img.Mode.Name.ToUpperInvariant()}";
            PkLabels(DecoderCatalog.Sstv);
            PkFrom.Text = img.Mode.Name;
            PkTo.Text = $"{img.Rows} su {img.Height}";
            PkTime.Text = (_set.UseLocalTime ? img.StartUtc.ToLocalTime() : img.StartUtc).ToString("HH:mm:ss");
            PkLen.Text = double.IsFinite(sd.VisSnrDb) ? $"{sd.VisSnrDb:0} dB" : "—";
            PkInfo.Text = $"{img.Width}×{img.Height} · {(DateTime.UtcNow - img.StartUtc).TotalSeconds:0} s di {img.Mode.Seconds:0}";
            ToolTip.SetTip(PkInfo, null);
        }
        else if (_pkLive)
        {
            _pkLive = false;
            PkTitle.Text = "ULTIMA IMMAGINE";
            if (_decLastFrame is { } f) ShowLastPacket(f);
            else PkFrom.Text = PkTo.Text = PkTime.Text = PkLen.Text = PkInfo.Text = "";   // troppo corta per salvarla
        }
    }

    /// <summary>
    /// Il registro a video mostra solo i pacchetti del decoder in uso: passando, per esempio, da AX.25 a SSTV le
    /// righe APRS spariscono (restano nel registro su disco) e tornano ripassando ad AX.25.
    /// </summary>
    private void ShowLogOf(string decoder)
    {
        if (decoder == _logDecoder) return;
        _logDecoder = decoder;
        _packets.Clear();
        foreach (var r in _allPackets.Where(r => r.Frame.Decoder == decoder).TakeLast(1000)) _packets.Add(r);
        if (_packets.Count > 0) DecoderLog.ScrollIntoView(_packets[^1]);
        FillFtRows();
        FillApRows();
        _decLastFrame = _packets.Count > 0 ? _packets[^1].Frame : null;
        _decLastSnr = _decLastFrame?.SnrDb ?? double.NaN;
        _pkLive = false;
        if (_decLastFrame is { } f) ShowLastPacket(f);
        else ShowNoPacket(decoder);
        bool sstv = decoder == DecoderCatalog.Sstv;
        SstvBar.IsVisible = sstv;
        RefreshGallery(force: true);
        if (!sstv) { _sstvShown = null; _sstvBmp = null; SstvView.Source = null; }
    }

    // ---- testo CW

    private readonly Avalonia.Controls.Documents.Run _cwDone = new();
    private readonly Avalonia.Controls.Documents.Run _cwLive = new() { Foreground = Palette.Green };
    private DecodedFrame? _cwShownLast;

    /// <summary>
    /// CW: tutto il testo della sessione di seguito, senza ora, esito e SNR riga per riga (restano nel registro su
    /// disco); in coda, in verde, quello che sta arrivando. Scorre da solo
    /// finché si è in fondo: tornando indietro a leggere resta fermo.
    /// </summary>
    private void ShowCwText()
    {
        if (_logDecoder != DecoderCatalog.Cw) return;
        var last = _packets.Count > 0 ? _packets[^1].Frame : null;
        string live = (_dec as CwDecoder)?.Pending ?? "";
        bool newDone = !ReferenceEquals(last, _cwShownLast);
        if (!newDone && live == (_cwLive.Text ?? "")) return;
        bool bottom = CwScroll.Offset.Y >= CwScroll.Extent.Height - CwScroll.Viewport.Height - 4;
        if (newDone)
        {
            _cwShownLast = last;
            // il testo del pacchetto comincia con la velocità: "[20 wpm] CQ CQ …"
            _cwDone.Text = string.Concat(_packets.Select(r => r.Frame.Text[(r.Frame.Text.IndexOf(']') + 1)..].Trim() + " "));
        }
        _cwLive.Text = live;
        DecoderEmpty.IsVisible = last is null && live.Length == 0;
        if (bottom) Dispatcher.UIThread.Post(() => CwScroll.ScrollToEnd(), DispatcherPriority.Background);
    }

    // ---- FT4

    private readonly ObservableCollection<FtRow> _ftRows = [];
    private long _ftSlot = -1;
    private int _ftLastCount = -1;
    private float[]? _simFt4;

    private void AttachFt4(IAudioDecoder dec)
    {
        if (dec is not Ft4Decoder ft) return;
        ft.SetMyCall(_set.Callsign);
        ft.Row += FtWaterfall.PushRow;
        ft.SlotDone += OnFtSlot;
        FtWaterfall.Clear();
        _ftLastCount = -1;
    }

    private void OnFtSlot(DateTime slot, int count)
    {
        FtSlotHeard(slot);
        Dispatcher.UIThread.Post(() => { _ftLastCount = count; ShowDecoderState(); });
    }

    /// <summary>Ogni 100 ms: avanzamento del periodo, linea verde a ogni inizio, riga di stato.</summary>
    private void FtTick()
    {
        if (!FtPanel.IsVisible) return;
        bool on = _dec is Ft4Decoder;
        FtDecode.IsEnabled = on;
        double t = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds / Ft4Codec.SlotS;
        long slot = (long)t;
        if (slot != _ftSlot && on && _ftSlot >= 0) FtWaterfall.PushMark();
        _ftSlot = slot;
        double w = (FtProgress.Parent as Control)?.Bounds.Width ?? 0;
        FtProgress.Width = on ? Math.Round((t - slot) * w) : 0;
        float lv = _dec?.Stats.Level ?? 0;
        string level = !on ? "in attesa" : lv > 0 ? $"livello {20 * Math.Log10(lv):0} dB" : "nessun segnale";
        double left = (slot + 1 - t) * Ft4Codec.SlotS;
        bool wait = _ftTx is { Enabled: true, Transmitting: false } tx && (slot + 1) % 2 == 0 == tx.Even;
        FtState.Text = DateTime.UtcNow < _ftNoteUntil ? _ftNote
                     : $"Rx {FtWaterfall.MarkerHz:0} · Tx {FtWaterfall.TxMarkerHz:0} Hz · " + (wait ? $"TX fra {left:0} s" : level);
        ToolTip.SetTip(FtState, FtState.Text);
    }

    private void AddFtRow(DecodedFrame f)
    {
        if (f.Decoder == DecoderCatalog.Ft4 && FtCqOnly.IsChecked == true && !FtRow.IsCq(f.Text) && !FtRow.IsMine(f.Text, _set.Callsign)) return;
        var row = new FtRow(f, _set.UseLocalTime, _set.Callsign);
        // in ordine di periodo: una decodifica può arrivare quando la nostra trasmissione seguente è già in lista
        int at = _ftRows.Count;
        while (at > 0 && !(_ftRows[at - 1].Frame is { } p && p.Utc <= f.Utc)) at--;
        if (at > 0 && _ftRows[at - 1].Frame!.Utc != f.Utc) _ftRows.Insert(at++, new FtRow());
        _ftRows.Insert(at, row);
        if (at == 0 && _ftRows.Count > 1 && !_ftRows[1].IsSeparator) _ftRows.Insert(1, new FtRow());
        while (_ftRows.Count > 1500) _ftRows.RemoveAt(0);
        FtLog.ScrollIntoView(_ftRows[^1]);
    }

    private void FillFtRows()
    {
        _ftRows.Clear();
        if (_logDecoder == DecoderCatalog.Ft4) foreach (var f in _packets.Select(r => r.Frame).Concat(_ftSent).OrderBy(f => f.Utc)) AddFtRow(f);
    }

    private void OnFtRow(object? sender, SelectionChangedEventArgs e)
    {
        if (FtLog.SelectedItem is FtRow { Frame: { } f }) FtWaterfall.MarkerHz = Math.Round(f.FreqHz);
        if (FtLog.SelectedItem is FtRow { Frame: null }) FtLog.SelectedItem = null;
    }

    private void OnFtMonitor(object? sender, RoutedEventArgs e)
    {
        if (!_decUpdating) DecoderToggle.IsChecked = FtMonitor.IsChecked;
    }

    private void OnFtErase(object? sender, RoutedEventArgs e)
    {
        _allPackets.RemoveAll(r => r.Frame.Decoder == DecoderCatalog.Ft4);
        if (_logDecoder == DecoderCatalog.Ft4) _packets.Clear();
        _ftSent.Clear();
        _ftRows.Clear();
        (_dec as Ft4Decoder)?.Forget();
        ShowDecoderState();
    }

    private void OnFtDecode(object? sender, RoutedEventArgs e) => (_dec as Ft4Decoder)?.DecodeAgain();

    private void OnFtCqOnly(object? sender, RoutedEventArgs e) => FillFtRows();

    /// <summary>
    /// Per la sorgente simulata: quattro periodi FT4 (30 s ripetuti, allineati all'UTC) con un QSO, dei CQ a livelli diversi
    /// e una chiamata al proprio nominativo. Null se il decoder acceso sull'SDR non è l'FT4.
    /// </summary>
    private float[]? SimFt4Iq()
    {
        if (!_decKey.StartsWith(DecoderCatalog.Ft4 + "|SDR", StringComparison.Ordinal)) return null;
        return _simFt4 ??= BuildSimFt4(_ftTx?.Enabled != true, _ftTx?.Enabled == true ? FtSimPartner : "", null);
    }

    /// <param name="calls">Comprende le chiamate al proprio nominativo.</param>
    /// <param name="mute">Nominativo che tace (il corrispondente simulato, mentre risponde).</param>
    /// <param name="extra">Un messaggio in più.</param>
    private float[] BuildSimFt4(bool calls, string mute, (int Slot, string Text, double Hz, double Amp)? extra)
    {
        const int fs = 48000;
        string me = _set.Callsign.Trim().Length > 0 ? _set.Callsign.Trim().ToUpperInvariant() : "I2KBD";
        (int Slot, string Text, double Hz, double Amp)[] sig =
        [
            (0, "CQ K1ABC FN42", 700, 0.5), (0, "CQ G0XYZ IO91", 1450, 0.12), (0, "W9XYZ PA9XYZ JO22", 2250, 0.25),
            (1, "K1ABC W9XYZ EN37", 700, 0.3), (1, $"{me} G0XYZ -09", 1450, 0.12), (1, "CQ DX JA9XYZ PM86", 1900, 0.05),
            (2, "W9XYZ K1ABC R-11", 700, 0.5), (2, "CQ G0XYZ IO91", 1450, 0.12), (2, "W9XYZ PA9XYZ R-04", 2250, 0.25),
            (3, "K1ABC W9XYZ RR73", 700, 0.3), (3, $"{me} G0XYZ RR73", 1450, 0.12), (3, "CQ DX JA9XYZ PM86", 1900, 0.05),
        ];
        var y = new float[2 * 30 * fs];
        var all = sig.Where(s => (calls || !s.Text.StartsWith(me + " ", StringComparison.Ordinal))
                                 && (mute.Length == 0 || s.Text.Split(' ') is var w && !w.Skip(1).Contains(mute)));
        if (extra is { } x) all = all.Append(x);
        foreach (var (slot, text, hz, amp) in all)
        {
            if (FtxMessage.Encode(text) is not { } b) continue;
            var (ph, am) = Ft4Codec.Waveform(Ft4Codec.Tones(b), hz, fs);
            int o = (int)((slot * Ft4Codec.SlotS + 0.5) * fs);
            for (int i = 0; i < ph.Length; i++)
            {
                y[2 * (o + i)] += (float)(amp * am[i] * Math.Cos(ph[i]));
                y[2 * (o + i) + 1] += (float)(amp * am[i] * Math.Sin(ph[i]));
            }
        }
        return y;
    }

    // ---- galleria SSTV

    /// <summary>
    /// Le ultime 9 immagini della cartella SSTV (anche di sessioni precedenti), in miniatura 3 × 3 accanto
    /// all'immagine in arrivo; clic su una miniatura: apre il PNG.
    /// </summary>
    private void RefreshGallery(bool force = false)
    {
        bool sstv = _logDecoder == DecoderCatalog.Sstv;
        List<string> files = [];
        if (sstv)
        {
            try
            {
                var dir = new DirectoryInfo(_set.SstvFolderPath);
                if (dir.Exists)
                    files = dir.GetFiles("*.png").OrderByDescending(f => f.LastWriteTimeUtc).Take(9).Select(f => f.FullName).ToList();
            }
            catch (Exception ex) { StatusText.Text = "Immagini SSTV: " + ex.Message; }
        }
        if (!force && files.SequenceEqual(_galleryFiles)) return;
        _galleryFiles = files;
        foreach (var c in SstvGallery.Children.OfType<Border>())
            if (c.Child is Image { Source: Avalonia.Media.Imaging.Bitmap b }) b.Dispose();
        SstvGallery.Children.Clear();
        _lastSstvFile ??= files.FirstOrDefault();
        foreach (var path in files)
        {
            Avalonia.Media.Imaging.Bitmap? bmp = null;
            try
            {
                using var s = File.OpenRead(path);
                bmp = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(s, 240, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
            }
            catch { }
            var cell = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#05070A")),
                BorderBrush = new SolidColorBrush(Color.Parse("#2A3340")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(0, 0, 6, 6),
                ClipToBounds = true,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new Image { Source = bmp, Stretch = Stretch.Uniform },
            };
            var when = File.GetLastWriteTime(path);
            ToolTip.SetTip(cell, $"{Path.GetFileName(path)}\nsalvata {when:dd/MM/yyyy HH:mm:ss}\nclic: apri l'immagine");
            string p = path;
            cell.Tapped += (_, _) => OpenSstv(p);
            SstvGallery.Children.Add(cell);
        }
        SizeGallery();
        ShowDecoderState();
    }

    /// <summary>Celle 4:3 alte un terzo del riquadro (o larghe un terzo, se il riquadro è stretto).</summary>
    private void SizeGallery()
    {
        double h = LogPanel.Bounds.Height, w = LogPanel.Bounds.Width;
        if (h <= 0 || w <= 0) return;
        double ch = h / 3, cw = ch * 4 / 3;
        if (3 * cw > w) { cw = w / 3; ch = cw * 3 / 4; }
        SstvGallery.Width = 3 * cw;
        SstvGallery.Height = 3 * ch;
    }

    // ---- parametri SSTV

    private void ApplySstvParams(IAudioDecoder dec)
    {
        if (dec is not SstvDecoder s) return;
        s.ForcedMode = SstvModes.ByName(_set.SstvMode);
        s.Filter = Enum.TryParse<SstvFilter>(_set.SstvFilter, out var f) ? f : SstvFilter.Auto;
        s.AutoSlant = _set.SstvSlant;
    }

    private void OnSstvParam(object? sender, RoutedEventArgs e)
    {
        if (_decUpdating || SstvModeBox is null) return;
        _set.SstvMode = (SstvModeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        _set.SstvFilter = (SstvFilterBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Auto";
        _set.SstvSlant = SstvSlantToggle.IsChecked == true;
        if (_dec is { } d) ApplySstvParams(d);
    }

    private void OnSstvFinish(object? sender, RoutedEventArgs e) => (_dec as SstvDecoder)?.RequestFinish();

    /// <summary>Etichette del riquadro: AX.25 (Da, A · via, Byte) o SSTV (Modo, Righe, SNR video).</summary>
    private void PkLabels(string decoder)
    {
        bool sstv = decoder == DecoderCatalog.Sstv;
        PkFromLabel.Text = sstv ? "Modo" : "Da";
        PkToLabel.Text = sstv ? "Righe" : "A · via";
        PkLenLabel.Text = sstv ? "SNR" : "Byte";
        ToolTip.SetTip(PkLenLabel, sstv ? "SNR video: escursione nero-bianco (800 Hz) sul rumore di frequenza nei sincronismi" : null);
    }

    private static string PkTitleFor(string decoder) =>
        decoder == DecoderCatalog.Sstv ? "ULTIMA IMMAGINE" : decoder == DecoderCatalog.AfskText ? "ULTIMA RIGA" : "ULTIMO PACCHETTO";

    /// <summary>Riquadro senza ancora nulla di ricevuto dal decoder in uso.</summary>
    private void ShowNoPacket(string decoder)
    {
        PkTitle.Text = PkTitleFor(decoder);
        PkLabels(decoder);
        PkFrom.Text = PkTo.Text = PkTime.Text = PkLen.Text = PkInfo.Text = "";
        ToolTip.SetTip(PkInfo, null);
    }

    private void OpenSstv(string? path)
    {
        if (path is null || !File.Exists(path)) { StatusText.Text = "SSTV: nessuna immagine salvata"; return; }
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void ShowLastPacket(DecodedFrame f)
    {
        bool sstv = f.Decoder == DecoderCatalog.Sstv;
        string tlm = "";
        PkTitle.Text = PkTitleFor(f.Decoder);
        PkLabels(f.Decoder);
        var body = f.Bytes.AsSpan(0, Math.Max(0, f.Bytes.Length - 2));
        PkTime.Text = (_set.UseLocalTime ? f.Utc.ToLocalTime() : f.Utc).ToString("HH:mm:ss");
        PkLen.Text = f.Bytes.Length.ToString(It);
        if (sstv)
        {
            // testo: "[Modo] L×A[ · R righe su A] · N s"
            int e = f.Text.IndexOf(']');
            PkFrom.Text = f.Text.StartsWith('[') && e > 1 ? f.Text[1..e] : "SSTV";
            var rows = System.Text.RegularExpressions.Regex.Match(f.Text, @"(\d+) righe su (\d+)");
            var size = System.Text.RegularExpressions.Regex.Match(f.Text, @"\d+×(\d+)");
            PkTo.Text = rows.Success ? $"{rows.Groups[1].Value} su {rows.Groups[2].Value}"
                      : size.Success ? $"{size.Groups[1].Value} su {size.Groups[1].Value}" : "—";
            PkLen.Text = double.IsFinite(f.SnrDb) ? $"{f.SnrDb:0} dB" : "—";
            PkInfo.Text = e > 0 ? f.Text[(e + 1)..].Trim() : f.Text;
        }
        else if (f.Decoder == DecoderCatalog.AfskText)
        {
            PkFrom.Text = "testo ASCII";
            PkTo.Text = "—";
            PkInfo.Text = f.Text;
        }
        else if (DecoderCatalog.IsRaw(f.Decoder))
        {
            PkFrom.Text = "trama grezza";
            PkTo.Text = "—";
            PkLen.Text = body.Length.ToString(It);
            PkInfo.Text = f.Text;
        }
        else if (Ax25.TryParse(body, out var src, out var dst, out var path, out _, out _, out _))
        {
            PkFrom.Text = src;
            PkTo.Text = dst + (path.Count > 0 ? " · " + string.Join(",", path) : "");
            int colon = f.Text.IndexOf(':');
            PkInfo.Text = colon >= 0 ? f.Text[(colon + 1)..] : f.Text;
        }
        else if (FuncubeTlm.Parse(f.Bytes) is { } t)
        {
            PkFrom.Text = t.Satellite;
            PkTo.Text = t.FrameType + (t.FrameType[0] switch { 'W' => " · orbita", 'H' => " · alta ris.", _ => " · messaggio" });
            PkInfo.Text = t.Panel();
            tlm = t.Details() + "\n";
        }
        else
        {
            PkFrom.Text = PkTo.Text = "—";
            PkInfo.Text = f.Text;
        }
        ToolTip.SetTip(PkInfo, f.Decoder == DecoderCatalog.Sstv
            ? f.Text + (_sstvFiles.TryGetValue(f, out var file) ? "\n" + file : "")
            : (tlm.Length > 0 ? tlm : f.Text + "\n") + Ax25.Hex(f.Bytes));
    }

    private void SavePacket(DecodedFrame f)
    {
        try
        {
            Directory.CreateDirectory(PacketFolder);
            string sat = _set.SdrTerra ? TerraName : Selected?.Name ?? "";
            string data = Convert.ToHexString(DecoderCatalog.IsRaw(f.Decoder) ? f.Bytes.AsSpan(0, f.Bytes.Length - 2) : f.Bytes);      // KISS: senza FCS
            if (f.Decoder == DecoderCatalog.Sstv)
            {
                // l'immagine in un file PNG (cartella sstv); nel registro di testo il nome del file
                string dir = _set.SstvFolderPath;
                Directory.CreateDirectory(dir);
                string safe = System.Text.RegularExpressions.Regex.Replace(sat.Length > 0 ? sat : "sstv", @"[^\p{L}\p{N}-]+", "_").Trim('_');
                string mode = f.Text.StartsWith('[') && f.Text.IndexOf(']') is > 1 and var e ? f.Text[1..e].Replace(' ', '_') : "SSTV";
                string path = Path.Combine(dir, $"{f.Utc:yyyy-MM-dd_HHmmss}_{safe}_{mode}.png");
                File.WriteAllBytes(path, f.Bytes);
                _sstvFiles[f] = path;
                _lastSstvFile = path;
                data = path;
                ShowLastPacket(f);
                RefreshGallery();
            }
            string text = f.Decoder == DecoderCatalog.Ft4 ? string.Create(CultureInfo.InvariantCulture, $"DT {f.Dt:0.0} {f.FreqHz:0} Hz {f.Text}") : f.Text;
            string file = DecodeLog.FileName(f.Decoder, f.Text);
            if (!_logPending.TryGetValue(file, out var lines)) _logPending[file] = lines = [];
            lines.Add(DecodeLog.Line(f.Utc, sat, f.Decoder, f.SnrDb, text, data));
            FlushDecodeLog();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Registro dei pacchetti: " + ex.Message;
        }
    }

    private readonly Dictionary<string, List<string>> _logPending = [];
    private DateTime _logRetry;

    /// <summary>Scrive le righe in attesa. Un file aperto in Excel è bloccato: le righe restano qui e si riprova ogni 10 s.</summary>
    private void FlushDecodeLog()
    {
        foreach (var (file, lines) in _logPending.ToList())
            try
            {
                DecodeLog.Append(PacketFolder, file, lines);
                _logPending.Remove(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                StatusText.Text = $"{file} è aperto in un altro programma: {lines.Count} righe in attesa di essere scritte";
            }
        _logRetry = DateTime.UtcNow.AddSeconds(10);
    }

    private void OpenPacketFolder()
    {
        try
        {
            Directory.CreateDirectory(PacketFolder);
            Process.Start(new ProcessStartInfo(PacketFolder) { UseShellExecute = true });
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    // ---- stato a video

    /// <summary>Perché dal satellite scelto adesso non può arrivare nulla; null se si sta davvero ascoltando.</summary>
    private List<string>? DecoderDeaf()
    {
        var why = new List<string>();
        var t = ChosenTargetNow();
        if (_set.DecoderInput == "SDR")
        {
            if (_autoRun is { } a) why.Add($"l'SDR sta seguendo {a.Sat.Name} per AUTO. Spegni AUTO nella scheda Auto");
            else if (HeldWindow() is { } w && t is not null && !w.Hears(t.RxHz)) why.Add("l'SDR è fermo sulla finestra di AUTO. Spegni AUTO nella scheda Auto");
        }
        if (!_set.SdrTerra && !FtSim && _replay is null && t is { InView: false }) why.Add("il satellite è sotto l'orizzonte");
        return why.Count > 0 ? why : null;
    }

    /// <summary>Tasto ATTIVO o APRI, messaggio del registro vuoto, contatore.</summary>
    private void ShowDecoderState()
    {
        var tx = CurrentTx;
        string tag = DecoderTag(tx);
        int ext = ExternalIndex(tag);
        DecoderToggle.IsVisible = ext < 0;
        DecoderOpenButton.IsVisible = ext >= 0;
        string name = EffectiveDecoder(tx);
        string msg;
        if (ext >= 0)
        {
            var a = _set.Apps[ext];
            ToolTip.SetTip(DecoderOpenButton, $"Apre {a.Name} ({a.Command.Trim()}), o ne porta avanti la finestra se è già aperto");
            msg = $"Programma esterno: {a.Name}.\nAPRI lo avvia, o ne porta avanti la finestra. L'audio gli arriva da un cavo virtuale "
                  + "scelto come «Uscita audio» nella scheda SDR delle impostazioni, oppure dalla scheda audio della radio.";
        }
        else if (!_set.DecoderActive)
            msg = "Decoder spento: ATTIVO per ascoltare.";
        else if (name.Length == 0)
            msg = tx is null ? "Scegli un satellite e un trasmettitore." : $"{AutoDecoder(tx).Why}.\nSi può scegliere a mano un decoder nel selettore.";
        else if (_decError.Length > 0)
            msg = "Decoder non avviato: " + _decError;
        else if (_set.DecoderInput == "SDR" && _sdr is null)
            msg = $"{name}: in attesa dell'SDR (tasto SDR in alto, poi START).";
        else
            msg = $"In ascolto: {name} su {(_set.DecoderInput == "SDR" ? "SDR" : _set.DecoderInput)}.\nI pacchetti compaiono qui e si registrano in {PacketFolder}.";
        bool gallery = _logDecoder == DecoderCatalog.Sstv && name == DecoderCatalog.Sstv && ext < 0;
        if (gallery && _set.DecoderActive && _decError.Length == 0 && !(_set.DecoderInput == "SDR" && _sdr is null))
            msg = $"In ascolto: SSTV su {(_set.DecoderInput == "SDR" ? "SDR" : _set.DecoderInput)}.\nLe immagini ricevute compaiono qui in miniatura e si salvano in {_set.SstvFolderPath}.";
        if (name == DecoderCatalog.AfskText && _dec is not null)
            msg = $"In ascolto: testo ASCII in AFSK 1200 su {(_set.DecoderInput == "SDR" ? "SDR" : _set.DecoderInput)}, come UO-11.\nLe righe compaiono qui e si registrano in {PacketFolder}.";
        if (name == DecoderCatalog.Cw && _dec is not null)
            msg = _set.DecoderInput != "SDR"
                ? $"In ascolto: CW su {_set.DecoderInput}, nota fra 400 e 1400 Hz.\nIl testo compare qui e si registra in {PacketFolder}."
                : (_sdrModeCw switch
                  {
                      Core.Sdr.DemodMode.Usb => "In ascolto: CW sull'SDR, da 300 Hz sotto a 2700 Hz sopra il cursore (USB).",
                      Core.Sdr.DemodMode.Lsb => "In ascolto: CW sull'SDR, da 2700 Hz sotto a 300 Hz sopra il cursore (LSB).",
                      _ => "In ascolto: CW sull'SDR, entro 800 Hz dal cursore.",
                  }) + (_dec.Stats.Locked ? "" : "\nNessuna nota per ora: porta il cursore sulla traccia del segnale.")
                  + $"\nIl testo compare qui e si registra in {PacketFolder}.";
        bool ft4 = name == DecoderCatalog.Ft4 && ext < 0;
        if (ft4 && _dec is not null)
            msg = $"In ascolto: FT4 su {_set.DecoderInput}, audio da 100 a 2900 Hz"
                  + (_set.DecoderInput == "SDR" ? " dal cursore (sopra in USB, sotto in LSB)" : "")
                  + $".\nPeriodi di 7,5 s: l'orologio del PC deve essere giusto entro mezzo secondo.\nI messaggi compaiono qui e si registrano in {PacketFolder}.";
        if (ext < 0 && _dec is not null && DecoderDeaf() is { } deaf)
            msg = $"{name} è acceso, ma adesso non può ricevere {(_set.SdrTerra ? "niente" : Selected?.Name)}:\n{string.Join(".\n", deaf)}.";
        DecoderEmpty.Text = msg;
        FtPanel.IsVisible = ft4;
        CwPanel.IsVisible = name == DecoderCatalog.Cw && ext < 0;
        bool ap = ext < 0 && ApOn, apLog = ap && _logDecoder == DecoderCatalog.Ax25Afsk1200;
        ApPanel.IsVisible = ap;
        ApBox.IsVisible = apLog && _apRows.Count > 0;
        ApViewButton.IsVisible = name == DecoderCatalog.Ax25Afsk1200 && ext < 0;
        SignalPanel.IsVisible = !ft4 && !CwPanel.IsVisible && !ap;
        FtBox.IsVisible = ft4 && _ftRows.Count > 0;
        bool wasUpdating = _decUpdating;
        _decUpdating = true;
        FtMonitor.IsChecked = _set.DecoderActive;
        _decUpdating = wasUpdating;
        bool cwLog = _logDecoder == DecoderCatalog.Cw && ext < 0;
        DecoderEmpty.IsVisible = gallery ? _galleryFiles.Count == 0
                               : ft4 ? _ftRows.Count == 0
                               : apLog ? _apRows.Count == 0
                               : ext >= 0 || (_packets.Count == 0 && !(cwLog && _dec is CwDecoder { Pending.Length: > 0 }));
        DecoderLog.IsVisible = !(ext >= 0) && !gallery && !cwLog && !ft4 && !apLog;
        CwScroll.IsVisible = cwLog;
        SstvGallery.IsVisible = gallery;
        int bad = _decBadBase + (_dec?.Stats.BadFrames ?? 0);
        int good = _logDecoder.Length > 0 ? _allPackets.Count(r => r.Frame.Decoder == _logDecoder) : _decGood;
        bool img = _logDecoder == DecoderCatalog.Sstv;
        DecoderCount.Text = $"{good} {(img ? good == 1 ? "immagine" : "immagini" : _logDecoder is DecoderCatalog.Cw or DecoderCatalog.AfskText ? good == 1 ? "riga" : "righe" : good == 1 ? "pacchetto" : "pacchetti")} · {bad} {(_logDecoder is DecoderCatalog.Sstv or DecoderCatalog.Cw ? bad == 1 ? "scartata" : "scartate" : bad == 1 ? "scartato" : "scartati")}";
        if (ft4)
            DecoderCount.Text = $"{good} {(good == 1 ? "messaggio" : "messaggi")}" + (_ftLastCount >= 0 && _dec is not null ? $" · ultimo periodo {_ftLastCount}" : "");
        ToolTip.SetTip(DecoderToggle, $"Acceso: il decoder ascolta e registra i pacchetti (anche con la scheda chiusa)\n{DecoderCount.Text}");
    }

    /// <summary>Dal Tick (500 ms): scelta, ricostruzione, occhio e contatori.</summary>
    private void DecoderTick()
    {
        if (!_ready) return;
        if (_logPending.Count > 0 && DateTime.UtcNow >= _logRetry) FlushDecodeLog();
        SyncDecoderChoices();
        DecoderSync();
        if (_dec is null)
        {
            DecSync.Text = "—";
            DecSync.Foreground = Palette.Dim;
            DecLevel.Text = DecSnr.Text = "";
        }
        else if (DecoderBody.IsVisible)
        {
            bool locked = _dec.Stats.Locked;
            DecSync.Text = locked ? "agganciato" : "in cerca";
            DecSync.Foreground = locked ? Palette.Green : Palette.Dim;
            float lv = _dec.Stats.Level;
            DecLevel.Text = lv > 0 ? $"livello {20 * Math.Log10(lv):0} dB" : "nessun segnale";
            bool img = _dec is SstvDecoder;
            DecSnr.Text = double.IsFinite(_decLastSnr) ? $"SNR {(img ? "ultima immagine" : "ultimo pacchetto")} {_decLastSnr:0} dB"
                        : img ? "nessuna immagine" : "nessun pacchetto";
            if (_dec is IEyeSource a)
            {
                var (v, p) = a.Eye();
                // ~40 bit a 1200 bit/s (40 campioni per bit), ~320 a 9600 (5 per bit, tracce più spezzate)
                int n = Math.Min(1600, v.Length);
                Eye.SetData(v[^n..], p[^n..], locked);
            }
            else if (_dec is IScopeSource sc)
            {
                var v = sc.Scope();                                   // ~4 s d'inviluppo, la soglia a metà altezza
                Eye.SetScope(v, locked);
            }
        }
        ShowDecoderState();
    }

    /// <summary>All'AOS del satellite seguito, con il decoder acceso, la scheda Decoder; dopo il LOS i Passaggi.</summary>
    private void DecoderAos(int noradId, bool inView)
    {
        if (!_set.SdrTerra && _decView is { } v && v.Id == noradId && v.InView != inView && _set.DecoderAutoTab && _decKey.Length > 0)
        {
            if (inView) TabDecoder.IsChecked = true;
            else if (TabDecoder.IsChecked == true) TabPasses.IsChecked = true;
        }
        _decView = (noradId, inView);
    }

    /// <summary>
    /// Segnale di prova per la sorgente simulata, secondo il decoder acceso sull'SDR (null: nessuno): audio da
    /// modulare in FM, oppure (Baseband vero: BPSK, CW) inviluppo in banda base che moltiplica la portante.
    /// </summary>
    private (float[]? Audio, bool Baseband) SimDecoderAudio()
    {
        if (_decKey.StartsWith(DecoderCatalog.Ax25Afsk1200 + "|SDR", StringComparison.Ordinal) || _decKey.StartsWith(DecoderCatalog.KissAfsk1200 + "|SDR", StringComparison.Ordinal)) return (_simAfsk ??= SimAfskAudio(), false);
        if (_decKey.StartsWith(DecoderCatalog.AfskText + "|SDR", StringComparison.Ordinal)) return (_simText ??= SimTextAudio(), false);
        if (_decKey.StartsWith(DecoderCatalog.Ax25G3ruh9600 + "|SDR", StringComparison.Ordinal) || _decKey.StartsWith(DecoderCatalog.KissG3ruh9600 + "|SDR", StringComparison.Ordinal)) return (_simG3ruh ??= SimG3ruhAudio(), false);
        if (_decKey.StartsWith(DecoderCatalog.Bpsk1200 + "|SDR", StringComparison.Ordinal)) return (_simBpsk ??= SimBpskBaseband(), true);
        if (_decKey.StartsWith(DecoderCatalog.Cw + "|SDR", StringComparison.Ordinal)) return (_simCw ??= SimCwKeying(), true);
        if (_decKey.StartsWith(DecoderCatalog.Sstv + "|SDR", StringComparison.Ordinal)) return (_simSstv ??= SimSstvAudio(), false);
        return (null, false);
    }

    /// <summary>
    /// Per la sorgente simulata, 30 s ripetuti: prima la telemetria FUNcube, tre trame AO-40 FEC di seguito in
    /// DBPSK continua (13 s), poi tre trame AX.25 BPSK 1200 ogni 5 s con la portante spenta fra l'una e l'altra.
    /// </summary>
    private static float[] SimBpskBaseband()
    {
        var mod = new BpskModulator(48000);
        var env = new List<float>();
        var rnd = new Random(26);
        var bits = new List<byte>();
        for (int i = 0; i < 600; i++) bits.Add((byte)rnd.Next(2));
        for (int f = 0; f < 3; f++)
        {
            // valori inventati ma plausibili; l'ultima delle tre è una trama con messaggio (FM1)
            var v = new Dictionary<string, int>
            {
                ["pv1"] = 4820 + 10 * f, ["pv2"] = 4790, ["pv3"] = 1210, ["ipv"] = 312 + 6 * f, ["vbat"] = 8140 + 5 * f, ["isys"] = 208 + f,
                ["reboot"] = 11, ["tb1"] = 12, ["tb2"] = 13, ["tb3"] = 12, ["tbat"] = 9, ["ppt"] = 1,
                ["txp"] = 700, ["txm"] = 812, ["typ"] = 735, ["tym"] = 790, ["v3"] = 826, ["i3"] = 58, ["v5"] = 836,
                ["dopp"] = 163, ["rssi"] = 182, ["trf"] = 212, ["irx"] = 60, ["itx3"] = 85, ["itx5"] = 90,
                ["prev"] = 14, ["pfwd"] = 205, ["tpa"] = 189, ["ipa"] = 210, ["dep0"] = 1, ["dep1"] = 1, ["dep2"] = 1, ["dep3"] = 1,
                ["seq"] = 731455 + f, ["cmdok"] = 1, ["okasib"] = 1, ["okeps"] = 1, ["okpa"] = 1, ["okrf"] = 1, ["okmse"] = 1, ["okantb"] = 1, ["okanta"] = 1,
            };
            bits.AddRange(Ao40Fec.Encode(FuncubeTlm.Build(f == 2 ? 13 : 11 + f, v, f == 2 ? "GROUNDSAT SIM - TELEMETRIA SIMULATA" : "")));
        }
        env.AddRange(mod.Baseband(BpskModulator.Differential(bits)));
        env.AddRange(new float[48000 * 15 - env.Count]);
        for (int i = 3; i < 6; i++)
        {
            var f = i % 2 == 0
                ? Ax25.BuildUi("GSSIM-12", "TLM", [], $"T#{i - 2:000},7.94V,210mA,9.0C,modo BPSK 1200, trama AX.25 simulata {i - 2} di 3")
                : Ax25.BuildUi("GSSIM-12", "CQ", [], $">Prova BPSK 1200 bit/s, decoder interno di GroundSat ({i - 2} di 3)");
            var a = mod.Baseband(HdlcEncoder.Tones(f, 48, 4));
            env.AddRange(a);
            env.AddRange(new float[48000 * 5 - a.Length]);
        }
        return env.ToArray();
    }

    /// <summary>Per la sorgente simulata: l'immagine di prova in Robot 36 (37 s), poi silenzio, in 45 s ripetuti.</summary>
    private static float[] SimSstvAudio()
    {
        var m = SstvModes.ByName("Robot 36")!;
        var y = SstvEncoder.Audio(m, SstvEncoder.TestCard(m.Width, m.Height), 48000, 1, 0, amplitude: 0.6);
        var all = new float[48000 * 45];
        Array.Copy(y, all, Math.Min(y.Length, all.Length));
        return all;
    }

    /// <summary>Per la sorgente simulata: qualche riga di testo ASCII in AFSK, come UO-11, in 15 s ripetuti.</summary>
    private static float[] SimTextAudio()
    {
        var y = AfskTextModulator.Modulate("GROUNDSAT SIM  TESTO ASCII IN AFSK 1200\r\n00519D01413702676503661604046605034\r\n" +
                                           "SENZA PROTOCOLLO, COME I BOLLETTINI DI UO-11\r\n73 DE GSSIM\r\n", 48000);
        var all = new float[48000 * 15];
        Array.Copy(y, all, Math.Min(y.Length, all.Length));
        return all;
    }

    /// <summary>Per la sorgente simulata: un beacon CW a 20 wpm, poi silenzio, in 30 s ripetuti (inviluppo 0…1).</summary>
    private static float[] SimCwKeying()
    {
        var env = Morse.Keying("CQ CQ DE GSSIM GSSIM TLM 731 455 129 K", 20, 48000, 1, 0);
        var all = new float[48000 * 30];
        Array.Copy(env, all, Math.Min(env.Length, all.Length));
        return all;
    }

    /// <summary>Per la sorgente simulata: sei trame G3RUH 9600 (telemetria e APRS) ogni 5 s, in 30 s ripetuti.</summary>
    private static float[] SimG3ruhAudio()
    {
        var mod = new G3ruhModulator(48000);
        var audio = new List<float>();
        for (int i = 0; i < 6; i++)
        {
            var f = i % 2 == 0
                ? Ax25.BuildUi("GSSIM-11", "TLM", [], $"T#{i + 1:000},8.21V,142mA,12.5C,modo 9600 G3RUH, trama simulata {i + 1} di 6")
                : Ax25.BuildUi("GSSIM-11", "CQ", ["ARISS"], $">Prova G3RUH 9600 bit/s, decoder interno di GroundSat ({i + 1})");
            var a = mod.Modulate(HdlcEncoder.Tones(f, 64, 4));
            audio.AddRange(a);
            audio.AddRange(Enumerable.Repeat(float.NaN, 48000 * 5 - a.Length));   // trasmettitore spento
        }
        return audio.ToArray();
    }

    /// <summary>Per la sorgente simulata: sei pacchetti APRS ogni 5 s, in 30 s d'audio ripetuti.</summary>
    private static float[] SimAfskAudio()
    {
        var mod = new Afsk1200Modulator(48000);
        var audio = new List<float>();
        for (int i = 0; i < 6; i++)
        {
            var f = i % 2 == 0
                ? Ax25.BuildUi("GSSIM", "APRS", ["ARISS"], $"=4530.00N/00910.00E-GroundSat, pacchetto simulato {i + 1} di 6")
                : Ax25.BuildUi("GSSIM-1", "CQ", ["ARISS"], $">Prova AFSK 1200 bit/s, decoder interno di GroundSat ({i + 1})");
            var a = mod.Modulate(HdlcEncoder.Tones(f, 40, 4), 0.9f);
            audio.AddRange(a);
            audio.AddRange(Enumerable.Repeat(float.NaN, 48000 * 5 - a.Length));   // trasmettitore spento
        }
        return audio.ToArray();
    }
}
