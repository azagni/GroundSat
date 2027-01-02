// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Elenco dei satelliti (numero NORAD e nome) da OscarWatch Tracker, satellite_database.json, commit 8e740a6 dell'1/1/2027:
// Copyright (c) 2026 Peter Goodhall (MM9SQL), AGPL-3.0-or-later, https://github.com/magicbug/OscarWatch-Tracker

namespace GroundSat.Core.Tracking;

/// <summary>
/// Satelliti consigliati: una scelta, curata a mano da altri, di quelli che vale la pena seguire fra gli oltre 1700 del catalogo. È una
/// copia che si aggiorna con le versioni di GroundSat: il sito di OscarWatch è riservato al suo programma.
/// </summary>
public static class RecommendedSatellites
{
    public const string ListDate = "1/1/2027";

    /// <summary>Numero NORAD → nome d'uso fra i radioamatori.</summary>
    public static IReadOnlyDictionary<int, string> All { get; } = new Dictionary<int, string>
    {
        [7530] = "AO-07",
        [Itamsat] = "ITAMSAT",                               // aggiunto da GroundSat
        [22825] = "AO-27",
        [24278] = "FO-29",
        [25544] = "ISS",
        [26931] = "NO-44",
        [27607] = "SO-50",
        [39444] = "AO-73",
        [40931] = "IO-86",
        [43017] = "AO-91",
        [43678] = "PO-101",
        [43700] = "QO-100",
        [43803] = "JO-97",
        [44909] = "RS-44",
        [48274] = "CSS",
        [53106] = "IO-117",
        [57172] = "UmKA-1",
        [57180] = "Monitor-3",
        [57182] = "Monitor-4",
        [57189] = "VIZARD-meteo",
        [57203] = "UTMN-2",
        [59112] = "SONATE-2",
        [60209] = "MO-122",
        [60237] = "GRBBeta",
        [61746] = "Colibri-S",
        [61762] = "ArcticSat-1",
        [61781] = "AO-123",
        [62391] = "LASARsat",
        [62394] = "CroCube",
        [63213] = "TEVEL2-4",
        [63214] = "TEVEL2-5",
        [63215] = "TEVEL2-6",
        [63217] = "TEVEL2-1",
        [63218] = "TEVEL2-3",
        [63219] = "TEVEL2-2",
        [63237] = "TEVEL2-9",
        [63238] = "TEVEL2-7",
        [63239] = "TEVEL2-8",
        [64560] = "PARUS-T2",
        [64878] = "InnoSat-16",
        [64879] = "Geoscan-6",
        [64880] = "Geoscan-1",
        [64881] = "239Alferov",
        [64890] = "Geoscan-2",
        [64891] = "Geoscan-5",
        [64892] = "Geoscan-4",
        [64893] = "Geoscan-3",
        [64894] = "InnoSat-3",
        [65942] = "BOTAN",
        [67279] = "GALAPAGOS-UTE-SWSU",
        [67284] = "Lobachevsky",
        [67287] = "LUCA-1",
        [67290] = "SAKHACUBE-CHOLBON",
        [67291] = "QMR-KWT-2",
        [67683] = "KNACKSAT-2",
        [68446] = "SO-127",
        [69912] = "CO-128",
        [69920] = "Marina",
        [88780] = "TEN-KOH2",
        [100469] = "BY70-4",
        [100470] = "JAMX01",
        [101095] = "AO-130",
        [101098] = "AO-129",
        [101101] = "SO-131",
        [101102] = "SO-132",
    };

    /// <summary>ITAMSAT (IO-26), il satellite dei radioamatori italiani: nell'elenco di OscarWatch non c'è, qui sempre.</summary>
    public const int Itamsat = 22826;

    /// <summary>
    /// Nell'elenco ma non fra i preferiti di partenza: i nove TEVEL2, tutti sulla stessa frequenza, quelli con le sole immagini SSDV
    /// a 9k6 (Geoscan, InnoSat, 239Alferov) e QO-100, che è geostazionario e non ha passaggi.
    /// </summary>
    public static IReadOnlySet<int> NotByDefault { get; } = new HashSet<int>
    {
        63217, 63219, 63218, 63213, 63214, 63215, 63238, 63239, 63237,
        64880, 64890, 64893, 64892, 64891, 64879, 64894, 64878, 64881, 43700,
    };

    /// <summary>I preferiti di partenza.</summary>
    public static IEnumerable<int> Default => All.Keys.Where(id => !NotByDefault.Contains(id));

    /// <summary>Il nome d'uso, se quello del catalogo non lo contiene già; altrimenti vuoto.</summary>
    public static string Alias(int norad, string catalogName) =>
        All.TryGetValue(norad, out var name) && !Plain(catalogName).Contains(Plain(name), StringComparison.Ordinal) ? name : "";

    /// <summary>Solo lettere e cifre, senza gli zeri iniziali dei numeri: «AO-07» e «AO-7» sono lo stesso nome.</summary>
    internal static string Plain(string s) =>
        System.Text.RegularExpressions.Regex.Replace(s.ToUpperInvariant(), "[^A-Z0-9]|(?<![0-9])0+(?=[0-9])", "");
}
