// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text.Json;
using GroundSat.Core.Geo;

namespace GroundSat.App;

/// <summary>Impostazioni dell'utente, salvate in %APPDATA%\GroundSat\settings.json.</summary>
public sealed class AppSettings
{
    public string Callsign { get; set; } = "";
    /// <summary>QTH predefinito: centro di Milano, da cambiare in Impostazioni.</summary>
    public double QthLat { get; set; } = 45.4642;
    public double QthLon { get; set; } = 9.1900;
    public double QthAltM { get; set; } = 120;
    public double MinElevationDeg { get; set; }
    public double TleMaxAgeHours { get; set; } = 24;
    /// <summary>
    /// Ora locale (invece di UTC) per tabella dei passaggi, linea temporale e radar.
    /// Nome nuovo rispetto alla 0.1.x (LocalTimeInTables, predefinito UTC): un vecchio file
    /// salvato non impone più l'UTC.
    /// </summary>
    public bool UseLocalTime { get; set; } = true;
    /// <summary>«Plin plon» all'acquisizione del satellite seguito (sull'uscita audio dell'SDR).</summary>
    public bool AosChime { get; set; } = true;

    /// <summary>Satelliti preferiti (numeri NORAD): sulla mappa e nella tabella dei passaggi.</summary>
    /// <summary>Preferiti aggiunti in blocco dai consigliati: si possono togliere tutti insieme.</summary>
    public List<int> RecommendedAdded { get; set; } = [];
    public List<int> Favorites { get; set; } = [25544, 27607, 7530, 24278, 44909, 43017, 53106, 39444, 22825, 43678];
    public int SelectedId { get; set; } = 25544;
    /// <summary>Il satellite di prova APRS 144.800 è già stato messo fra i preferiti (una volta sola: poi decide l'utente).</summary>
    public bool TestSatelliteOffered { get; set; }
    /// <summary>I consigliati sono già entrati fra i preferiti, una volta sola: quelli tolti non tornano.</summary>
    public bool RecommendedOffered { get; set; }
    /// <summary>Trasmettitore scelto (uuid SatNOGS) per ogni satellite, numero NORAD → uuid.</summary>
    public Dictionary<int, string> SelectedTransmitter { get; set; } = [];
    /// <summary>Strategia Doppler scelta dall'operatore (Full, RxFixed, TxFixed, Iso).</summary>
    public string DopplerMode { get; set; } = "Full";

    // rotore GS-232 (ARCO, ERC-M, Yaesu…) o attraverso PstRotator
    public bool RotatorEnabled { get; set; }
    /// <summary>Gs232 (porta seriale) o PstRotator (UDP Control).</summary>
    public string RotatorType { get; set; } = "Gs232";
    public string RotatorPstHost { get; set; } = "127.0.0.1";
    public int RotatorPstPort { get; set; } = 12000;
    public string RotatorPort { get; set; } = "COM3";
    public int RotatorBaud { get; set; } = 9600;
    /// <summary>Il rotore muove anche l'elevazione (ERC-M); falso per l'ARCO solo azimut.</summary>
    public bool RotatorHasElevation { get; set; }
    /// <summary>Fine corsa dell'azimut: 360, o 450 con la sovrapposizione oltre il Nord.</summary>
    public double RotatorMaxAz { get; set; } = 360;
    public double RotatorToleranceDeg { get; set; } = 3;
    public double RotatorPrepositionMin { get; set; } = 2;
    public double RotatorParkAz { get; set; }
    public double RotatorParkEl { get; set; }

    // CAT radio (IC-7000, TS-2000, IC-9700)
    public bool CatEnabled { get; set; }
    /// <summary>Ic7000 (predefinita), Ts2000, Ic9700.</summary>
    public string CatRadio { get; set; } = "Ic7000";
    public string CatPort { get; set; } = "COM4";
    public int CatBaud { get; set; } = 19200;
    /// <summary>Indirizzo CI-V esadecimale (solo Icom): 70 per l'IC-7000, A2 per l'IC-9700.</summary>
    public string CatCivAddress { get; set; } = "70";
    /// <summary>Passo di aggiornamento delle frequenze (Hz).</summary>
    public int CatStepHz { get; set; } = 10;
    /// <summary>Radio half duplex (IC-7000): passo del TX sul VFO B in SSB/CW (in FM 500 Hz).</summary>
    public int CatTxStepHz { get; set; } = 50;
    /// <summary>La manopola della radio sposta la frequenza ascoltata nel transponder.</summary>
    public bool CatFollowDial { get; set; } = true;
    /// <summary>Imposta anche i modi (USB/LSB/FM/CW) al cambio di trasmettitore.</summary>
    public bool CatSetModes { get; set; } = true;

