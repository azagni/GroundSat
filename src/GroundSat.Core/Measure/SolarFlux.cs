// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text.Json;

namespace GroundSat.Core.Measure;

/// <summary>Flusso solare (sfu) a una frequenza, con l'ora dell'osservazione e la stazione.</summary>
public sealed record SolarFluxValue(double Sfu, DateTime Utc, string Station);

/// <summary>
/// Flusso solare delle stazioni RSTN pubblicato dalla NOAA (SWPC). L'indice a 10,7 cm vale a 2,8 GHz e a 10 GHz non serve: si
/// interpola in scala logaritmica fra le due frequenze osservate più vicine, 8800 e 15400 MHz.
/// </summary>
public static class SolarFlux
{
    public const string Url = "https://services.swpc.noaa.gov/json/solar-radio-flux.json";

    /// <summary>Il valore più recente per cui la stazione ha dati buoni ai due lati della frequenza; null se non ce ne sono.</summary>
    public static SolarFluxValue? Parse(string json, double mhz)
    {
        var all = new List<(SolarFluxValue Value, bool Good)>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (!e.TryGetProperty("details", out var details) || details.ValueKind != JsonValueKind.Array) continue;
            if (!e.TryGetProperty("time_tag", out var tag) || !DateTime.TryParse(tag.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var utc)) continue;
            string station = e.TryGetProperty("common_name", out var n) ? n.GetString() ?? "" : "";
            (double F, double S, bool Good)? below = null, above = null;
            foreach (var d in details.EnumerateArray())
            {
                if (!Number(d, "frequency", out double f) || !Number(d, "flux", out double s) || f <= 0 || s <= 0) continue;
                bool good = d.TryGetProperty("observed_quality", out var q) && (q.GetString() ?? "").StartsWith("Good", StringComparison.OrdinalIgnoreCase);
                if (f <= mhz && (below is null || f > below.Value.F)) below = (f, s, good);
                if (f >= mhz && (above is null || f < above.Value.F)) above = (f, s, good);
            }
            if (below is not { } b || above is not { } a) continue;
            // stazione senza una delle due frequenze vicine: l'interpolazione sarebbe troppo lunga
            if (a.F / b.F > 2.2) continue;
            double x = a.F == b.F ? 0 : Math.Log(mhz / b.F) / Math.Log(a.F / b.F);
            all.Add((new(b.S * Math.Pow(a.S / b.S, x), utc, station), a.Good && b.Good));
        }
        return all.OrderByDescending(v => v.Good).ThenByDescending(v => v.Value.Utc).Select(v => v.Value).FirstOrDefault();
    }

    private static bool Number(JsonElement e, string name, out double v)
    {
        v = 0;
        if (!e.TryGetProperty(name, out var p)) return false;
        return p.ValueKind == JsonValueKind.Number ? p.TryGetDouble(out v)
            : p.ValueKind == JsonValueKind.String && double.TryParse(p.GetString(), System.Globalization.CultureInfo.InvariantCulture, out v);
    }
}
