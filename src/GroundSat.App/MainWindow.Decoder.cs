// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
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
    private bool _pkLive;                                   // il riquadro mostra il testo CW in arrivo
    // SSTV: immagine a video, versione già copiata, file salvati
    private Avalonia.Media.Imaging.WriteableBitmap? _sstvBmp;
    private SstvImage? _sstvShown;
    private int _sstvVersion = -1;
    private string? _lastSstvFile;
    private readonly Dictionary<DecodedFrame, string> _sstvFiles = [];
    private (int Id, bool InView)? _decView;
    private float[]? _simAfsk, _simG3ruh, _simBpsk, _simCw, _simSstv;
    private readonly ObservableCollection<PacketRow> _packets = [];

    private static string PacketFolder => Path.Combine(AppSettings.Folder, "pacchetti");

    private void InitDecoder()
    {
        DecoderLog.ItemsSource = _packets;
        // il testo CW in arrivo si aggiorna ogni 100 ms: a 20 wpm una lettera dura circa mezzo secondo
        var live = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        // (e l'immagine SSTV riga per riga)
        live.Tick += (_, _) =>
        {
            if (!DecoderBody.IsVisible) return;
            if (_dec is CwDecoder cw) ShowLiveText(cw);
            ShowSstv(_dec as SstvDecoder);
        };
        live.Start();
        SstvBox.Tapped += (_, _) => OpenSstv(_lastSstvFile);
        DecoderLog.DoubleTapped += (_, _) =>
        {
            if (DecoderLog.SelectedItem is PacketRow { Frame: var f } && _sstvFiles.TryGetValue(f, out var path)) OpenSstv(path);
        };
        _decUpdating = true;
        DecoderToggle.IsChecked = _set.DecoderActive;
        FillDecoderInputs();
        _decUpdating = false;
        DecoderHead.SizeChanged += (_, e) => CompactDecoderHead(e.NewSize.Width);
        DecoderCount.DoubleTapped += (_, _) => OpenPacketFolder();
        ToolTip.SetTip(DecoderCount, $"Registro: {PacketFolder}\nDoppio clic: apre la cartella");
        (_set.BottomTab switch { 1 => TabDecoder, 2 => TabOther, _ => TabPasses }).IsChecked = true;
        SyncDecoderChoices(force: true);
        DecoderSync();
    }

    // ---- schede

    private void OnBottomTab(object? sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { IsChecked: true } rb || PassesHead is null) return;   // anche durante il caricamento
        // la scheda da chi accende: quella spenta lo segnala dopo, quindi rileggere le tre darebbe la vecchia
        int i = rb == TabDecoder ? 1 : rb == TabOther ? 2 : 0;
        PassesHead.IsVisible = PassesBody.IsVisible = i == 0;
        DecoderHead.IsVisible = DecoderBody.IsVisible = i == 1;
        OtherBody.IsVisible = i == 2;
        if (_ready) _set.BottomTab = i;
        if (i == 1) DecoderTick();
    }

    /// <summary>Testata stretta: prima spariscono le etichette, poi il contatore (resta nel suggerimento).</summary>
    private void CompactDecoderHead(double width)
    {
        DecLabel.IsVisible = DecInLabel.IsVisible = width >= 700;
        DecoderCount.IsVisible = width >= 600;
    }

    // ---- scelta del decoder e dell'ingresso

    private Transmitter? CurrentTx => (TxCombo.SelectedItem as TxItem)?.Tx;

    private static (string Name, string Why) AutoDecoder(Transmitter? tx) =>
        tx is null ? ("", "nessun trasmettitore selezionato") : DecoderCatalog.ForMode(tx.Mode, tx.Baud);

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
        if (_sdr is { } rx) rx.ChannelTap = null;
        _decAudio?.Dispose();
        _decAudio = null;
        if (_dec is { } d)
        {
            d.Frame -= OnDecodedFrame;
            _decBadBase += d.Stats.BadFrames;
        }
        _dec = null;
        Eye.Clear();
    }

    // ---- pacchetti

    private void OnDecodedFrame(DecodedFrame f) => Dispatcher.UIThread.Post(() => AddPacket(f));

    private void AddPacket(DecodedFrame f)
    {
        var row = new PacketRow(f, _set.UseLocalTime);
        _packets.Add(row);
        while (_packets.Count > 1000) _packets.RemoveAt(0);
        DecoderLog.ScrollIntoView(row);
        _decGood++;
        _decLastSnr = f.SnrDb;
        _decLastFrame = f;
        _pkLive = false;
        ShowLastPacket(f);
        SavePacket(f);
        ShowDecoderState();
    }

    /// <summary>
    /// CW: il testo della riga che sta arrivando, lettera per lettera, al posto dell'ultimo pacchetto
    /// («IN RICEZIONE»); finita la riga torna l'ultimo pacchetto, cioè la riga appena chiusa.
    /// </summary>
    private void ShowLiveText(CwDecoder cw)
    {
        string t = cw.Pending;
        if (t.Length == 0)
        {
            if (!_pkLive) return;
            _pkLive = false;
            PkTitle.Text = "ULTIMO PACCHETTO";
            if (_decLastFrame is { } f) ShowLastPacket(f);
            else PkFrom.Text = PkTo.Text = PkTime.Text = PkLen.Text = PkInfo.Text = "";
            return;
        }
        _pkLive = true;
        PkTitle.Text = double.IsFinite(cw.Wpm) ? $"IN RICEZIONE · {cw.Wpm:0} WPM" : "IN RICEZIONE";
        PkFrom.Text = PkTo.Text = "—";
        PkTime.Text = (_set.UseLocalTime ? DateTime.Now : DateTime.UtcNow).ToString("HH:mm:ss");
        PkLen.Text = t.Length.ToString(It);
        PkInfo.Text = t.Length > 120 ? "…" + t[^119..] : t;            // la coda, quella che sta arrivando
        ToolTip.SetTip(PkInfo, null);
    }

    /// <summary>
    /// SSTV: copia l'immagine nel riquadro a sinistra del registro quando cambia; mentre arriva, il riquadro
    /// dell'ultimo pacchetto diventa «IN RICEZIONE · modo» con le righe ricevute.
    /// </summary>
    private void ShowSstv(SstvDecoder? sd)
    {
        SstvBox.IsVisible = sd is not null;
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
            PkFrom.Text = PkTo.Text = "—";
            PkTime.Text = (_set.UseLocalTime ? img.StartUtc.ToLocalTime() : img.StartUtc).ToString("HH:mm:ss");
            PkLen.Text = "";
            PkInfo.Text = $"{img.Width}×{img.Height}, riga {img.Rows} su {img.Height}"
                          + (double.IsFinite(sd.VisSnrDb) ? $" · SNR video {sd.VisSnrDb:0} dB" : "");
            ToolTip.SetTip(PkInfo, null);
        }
        else if (_pkLive)
        {
            _pkLive = false;
            PkTitle.Text = "ULTIMO PACCHETTO";
            if (_decLastFrame is { } f) ShowLastPacket(f);
        }
    }

    private void OpenSstv(string? path)
    {
        if (path is null || !File.Exists(path)) { StatusText.Text = "SSTV: nessuna immagine salvata"; return; }
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void ShowLastPacket(DecodedFrame f)
    {
        PkTitle.Text = "ULTIMO PACCHETTO";
        var body = f.Bytes.AsSpan(0, Math.Max(0, f.Bytes.Length - 2));
        PkTime.Text = (_set.UseLocalTime ? f.Utc.ToLocalTime() : f.Utc).ToString("HH:mm:ss");
        PkLen.Text = f.Bytes.Length.ToString(It);
        if (Ax25.TryParse(body, out var src, out var dst, out var path, out _, out _, out _))
        {
            PkFrom.Text = src;
            PkTo.Text = dst + (path.Count > 0 ? " · " + string.Join(",", path) : "");
            int colon = f.Text.IndexOf(':');
            PkInfo.Text = colon >= 0 ? f.Text[(colon + 1)..] : f.Text;
        }
        else
        {
            PkFrom.Text = PkTo.Text = "—";
            PkInfo.Text = f.Text;
        }
        ToolTip.SetTip(PkInfo, f.Decoder == DecoderCatalog.Sstv
            ? f.Text + (_sstvFiles.TryGetValue(f, out var file) ? "\n" + file : "")
            : f.Text + "\n" + Ax25.Hex(f.Bytes));
    }

    private void SavePacket(DecodedFrame f)
    {
        try
        {
            Directory.CreateDirectory(PacketFolder);
            string sat = Selected?.Name ?? "";
            string data = Convert.ToHexString(f.Bytes);
            if (f.Decoder == DecoderCatalog.Sstv)
            {
                // l'immagine in un file PNG (cartella sstv); nel registro di testo il nome del file
                string dir = Path.Combine(PacketFolder, "sstv");
                Directory.CreateDirectory(dir);
                string safe = System.Text.RegularExpressions.Regex.Replace(sat.Length > 0 ? sat : "sstv", @"[^\p{L}\p{N}-]+", "_").Trim('_');
                string mode = f.Text.StartsWith('[') && f.Text.IndexOf(']') is > 1 and var e ? f.Text[1..e].Replace(' ', '_') : "SSTV";
                string path = Path.Combine(dir, $"{f.Utc:yyyy-MM-dd_HHmmss}_{safe}_{mode}.png");
                File.WriteAllBytes(path, f.Bytes);
                _sstvFiles[f] = path;
                _lastSstvFile = path;
                data = Path.GetFileName(path);
                ShowLastPacket(f);
            }
            string line = string.Join('\t', f.Utc.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture), sat, f.Decoder,
                                      double.IsFinite(f.SnrDb) ? f.SnrDb.ToString("0.0", CultureInfo.InvariantCulture) : "",
                                      f.Text, data);
            File.AppendAllText(Path.Combine(PacketFolder, f.Utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt"), line + "\n");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Registro dei pacchetti: " + ex.Message;
        }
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
        DecoderEmpty.Text = msg;
        DecoderEmpty.IsVisible = _packets.Count == 0 || ext >= 0;
        DecoderLog.IsVisible = !(ext >= 0);
        int bad = _decBadBase + (_dec?.Stats.BadFrames ?? 0);
        DecoderCount.Text = $"{_decGood} {(_decGood == 1 ? "pacchetto" : "pacchetti")} · {bad} {(bad == 1 ? "scartato" : "scartati")}";
        ToolTip.SetTip(DecoderToggle, $"Acceso: il decoder ascolta e registra i pacchetti (anche con la scheda chiusa)\n{DecoderCount.Text}");
    }

    /// <summary>Dal Tick (500 ms): scelta, ricostruzione, occhio e contatori.</summary>
    private void DecoderTick()
    {
        if (!_ready) return;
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
            DecSnr.Text = double.IsFinite(_decLastSnr) ? $"SNR ultimo pacchetto {_decLastSnr:0} dB" : "nessun pacchetto";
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
        if (_decView is { } v && v.Id == noradId && v.InView != inView && _set.DecoderAutoTab && _decKey.Length > 0)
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
        if (_decKey.StartsWith(DecoderCatalog.Ax25Afsk1200 + "|SDR", StringComparison.Ordinal)) return (_simAfsk ??= SimAfskAudio(), false);
        if (_decKey.StartsWith(DecoderCatalog.Ax25G3ruh9600 + "|SDR", StringComparison.Ordinal)) return (_simG3ruh ??= SimG3ruhAudio(), false);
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
            var d = new byte[Ao40Fec.DataBytes];
            rnd.NextBytes(d);
            d[0] = (byte)(0x80 | f);
            System.Text.Encoding.ASCII.GetBytes($"GROUNDSAT FUNCUBE SIM {f + 1}/3").CopyTo(d, 1);
            bits.AddRange(Ao40Fec.Encode(d));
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
            audio.AddRange(new float[48000 * 5 - a.Length]);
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
            audio.AddRange(new float[48000 * 5 - a.Length]);
        }
        return audio.ToArray();
    }
}