    // trasmissione FT4
    /// <summary>PTT: "Cat", "Rts", "Dtr" (porta <see cref="FtPttPort"/>) o "Vox".</summary>
    public string FtPtt { get; set; } = "Cat";
    public string FtPttPort { get; set; } = "COM1";
    /// <summary>Uscita audio verso la radio (nome WinMM); vuota = non scelta: non si trasmette.</summary>
    public string FtTxAudio { get; set; } = "";
    public double FtTxLevelDb { get; set; } = -12;
    public double FtTxHz { get; set; } = 1500;
    /// <summary>Livello del nero della cascata FT4 rispetto al rumore (dB): positivo = fondo più scuro.</summary>
    public int FtFloorDb { get; set; }
    /// <summary>Trasmette nei periodi pari (primo), altrimenti nei dispari.</summary>
    public bool FtTxEven { get; set; } = true;

    // radio tramite Hamlib (CatRadio = "Hamlib"): rigctld avviato da GroundSat o già in funzione
    /// <summary>Percorso di rigctld; vuoto = cercato da solo (Hamlib installato, WSJT-X).</summary>
    public string HamlibExe { get; set; } = "";
    /// <summary>Numero del modello Hamlib (rigctld -l); 1 = Dummy, per le prove.</summary>
    public int HamlibRig { get; set; } = 1;
    public string HamlibRigName { get; set; } = "Hamlib Dummy";
    /// <summary>"Split" (VFO A/B, half duplex) o "MainSub" (modo satellite, full duplex).</summary>
    public string HamlibVfo { get; set; } = "Split";
    /// <summary>Indirizzo CI-V esadecimale passato a rigctld (-c); vuoto = quello di Hamlib.</summary>
    public string HamlibCiv { get; set; } = "";
    /// <summary>Usa un rigctld già avviato (anche su un altro PC) invece di avviarlo.</summary>
    public bool HamlibExternal { get; set; }
    public string HamlibHost { get; set; } = "127.0.0.1";
    /// <summary>Porta TCP di rigctld: 4534, per non scontrarsi col server rigctld di GroundSat (4532).</summary>
    public int HamlibPort { get; set; } = 4534;

    // server per altri programmi (fase 4)
    public bool NetRigctld { get; set; }
    public int NetRigctldPort { get; set; } = 4532;
    public bool NetRotctld { get; set; }
    public int NetRotctldPort { get; set; } = 4533;
    public bool NetPstServer { get; set; }
    public int NetPstPort { get; set; } = 12000;
    /// <summary>I server accettano solo connessioni da questo PC.</summary>
    public bool NetLocalOnly { get; set; } = true;

