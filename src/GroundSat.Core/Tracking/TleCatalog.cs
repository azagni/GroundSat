// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text.Json;
using GroundSat.Core.Orbit;

namespace GroundSat.Core.Tracking;

/// <summary>
/// Una sorgente di TLE: nome e indirizzo. Con <paramref name="SatellitesUrl"/> i TLE sono nel formato JSON di SatNOGS e
/// numeri e nomi vengono dal suo elenco dei satelliti.
/// </summary>
public sealed record TleSource(string Name, string Url, string? SatellitesUrl = null);

/// <summary>
/// Catalogo dei TLE: lettura di file a due o tre righe, scaricamento dalle sorgenti
/// e copia locale per lavorare anche senza rete.
/// </summary>
public sealed class TleCatalog
{
    /// <summary>Sorgenti predefinite (CelesTrak, formato TLE, e SatNOGS per tutti i satelliti con un trasmettitore noto).</summary>
    public static readonly TleSource[] DefaultSources =
    [
        new("CelesTrak amateur", "https://celestrak.org/NORAD/elements/gp.php?GROUP=amateur&FORMAT=tle"),
        new("CelesTrak cubesat", "https://celestrak.org/NORAD/elements/gp.php?GROUP=cubesat&FORMAT=tle"),
        new("CelesTrak weather", "https://celestrak.org/NORAD/elements/gp.php?GROUP=weather&FORMAT=tle"),
        new("CelesTrak stations", "https://celestrak.org/NORAD/elements/gp.php?GROUP=stations&FORMAT=tle"),
        new("SatNOGS", "https://db.satnogs.org/api/tle/?format=json", "https://db.satnogs.org/api/satellites/?format=json"),
    ];

    // sostituito per intero a ogni modifica: lo scaricamento è in un altro thread e chi scorre l'elenco non se ne accorge
    private volatile Dictionary<int, TrackedSatellite> _byId = [];
    private readonly object _lock = new();

    public string CacheFile { get; }
    public DateTime? LastUpdateUtc { get; private set; }
    public IReadOnlyCollection<TrackedSatellite> Satellites => _byId.Values;
    public int Count => _byId.Count;

    public TleCatalog(string cacheFile) => CacheFile = cacheFile;

    public TrackedSatellite? Find(int noradId) => _byId.GetValueOrDefault(noradId);

    /// <summary>
    /// Legge un testo TLE (righe "1 ..." e "2 ..." eventualmente precedute dal nome);
    /// le righe non valide sono ignorate. Restituisce i TLE letti.
    /// </summary>
    public static List<Tle> ParseText(string text)
    {
        var result = new List<Tle>();
        var lines = text.Replace("\r", "").Split('\n');
        string? name = null;
        for (int i = 0; i < lines.Length; i++)
        {
            string l = lines[i].TrimEnd();
            if (l.Length == 0) continue;
            if (l.StartsWith("1 ") && i + 1 < lines.Length && lines[i + 1].StartsWith("2 "))
            {
                try
                {
                    var tle = Tle.Parse(l, lines[i + 1].TrimEnd(), name);
                    if (Tle.ChecksumOk(tle.Line1) && Tle.ChecksumOk(tle.Line2)) result.Add(tle);
                }
                catch (FormatException) { }
                i++;
                name = null;
            }
            else
            {
                name = l.StartsWith("0 ") ? l[2..].Trim() : l.Trim();
            }
        }
        return result;
    }

    private sealed record SnTle(string? tle0, string? tle1, string? tle2, string? sat_id, int? norad_cat_id);
    private sealed record SnSat(string? sat_id, string? name, string? status);

    /// <summary>
    /// TLE di SatNOGS. I satelliti appena lanciati hanno lì un numero provvisorio (98xxx) mentre il TLE porta quello
    /// definitivo, a volte con il nome di un altro oggetto dello stesso lancio: valgono numero e nome del satellite di
    /// SatNOGS, gli stessi dell'elenco dei trasmettitori. I satelliti rientrati si saltano.
    /// </summary>
    public static List<Tle> ParseSatnogs(string tleJson, string satellitesJson)
    {
        var sats = (JsonSerializer.Deserialize<List<SnSat>>(satellitesJson) ?? [])
            .Where(s => s.sat_id is not null).GroupBy(s => s.sat_id!).ToDictionary(g => g.Key, g => g.First());
        var result = new List<Tle>();
        foreach (var t in JsonSerializer.Deserialize<List<SnTle>>(tleJson) ?? [])
        {
            if (t.tle1 is not { Length: 69 } l1 || t.tle2 is not { Length: 69 } l2 || !Tle.ChecksumOk(l1) || !Tle.ChecksumOk(l2)) continue;
            if (t.norad_cat_id is not int id || Tle.NumberToAlpha5(id) is not string num) continue;
            var sat = sats.GetValueOrDefault(t.sat_id ?? "");
            if (sat?.status is "re-entered") continue;
            string name = sat?.name is { Length: > 0 } n ? n : (t.tle0 ?? "").StartsWith("0 ") ? t.tle0![2..] : t.tle0 ?? "";
            try { result.Add(Tle.Parse(Tle.WithNumber(l1, num), Tle.WithNumber(l2, num), name.Trim())); }
            catch (FormatException) { }
        }
        return result;
    }

