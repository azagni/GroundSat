// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GroundSat.Core.Tracking;

/// <summary>
/// Un trasmettitore di un satellite (beacon, transceiver o transponder) nel formato del database
/// SatNOGS (https://db.satnogs.org/api/transmitters/), lo stesso usato da SkyRoof.
/// Frequenze in Hz; per i transponder low/high sono gli estremi della banda passante.
/// </summary>
public sealed class Transmitter
{
    [JsonPropertyName("uuid")] public string Uuid { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("alive")] public bool Alive { get; set; } = true;
    /// <summary>"Transmitter", "Transceiver" o "Transponder".</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = "Transmitter";
    [JsonPropertyName("uplink_low")] public double? UplinkLow { get; set; }
    [JsonPropertyName("uplink_high")] public double? UplinkHigh { get; set; }
    [JsonPropertyName("downlink_low")] public double? DownlinkLow { get; set; }
    [JsonPropertyName("downlink_high")] public double? DownlinkHigh { get; set; }
    [JsonPropertyName("mode")] public string? Mode { get; set; }
    [JsonPropertyName("uplink_mode")] public string? UplinkMode { get; set; }
    /// <summary>Transponder invertente: l'uplink sale quando il downlink scende.</summary>
    [JsonPropertyName("invert")] public bool Invert { get; set; }
    [JsonPropertyName("baud")] public double? Baud { get; set; }
    [JsonPropertyName("norad_cat_id")] public int? NoradId { get; set; }
    /// <summary>"active", "inactive", "invalid".</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "active";
    [JsonPropertyName("updated")] public string? Updated { get; set; }

    [JsonIgnore] public bool IsActive => Alive && Status == "active";
    [JsonIgnore] public bool IsTransponder => Type == "Transponder" || DownlinkHigh is double h && DownlinkLow is double l && h - l > 1000;

    /// <summary>
    /// CW o portante non modulata, da misurare come riga. SatNOGS indica alcune portanti solo nella descrizione (ITAMSAT:
    /// modo BPSK, «BPSK CW carrier»); «CW» da solo non basta, può essere una nota in FM.
    /// </summary>
    [JsonIgnore] public bool IsCarrier => (Mode ?? "").Contains("CW", StringComparison.OrdinalIgnoreCase)
        || Description.StartsWith("carrier", StringComparison.OrdinalIgnoreCase)
        || Description.Contains("CW carrier", StringComparison.OrdinalIgnoreCase);

    /// <summary>Frequenza di discesa di riferimento: il centro della banda per i transponder.</summary>
    [JsonIgnore] public double? DownlinkHz => Center(DownlinkLow, DownlinkHigh);

    /// <summary>Frequenza di salita corrispondente al centro della banda di discesa.</summary>
    [JsonIgnore] public double? UplinkHz => Center(UplinkLow, UplinkHigh);

    private static double? Center(double? low, double? high) =>
        low is double l ? (high is double h && h > l ? (l + h) / 2 : l) : null;

    /// <summary>Breve descrizione per l'elenco: frequenze in MHz, modo, descrizione.</summary>
    public string Label
    {
        get
        {
            var it = CultureInfo.GetCultureInfo("it-IT");
            string F(double hz) => (hz / 1e6).ToString("0.000", it);
            string down = DownlinkLow is double dl
                ? (DownlinkHigh is double dh && dh - dl > 1000 ? $"{F(dl)}–{F(dh)}" : F(dl))
                : "—";
            string up = UplinkLow is double ul
                ? " ↑" + (UplinkHigh is double uh && uh - ul > 1000 ? $"{F(ul)}–{F(uh)}" : F(ul)) + (Invert ? " inv." : "")
                : "";
            string mode = string.IsNullOrWhiteSpace(Mode) ? "" : " " + Mode;
            return $"↓{down}{up}{mode} · {Description}";
        }
    }

    public override string ToString() => Label;
}

/// <summary>
/// Archivio dei trasmettitori: il file scaricato da SatNOGS più un file dell'utente nello stesso
/// formato, le cui voci aggiungono trasmettitori nuovi o sostituiscono (stesso uuid) quelli scaricati.
/// </summary>
public sealed class TransmitterDb
{
    public const string SatnogsUrl = "https://db.satnogs.org/api/transmitters/?format=json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private Dictionary<int, List<Transmitter>> _bySat = [];

    public string CacheFile { get; }
    public string UserFile { get; }
    public DateTime? LastUpdateUtc { get; private set; }
    public int Count { get; private set; }
    public int UserCount { get; private set; }
    /// <summary>Trasmettitori interni del programma (il satellite di prova): sempre presenti, l'utente può sostituirli.</summary>
    public List<Transmitter> Builtin { get; } = [];

    public TransmitterDb(string cacheFile, string userFile)
    {
        CacheFile = cacheFile;
        UserFile = userFile;
    }

    /// <summary>Legge un elenco JSON di trasmettitori; le voci senza numero NORAD sono scartate.</summary>
    public static List<Transmitter> Parse(string json) =>
        (JsonSerializer.Deserialize<List<Transmitter>>(json, Json) ?? []).Where(t => t.NoradId is not null).ToList();