    // ---- SDR (finestra SDR)
    /// <summary>"Airspy", "RtlSdr" o "Sim" (simulazione, senza hardware).</summary>
    public string SdrSource { get; set; } = "Airspy";
    /// <summary>Campioni I/Q al secondo (R2: 2,5 o 10 MS/s; Mini: 3 o 6).</summary>
    public int SdrSampleRate { get; set; } = 2_500_000;
    /// <summary>Lo stesso per l'RTL-SDR, che ha altre velocità: cambiando sorgente si ritrova la sua.</summary>
    public int RtlSampleRate { get; set; } = GroundSat.Core.Sdr.RtlSdrSource.DefaultRate;
    /// <summary>Velocità della sorgente scelta.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int SdrRate
    {
        get => SdrSource != "RtlSdr" ? SdrSampleRate
            : GroundSat.Core.Sdr.RtlSdrSource.SampleRates.Contains(RtlSampleRate) ? RtlSampleRate : GroundSat.Core.Sdr.RtlSdrSource.DefaultRate;
        set { if (SdrSource == "RtlSdr") RtlSampleRate = value; else SdrSampleRate = value; }
    }
    /// <summary>Preset di guadagno dell'Airspy: "Linearity" o "Sensitivity", passo 0…21.</summary>
    public string SdrGainMode { get; set; } = "Linearity";
    public int SdrGain { get; set; } = 14;
    /// <summary>Volume dell'audio demodulato, 0…100 (0 = muto).</summary>
    public int SdrVolume { get; set; } = 50;
    /// <summary>Uscita audio per nome WinMM; vuoto = predefinita di Windows.</summary>
    public string SdrAudioDevice { get; set; } = "";
    public bool SdrBiasTee { get; set; }
    /// <summary>Ampiezza della cascata: indice in MainWindow.SdrSpans.</summary>
    public int SdrSpanIndex { get; set; } = 3;
    /// <summary>Contrasto della cascata: indice in MainWindow.SdrContrasts.</summary>
    public int SdrContrastIndex { get; set; } = 3;
    /// <summary>Livello del nero della cascata rispetto al rumore (dB): positivo = fondo più scuro.</summary>
    public int SdrFloorDb { get; set; }
    /// <summary>Errore del clock dell'SDR in ppm (positivo = oscillatore veloce), corretto in sintonia.</summary>
    public double SdrPpm { get; set; }
    /// <summary>Cascata aperta sotto la mappa.</summary>
    public bool SdrPanel { get; set; }
    /// <summary>Scheda Passaggi con la cascata alta il doppio, senza linea temporale (tasto EXT).</summary>
    public bool PassesExt { get; set; }
    /// <summary>Modo della cascata scelto a mano per trasmettitore (uuid SatNOGS → USB/LSB/CW/FM); assente = automatico.</summary>
    public Dictionary<string, string> SdrModeByTx { get; set; } = [];
    /// <summary>Trasmettitori (uuid) con la cascata senza Doppler: cursore fermo sulla frequenza nominale.</summary>
    public List<string> SdrNoDopplerTx { get; set; } = [];
    /// <summary>TERRA: l'SDR ascolta <see cref="SdrTerraHz"/>, senza satellite e senza Doppler.</summary>
    public bool SdrTerra { get; set; }
    public double SdrTerraHz { get; set; } = 144_300_000;

    // vista della mappa, ritrovata alla riapertura
    public double MapCenterLon { get; set; } = double.NaN;
    public double MapCenterLat { get; set; }
    public double MapZoom { get; set; } = 1;
    /// <summary>Mappa a tutto il mondo: lo zoom si adatta alla forma della vista.</summary>
    public bool MapFitWorld { get; set; } = true;
    public bool MapFollow { get; set; }
    public bool MapAllFootprints { get; set; } = true;

