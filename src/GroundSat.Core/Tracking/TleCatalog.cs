// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Orbit;

namespace GroundSat.Core.Tracking;

/// <summary>Una sorgente di TLE: nome e indirizzo.</summary>
public sealed record TleSource(string Name, string Url);

/// <summary>
/// Catalogo dei TLE: lettura di file a due o tre righe, scaricamento dalle sorgenti
/// e copia locale per lavorare anche senza rete.
/// </summary>
public sealed class TleCatalog
{
    /// <summary>Sorgenti predefinite (CelesTrak, formato TLE).</summary>
    public static readonly TleSource[] DefaultSources =
    [
        new("CelesTrak amateur", "https://celestrak.org/NORAD/elements/gp.php?GROUP=amateur&FORMAT=tle"),
        new("CelesTrak cubesat", "https://celestrak.org/NORAD/elements/gp.php?GROUP=cubesat&FORMAT=tle"),
        new("CelesTrak weather", "https://celestrak.org/NORAD/elements/gp.php?GROUP=weather&FORMAT=tle"),
        new("CelesTrak stations", "https://celestrak.org/NORAD/elements/gp.php?GROUP=stations&FORMAT=tle"),
    ];

    private readonly Dictionary<int, TrackedSatellite> _byId = [];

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

    /// <summary>Aggiunge (o sostituisce, se più recenti) i TLE indicati.</summary>
    public int Merge(IEnumerable<Tle> tles)
    {
        int n = 0;
        foreach (var tle in tles)
        {
            TrackedSatellite sat;
            try { sat = new TrackedSatellite(tle); }
            catch { continue; }
            if (sat.NoradId < 0) continue;
            if (_byId.TryGetValue(sat.NoradId, out var old) && old.Tle.Sgp4Epoch >= tle.Sgp4Epoch) continue;
            _byId[sat.NoradId] = sat;
            n++;
        }
        return n;
    }

    /// <summary>Mette <paramref name="sat"/> al posto del satellite (null: lo toglie) e restituisce quello che c'era.</summary>
    public TrackedSatellite? Swap(int noradId, TrackedSatellite? sat)
    {
        var old = Find(noradId);
        if (sat is null) _byId.Remove(noradId);
        else _byId[noradId] = sat;
        return old;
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
        var sb = new System.Text.StringBuilder();
        int received = 0;
        Exception? last = null;
        foreach (var src in sources)
        {
            try
            {
                string text = await http.GetStringAsync(src.Url, ct).ConfigureAwait(false);
                var tles = ParseText(text);
                if (tles.Count == 0) continue;
                received += tles.Count;
                Merge(tles);
                sb.Append(text.Replace("\r", "").TrimEnd()).Append('\n');
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                last = ex;
            }
        }
        if (received == 0)
            throw new HttpRequestException("Nessun TLE scaricato", last);

        Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
        string tmp = CacheFile + ".tmp";
        await File.WriteAllTextAsync(tmp, sb.ToString(), ct).ConfigureAwait(false);
        File.Move(tmp, CacheFile, overwrite: true);
        LastUpdateUtc = DateTime.UtcNow;
        return received;
    }
}