    /// <summary>Unisce gli elenchi: le voci dell'utente sostituiscono quelle con lo stesso uuid.</summary>
    public void Build(IEnumerable<Transmitter> downloaded, IEnumerable<Transmitter> user)
    {
        var byUuid = new Dictionary<string, Transmitter>();
        int anon = 0;
        foreach (var t in downloaded) byUuid[t.Uuid.Length > 0 ? t.Uuid : $"_{anon++}"] = t;
        foreach (var t in Builtin) byUuid[t.Uuid] = t;
        int nUser = 0;
        foreach (var t in user) { byUuid[t.Uuid.Length > 0 ? t.Uuid : $"_u{anon++}"] = t; nUser++; }
        _bySat = byUuid.Values.GroupBy(t => t.NoradId!.Value).ToDictionary(g => g.Key, g => Sort(g).ToList());
        Count = byUuid.Count;
        UserCount = nUser;
    }

    /// <summary>
    /// Ordine nell'elenco: prima gli attivi, poi transponder, transceiver e beacon,
    /// infine per frequenza di discesa.
    /// </summary>
    private static IEnumerable<Transmitter> Sort(IEnumerable<Transmitter> list) =>
        list.OrderBy(t => t.IsActive ? 0 : 1)
            .ThenBy(t => t.IsTransponder ? 0 : t.Type == "Transceiver" ? 1 : 2)
            .ThenBy(t => t.DownlinkLow ?? double.MaxValue);

    public IReadOnlyList<Transmitter> ForSatellite(int noradId) =>
        _bySat.TryGetValue(noradId, out var l) ? l : [];

    /// <summary>
    /// Carica la copia scaricata e il file dell'utente (creato vuoto, con istruzioni, se manca).
    /// Se non c'è ancora la copia scaricata usa, se esiste, quella di <paramref name="fallbackFile"/>.
    /// </summary>
    public void Load(string? fallbackFile = null)
    {
        List<Transmitter> down = [];
        string? src = File.Exists(CacheFile) ? CacheFile : fallbackFile is not null && File.Exists(fallbackFile) ? fallbackFile : null;
        if (src is not null)
        {
            try { down = Parse(File.ReadAllText(src)); LastUpdateUtc = File.GetLastWriteTimeUtc(src); }
            catch (JsonException) { }
        }
        Build(down, LoadUser());
    }

    private List<Transmitter> LoadUser()
    {
        try
        {
            if (!File.Exists(UserFile))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(UserFile)!);
                File.WriteAllText(UserFile, UserTemplate);
                return [];
            }
            return Parse(File.ReadAllText(UserFile));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Scarica l'elenco da SatNOGS, lo salva e ricostruisce l'archivio.</summary>
    public async Task<int> DownloadAsync(HttpClient http, CancellationToken ct = default)
    {
        string json = await http.GetStringAsync(SatnogsUrl, ct).ConfigureAwait(false);
        var list = Parse(json);
        if (list.Count == 0) throw new InvalidDataException("Elenco dei trasmettitori vuoto");
        Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
        string tmp = CacheFile + ".tmp";
        await File.WriteAllTextAsync(tmp, json, ct).ConfigureAwait(false);
        File.Move(tmp, CacheFile, overwrite: true);
        LastUpdateUtc = DateTime.UtcNow;
        Build(list, LoadUser());
        return list.Count;
    }

    /// <summary>Contenuto iniziale del file dell'utente: elenco vuoto con un esempio commentato.</summary>
    public const string UserTemplate = """
        // GroundSat - trasmettitori aggiunti o corretti dall'utente.
        // Stesso formato del database SatNOGS (https://db.satnogs.org/api/transmitters/).
        // Una voce con lo stesso "uuid" di una di SatNOGS la sostituisce; un uuid nuovo la aggiunge.
        // Frequenze in Hz. Esempio (togliere le // per usarlo):
        //
        // {
        //   "uuid": "mio-ao7-modo-b",
        //   "description": "Mode B linear transponder",
        //   "alive": true, "status": "active", "type": "Transponder",
        //   "uplink_low": 432125000, "uplink_high": 432175000,
        //   "downlink_low": 145925000, "downlink_high": 145975000,
        //   "mode": "SSB", "invert": true, "norad_cat_id": 7530
        // }
        [
        ]
        """;
}

/// <summary>Correzione Doppler delle frequenze (approssimazione al primo ordine, |v| ≪ c).</summary>
public static class Doppler
{
    public const double C = 299792.458; // km/s

    /// <summary>Frequenza da ricevere a terra per un segnale emesso dal satellite a <paramref name="hz"/>.</summary>
    public static double Downlink(double hz, double rangeRateKmS) => hz * (1 - rangeRateKmS / C);

    /// <summary>Frequenza da trasmettere da terra perché il satellite riceva <paramref name="hz"/>.</summary>
    public static double Uplink(double hz, double rangeRateKmS) => hz / (1 - rangeRateKmS / C);
}
