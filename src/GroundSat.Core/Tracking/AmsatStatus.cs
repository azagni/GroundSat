// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GroundSat.Core.Tracking;

public enum AmsatKind { None, NotHeard, Telemetry, Heard }

/// <summary>Una segnalazione: satellite e modo («RS-44», «V/u»), numero NORAD se AMSAT lo conosce, ora dell'ascolto. Chi l'ha mandata non si tiene.</summary>
public sealed record AmsatReport(string Satellite, string Mode, int? Norad, DateTime Utc, AmsatKind Kind);

/// <summary>Segnalazioni di un modo in un intervallo di tempo.</summary>
public sealed record AmsatMode(string Mode, int Heard, int Telemetry, int NotHeard, DateTime LastUtc);

/// <summary>Riassunto di un satellite: conta quello che si è sentito, anche se qualcun altro non l'ha sentito.</summary>
public sealed record AmsatSummary(IReadOnlyList<AmsatMode> Modes)
{
    public int Heard => Modes.Sum(m => m.Heard);
    public int Telemetry => Modes.Sum(m => m.Telemetry);
    public int NotHeard => Modes.Sum(m => m.NotHeard);
    public AmsatKind Kind => Heard > 0 ? AmsatKind.Heard : Telemetry > 0 ? AmsatKind.Telemetry : NotHeard > 0 ? AmsatKind.NotHeard : AmsatKind.None;
    public int Count => Kind switch { AmsatKind.Heard => Heard, AmsatKind.Telemetry => Telemetry, _ => NotHeard };
}

/// <summary>
/// Stato dei satelliti secondo le segnalazioni dei radioamatori ad AMSAT (https://status.amsat.org, dati CC BY 4.0). Le regole del
/// servizio: una richiesta per tutti i satelliti, non più spesso di ogni 5 minuti, con il nome del programma; qui ogni 30.
/// </summary>
public sealed partial class AmsatStatus(string cacheFile)
{
    public const string Url = "https://status.amsat.org/api/v1/reports.php";
    public const string Credit = "Satellite status data: AMSAT, https://status.amsat.org";
    public const int WindowHours = 72;
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(30);
    private const int MaxPages = 8;

    private List<AmsatReport> _reports = [];
    private Dictionary<int, List<AmsatReport>> _bySat = [];

    public DateTime? UpdatedUtc { get; private set; }
    public IReadOnlyList<AmsatReport> Reports => _reports;

    private sealed record Saved(DateTime UpdatedUtc, List<AmsatReport> Reports);