    // ---- decoder (scheda Decoder della fascia bassa) ----
    /// <summary>Decoder acceso: ascolta e registra anche con la scheda chiusa.</summary>
    public bool DecoderActive { get; set; }
    /// <summary>Ingresso: "SDR" o il nome di un ingresso audio WinMM.</summary>
    public string DecoderInput { get; set; } = "SDR";
    // terminale APRS (PTT e uscita audio sono quelli dell'FT4)
    public bool ApTerminal { get; set; } = true;
    public bool ApPlainText { get; set; }
    public double ApTxLevelDb { get; set; } = -12;
    /// <summary>Digipeater per satellite (NORAD, o "terra"); assente = predefinito.</summary>
    public Dictionary<string, string> ApVia { get; set; } = [];
    public List<ApMacro> ApMacros { get; set; } = ApMacro.Defaults();
    /// <summary>Decoder scelto a mano per trasmettitore (uuid → nome, o "ext:N" per un programma esterno); assente = automatico.</summary>
    public Dictionary<string, string> DecoderByTx { get; set; } = [];
    /// <summary>All'AOS, con il decoder acceso, passa alla scheda Decoder e dopo il LOS torna ai Passaggi.</summary>
    public bool DecoderAutoTab { get; set; } = true;
    /// <summary>SSTV: modo scelto a mano ("" = solo dal VIS); con un modo l'immagine parte anche senza VIS.</summary>
    public string SstvMode { get; set; } = "";
    /// <summary>SSTV: filtro dei pixel, "Auto", "Wide" o "Narrow".</summary>
    public string SstvFilter { get; set; } = "Auto";
    /// <summary>SSTV: cartella delle immagini PNG ("" = Immagini\GroundSat SSTV).</summary>
    public string SstvFolder { get; set; } = "";
    /// <summary>Cartella effettiva delle immagini SSTV.</summary>
    public string SstvFolderPath => SstvFolder.Trim().Length > 0 ? SstvFolder.Trim() : DefaultSstvFolder;
    public static string DefaultSstvFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "GroundSat SSTV");
    /// <summary>SSTV: correzione automatica dell'inclinazione.</summary>
    public bool SstvSlant { get; set; } = true;
    /// <summary>Testo decodificato, un file per tipo di decoder: cartella ("" = Documenti\GroundSat Decodifiche).</summary>
    public string DecodeFolder { get; set; } = "";
    public string DecodeFolderPath => DecodeFolder.Trim().Length > 0 ? DecodeFolder.Trim()
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GroundSat Decodifiche");
    /// <summary>Registrazioni del canale SDR: cartella ("" = Documenti\GroundSat Registrazioni).</summary>
    public string RecordFolder { get; set; } = "";
    public string RecordFolderPath => RecordFolder.Trim().Length > 0 ? RecordFolder.Trim()
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GroundSat Registrazioni");
    /// <summary>Registra da sola il satellite selezionato dall'AOS al LOS, con l'SDR acceso.</summary>
    public bool RecordAuto { get; set; }
    /// <summary>Filtro dei passaggi: bande di downlink (HF, VHF, UHF, SHF, X); vuoto = tutti i satelliti.</summary>
    public List<string> PassBands { get; set; } = [];
    /// <summary>La tabella dei passaggi mostra solo il satellite selezionato.</summary>
    public bool PassOnlySelected { get; set; }
    /// <summary>Scheda della fascia bassa alla chiusura: 0 Passaggi, 1 Decoder, 2 Registrazioni, 3 Identifica, 4 Candidati, 5 Auto, 6 Misure.</summary>
    public int BottomTab { get; set; }

    // ---- scheda Misure ----
    /// <summary>Centro della banda misurata sulla IF del transverter (Hz).</summary>
    public double MeasureIfHz { get; set; } = 145_000_000;
    /// <summary>Velocità del Noise Meter: 0 rapida, 1 media, 2 lenta.</summary>
    public int NoiseSpeed { get; set; } = 1;
    /// <summary>Misura guidata invece del Noise Meter, sulla Luna invece del Sole, secondi per lettura e numero di letture.</summary>
    public bool MeasureGuided { get; set; }
    public bool MeasureMoon { get; set; }
    public int MeasureSeconds { get; set; } = 10;
    public int MeasureSunCycles { get; set; } = 2;
    public int MeasureMoonCycles { get; set; } = 10;
    /// <summary>Dati della stazione per i calcoli (tasto TARATURA).</summary>
    public GroundSat.Core.Measure.StationData Station { get; set; } = new();

    // ---- ascolto automatico dei passaggi (scheda Auto) ----
    public bool AutoListen { get; set; }
    /// <summary>Elevazione massima minima di un passaggio da ascoltare (gradi).</summary>
    public int AutoMinElDeg { get; set; } = 20;
    /// <summary>I passaggi che si sovrappongono si ascoltano tutti, insieme o a turno; false = finestra fissa, o solo il più alto.</summary>
    public bool AutoTurns { get; set; } = true;
    /// <summary>Senza turni: il satellite al bordo inferiore della finestra fissa dell'SDR (NORAD, RS-44); 0 = nessuna finestra.</summary>
    public int AutoWindowId { get; set; } = 44909;
    /// <summary>Banda utile misurata, sotto e sopra il centro in frazione della velocità, per «sorgente@velocità».</summary>
    public Dictionary<string, double[]> SdrUsable { get; set; } = [];
    /// <summary>Bande per cui c'è l'antenna (codici di DownlinkBand); vuoto = tutte.</summary>
    public List<string> AutoBands { get; set; } = [];
    /// <summary>Solo i preferiti; false = tutti i satelliti del catalogo con un trasmettitore nelle bande scelte.</summary>
    public bool AutoFavoritesOnly { get; set; }
    /// <summary>Immagine anche dei passaggi senza segnale (i preferiti la salvano sempre).</summary>
    public bool AutoSaveAll { get; set; }
    /// <summary>Satelliti da non ascoltare (numeri NORAD).</summary>
    public List<int> AutoExcluded { get; set; } = [];
    /// <summary>Batterie guaste: trasmettono solo illuminati dal Sole. Di partenza AO-7 e ITAMSAT.</summary>
    public List<int> SunOnly { get; set; } = [7530, 22826];
    /// <summary>Oltre all'immagine: canale I/Q fra le registrazioni, audio demodulato.</summary>
    public bool AutoIq { get; set; }
    public bool AutoAudio { get; set; }
    /// <summary>Cartella delle immagini ("" = Immagini\GroundSat Passaggi).</summary>
    public string AutoFolder { get; set; } = "";
    public string AutoFolderPath => AutoFolder.Trim().Length > 0 ? AutoFolder.Trim()
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "GroundSat Passaggi");

    // ---- programmi esterni (nel selettore del decoder come «Esterno · nome») ----
    public List<AppButton> Apps { get; set; } = AppButton.Defaults();

    public double WindowWidth { get; set; } = 1440;
    public double WindowHeight { get; set; } = 1000;

    public GeoPoint Qth => new(QthLat, QthLon, QthAltM / 1000);

    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GroundSat");

    private static string FilePath => Path.Combine(Folder, "settings.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings();
                s.Apps = AppButton.Normalize(s.Apps);
                return s;
            }
        }
        catch (Exception) { /* file danneggiato: si riparte dai valori predefiniti */ }
        return new AppSettings();
    }

    /// <summary>
    /// Salva su disco. In caso di errore lo scrive in save-error.txt accanto alle impostazioni e
    /// lo restituisce (null se tutto bene), così non passa più inosservato.
    /// </summary>
    public string? Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            string json = JsonSerializer.Serialize(this, Json);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, overwrite: true);
            return null;
        }
        catch (Exception ex)
        {
            try { File.AppendAllText(Path.Combine(Folder, "save-error.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {ex}\n\n"); }
            catch (Exception) { }
            return ex.Message;
        }
    }
}