    /// <summary>
    /// Aggiunge (o sostituisce, se più recenti) i TLE indicati. Con <paramref name="keepNames"/> i satelliti già in
    /// catalogo tengono il loro nome.
    /// </summary>
    public int Merge(IEnumerable<Tle> tles, bool keepNames = false)
    {
        lock (_lock)
        {
            var next = new Dictionary<int, TrackedSatellite>(_byId);
            int n = Merge(next, tles, keepNames);
            _byId = next;
            return n;
        }
    }

    private static int Merge(Dictionary<int, TrackedSatellite> byId, IEnumerable<Tle> tles, bool keepNames)
    {
        int n = 0;
        foreach (var tle in tles)
        {
            TrackedSatellite sat;
            try { sat = new TrackedSatellite(tle); }
            catch { continue; }
            if (sat.NoradId < 0) continue;
            if (byId.TryGetValue(sat.NoradId, out var old))
            {
                bool newer = tle.Sgp4Epoch > old.Tle.Sgp4Epoch;
                string? name = keepNames ? old.Tle.Name : tle.Name;
                if (!newer && name == old.Tle.Name) continue;
                var from = newer ? tle : old.Tle;
                if (from.Name != name) sat = new TrackedSatellite(Tle.Parse(from.Line1, from.Line2, name));
                else sat = newer ? sat : old;
                byId[sat.NoradId] = sat;
                if (newer) n++;
                continue;
            }
            byId[sat.NoradId] = sat;
            n++;
        }
        return n;
    }

    /// <summary>Mette <paramref name="sat"/> al posto del satellite (null: lo toglie) e restituisce quello che c'era.</summary>
    public TrackedSatellite? Swap(int noradId, TrackedSatellite? sat)
    {
        lock (_lock)
        {
            var old = Find(noradId);
            var next = new Dictionary<int, TrackedSatellite>(_byId);
            if (sat is null) next.Remove(noradId);
            else next[noradId] = sat;
            _byId = next;
            return old;
        }
    }

    /// <summary>Carica la copia locale, se c'è.</summary>
    public bool LoadCache()
    {
        if (!File.Exists(CacheFile)) return false;
        Merge(ParseText(File.ReadAllText(CacheFile)));
        LastUpdateUtc = File.GetLastWriteTimeUtc(CacheFile);
        return Count > 0;
    }

    /// <summary>Scarica tutte le sorgenti e aggiorna la copia locale. Restituisce il numero di TLE ricevuti.</summary>
    public async Task<int> DownloadAsync(IEnumerable<TleSource> sources, HttpClient http, CancellationToken ct = default)
    {
        var got = new HashSet<int>();
        int received = 0;
        bool failed = false;
        Exception? last = null;
        foreach (var src in sources)
        {
            try
            {
                string text = await http.GetStringAsync(src.Url, ct).ConfigureAwait(false);
                var tles = src.SatellitesUrl is { } satUrl
                    ? ParseSatnogs(text, await http.GetStringAsync(satUrl, ct).ConfigureAwait(false)) : ParseText(text);
                if (tles.Count == 0) { failed = true; continue; }
                received += tles.Count;
                Merge(tles, keepNames: src.SatellitesUrl is not null);
                got.UnionWith(tles.Select(t => Tle.Alpha5ToNumber(t.SatNum)));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                failed = true;
                last = ex;
            }
        }
        if (received == 0)
            throw new HttpRequestException("Nessun TLE scaricato", last);

        Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
        // si salva il catalogo com'è diventato, un TLE per satellite; se una sorgente non ha risposto restano anche i suoi di prima
        var sb = new System.Text.StringBuilder();
        foreach (var s in Satellites)
            if (s.NoradId != TestSatellite.NoradId && (failed || got.Contains(s.NoradId)))
                sb.Append(s.Name).Append('\n').Append(s.Tle.Line1).Append('\n').Append(s.Tle.Line2).Append('\n');
        string tmp = CacheFile + ".tmp";
        await File.WriteAllTextAsync(tmp, sb.ToString(), ct).ConfigureAwait(false);
        File.Move(tmp, CacheFile, overwrite: true);
        LastUpdateUtc = DateTime.UtcNow;
        return received;
    }
}