    /// <summary>Legge una pagina di risposta; <c>Next</c> è l'indirizzo della seguente, accettato solo se è dello stesso servizio.</summary>
    public static (List<AmsatReport> Reports, string? Next) Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("risposta di AMSAT non riconosciuta");
        var list = new List<AmsatReport>();
        foreach (var e in data.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            string name = Text(e, "name"), when = Text(e, "observation_time");
            if (when.Length == 0) when = Text(e, "reported_time");
            var kind = Text(e, "report").ToLowerInvariant() switch
            {
                "heard" or "crew active" => AmsatKind.Heard,
                "telemetry only" => AmsatKind.Telemetry,
                "not heard" => AmsatKind.NotHeard,
                _ => AmsatKind.None,
            };
            if (name.Length == 0 || kind == AmsatKind.None
                || !DateTime.TryParse(when, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc)) continue;
            int? norad = e.TryGetProperty("norad_cat_id", out var n) && (n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out int id)
                                                                        || n.ValueKind == JsonValueKind.String && int.TryParse(n.GetString(), out id)) ? id : null;
            var m = NameRx().Match(name);
            list.Add(new((m.Success ? m.Groups[1].Value : name).Replace('_', ' '), m.Success ? m.Groups[2].Value.Replace('_', ' ') : "", norad, utc, kind));
        }
        string? next = root.TryGetProperty("links", out var l) && l.ValueKind == JsonValueKind.Object ? Text(l, "next") : null;
        if (next is not null && !(Uri.TryCreate(new Uri(Url), next, out var u) && next.Length > 0 && u.Scheme == "https" && u.Host == "status.amsat.org")) next = null;
        else if (next is not null) next = new Uri(new Uri(Url), next).AbsoluteUri;
        return (list, next);
    }

    private static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    [GeneratedRegex(@"^(.+?)_?\[(.+)\]$")]
    private static partial Regex NameRx();

    public void Load()
    {
        try
        {
            if (File.Exists(cacheFile) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(cacheFile)) is { Reports: not null } s)
                (UpdatedUtc, _reports) = (s.UpdatedUtc, s.Reports);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    /// <summary>È ora di chiedere i dati nuovi (contando anche le richieste fatte prima di riavviare il programma).</summary>
    public bool Due(DateTime utc) => UpdatedUtc is not { } u || utc - u >= Every || u > utc;

    public async Task DownloadAsync(HttpClient http, string userAgent, CancellationToken ct = default)
    {
        var all = new List<AmsatReport>();
        string? url = $"{Url}?hours={WindowHours}&limit=500";
        for (int page = 0; url is not null && page < MaxPages; page++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var (reports, next) = Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            all.AddRange(reports);
            url = next == url ? null : next;
        }
        (_reports, UpdatedUtc) = (all, DateTime.UtcNow);
        Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
        string tmp = cacheFile + ".tmp";
        await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(new Saved(UpdatedUtc.Value, all)), ct).ConfigureAwait(false);
        File.Move(tmp, cacheFile, overwrite: true);
    }

    /// <summary>Solo per le prove.</summary>
    public void Set(IEnumerable<AmsatReport> reports, DateTime utc) => (_reports, UpdatedUtc) = (reports.ToList(), utc);

    /// <summary>
    /// Assegna le segnalazioni ai satelliti del catalogo: con il numero NORAD, e se manca o non è nel catalogo con il nome (quello
    /// del catalogo, quello fra parentesi, o quello d'uso), purché indichi un satellite solo.
    /// </summary>
    public void Match(IEnumerable<(int Norad, string Name)> catalog)
    {
        var ids = new HashSet<int>();
        var byName = new Dictionary<string, int>();
        void Add(string name, int id)
        {
            string k = RecommendedSatellites.Plain(name);
            if (k.Length >= 3) byName[k] = byName.TryGetValue(k, out int old) && old != id ? -1 : id;
        }
        foreach (var (id, name) in catalog)
        {
            ids.Add(id);
            foreach (string part in name.Split('(', ')', '&')) Add(part, id);
            if (RecommendedSatellites.All.TryGetValue(id, out var alias)) Add(alias, id);
        }
        var map = new Dictionary<int, List<AmsatReport>>();
        foreach (var r in _reports)
        {
            int id = r.Norad is int n && ids.Contains(n) ? n : byName.GetValueOrDefault(RecommendedSatellites.Plain(r.Satellite), -1);
            if (id < 0) continue;
            if (!map.TryGetValue(id, out var list)) map[id] = list = [];
            list.Add(r);
        }
        _bySat = map;
    }

    /// <summary>Segnalazioni di un satellite nelle ultime <paramref name="hours"/> ore, modo per modo; il più recente per primo.</summary>
    public AmsatSummary For(int norad, DateTime utc, double hours)
    {
        if (!_bySat.TryGetValue(norad, out var list)) return new([]);
        var from = utc.AddHours(-hours);
        return new(list.Where(r => r.Utc >= from && r.Utc <= utc.AddMinutes(15)).GroupBy(r => r.Mode)
            .Select(g => new AmsatMode(g.Key, g.Count(r => r.Kind == AmsatKind.Heard), g.Count(r => r.Kind == AmsatKind.Telemetry),
                                       g.Count(r => r.Kind == AmsatKind.NotHeard), g.Max(r => r.Utc)))
            .OrderByDescending(m => m.LastUtc).ToList());
    }
}