/// <summary>Un programma esterno: nome nel selettore del decoder e riga di comando (vuota = non configurato).</summary>
public sealed class AppButton
{
    public const int Count = 6;

    public string Name { get; set; } = "";
    public string Command { get; set; } = "";

    private static readonly string[] DefaultNames = ["FT4", "Telemetria", "Deep CW", "SSTV", "AX.25", "CubeSat 10 GHz"];

    /// <summary>I sei programmi predefiniti, con quelli noti già trovati sul PC.</summary>
    public static List<AppButton> Defaults() =>
        DefaultNames.Select(n => new AppButton { Name = n, Command = Quote(GroundSat.Core.Apps.AppCommand.Detect(n)) }).ToList();

    /// <summary>Sempre sei, anche da un file vecchio o modificato a mano.</summary>
    public static List<AppButton> Normalize(List<AppButton>? apps)
    {
        var d = Defaults();
        if (apps is null) return d;
        for (int i = 0; i < Count; i++)
            if (i < apps.Count && apps[i] is { } a) d[i] = new AppButton { Name = a.Name ?? "", Command = a.Command ?? "" };
        return d;
    }

    private static string Quote(string? path) => path is null ? "" : path.Contains(' ') ? $"\"{path}\"" : path;
}

/// <summary>Messaggio pronto del terminale APRS: &lt;LOC&gt; il proprio locatore, &lt;MIO&gt; il proprio nominativo, &lt;A&gt; il destinatario.</summary>
public sealed class ApMacro
{
    public string Label { get; set; } = "";
    public string Text { get; set; } = "";

    public static List<ApMacro> Defaults() =>
    [
        new() { Label = "CQ", Text = "CQ <LOC>" }, new() { Label = "RAPPORTO", Text = "<LOC> 599" }, new() { Label = "R RAPPORTO", Text = "R <LOC> 599" },
        new() { Label = "R73", Text = "R73" }, new() { Label = "73", Text = "73 TU" }, new() { Label = "RIPETI", Text = "AGN PSE" },
    ];
}
