// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;

namespace GroundSat.Core.Orbit;

/// <summary>
/// Elementi orbitali a due righe (TLE), già convertiti nelle unità richieste da SGP4:
/// angoli in radianti, moto medio in rad/min, derivate in rad/min² e rad/min³.
/// </summary>
public sealed class Tle
{
    private const double Deg2Rad = Math.PI / 180.0;
    private const double XpDotP = 1440.0 / (2.0 * Math.PI); // 229.1831180523293

    public string? Name { get; init; }
    public required string Line1 { get; init; }
    public required string Line2 { get; init; }

    /// <summary>Numero di catalogo NORAD come stringa (anche formato Alpha-5).</summary>
    public required string SatNum { get; init; }
    public char Classification { get; init; }
    public string IntlDesignator { get; init; } = "";
    public int EpochYear { get; init; }
    public double EpochDays { get; init; }

    public double NDot { get; init; }
    public double NDDot { get; init; }
    public double BStar { get; init; }
    public double Inclination { get; init; }
    public double Raan { get; init; }
    public double Eccentricity { get; init; }
    public double ArgPerigee { get; init; }
    public double MeanAnomaly { get; init; }
    /// <summary>Moto medio di Kozai, rad/min.</summary>
    public double MeanMotion { get; init; }
    public int RevNumber { get; init; }

    /// <summary>Parte intera (…,5) della data giuliana dell'epoca.</summary>
    public double JdEpoch { get; init; }
    /// <summary>Frazione di giorno dell'epoca.</summary>
    public double JdEpochFraction { get; init; }
    /// <summary>Epoca in giorni dal 0 gen 1950 0h UT (convenzione SGP4).</summary>
    public double Sgp4Epoch { get; init; }

    public DateTime EpochUtc =>
        new DateTime(EpochYear, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(EpochDays - 1.0);

    /// <summary>Verifica la somma di controllo modulo 10 di una riga TLE.</summary>
    public static bool ChecksumOk(string line)
    {
        if (line.Length < 69) return false;
        int sum = 0;
        for (int i = 0; i < 68; i++)
        {
            char c = line[i];
            if (c >= '0' && c <= '9') sum += c - '0';
            else if (c == '-') sum += 1;
        }
        return line[68] - '0' == sum % 10;
    }

    /// <summary>
    /// Interpreta due righe TLE (colonne fisse, come io.twoline2rv di python-sgp4 / Vallado).
    /// Il controllo della checksum è separato (<see cref="ChecksumOk"/>).
    /// </summary>
    public static Tle Parse(string line1, string line2, string? name = null)
    {
        string l1 = line1.TrimEnd();
        string l2 = line2.TrimEnd();

        if (l1.Length < 64 || !l1.StartsWith("1 ") || l1[8] != ' ' || l1[23] != '.' ||
            l1[32] != ' ' || l1[34] != '.' || l1[43] != ' ' || l1[52] != ' ' ||
            l1[61] != ' ' || l1[63] != ' ')
            throw new FormatException("Riga 1 del TLE non valida: " + line1);

        if (l2.Length < 68 || !l2.StartsWith("2 ") || l2[7] != ' ' || l2[11] != '.' ||
            l2[16] != ' ' || l2[20] != '.' || l2[25] != ' ' || l2[33] != ' ' ||
            l2[37] != '.' || l2[42] != ' ' || l2[46] != '.' || l2[51] != ' ')
            throw new FormatException("Riga 2 del TLE non valida: " + line2);

        string satnum = l1.Substring(2, 5);
        if (satnum != l2.Substring(2, 5))
            throw new FormatException("I numeri di catalogo delle due righe non coincidono");

        int twoDigitYear = ParseInt(l1.Substring(18, 2));
        double epochDays = ParseDouble(l1.Substring(20, 12));
        double ndot = ParseDouble(l1.Substring(33, 10));
        double nddot = ParseDouble(l1[44] + "." + l1.Substring(45, 5));
        int nexp = ParseInt(l1.Substring(50, 2));
        double bstar = ParseDouble(l1[53] + "." + l1.Substring(54, 5));
        int ibexp = ParseInt(l1.Substring(59, 2));

        double inclo = ParseDouble(l2.Substring(8, 8));
        double nodeo = ParseDouble(l2.Substring(17, 8));
        double ecco = ParseDouble("0." + l2.Substring(26, 7).Replace(' ', '0'));
        double argpo = ParseDouble(l2.Substring(34, 8));
        double mo = ParseDouble(l2.Substring(43, 8));
        double noKozai = ParseDouble(l2.Substring(52, 11));
        int revnum = l2.Length >= 68 && int.TryParse(l2.AsSpan(63, 5).Trim(),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out int rn) ? rn : 0;

        int year = twoDigitYear < 57 ? twoDigitYear + 2000 : twoDigitYear + 1900;

        // Data giuliana del "giorno 0" dell'anno (jday con mese 1, giorno 0).
        double jd0 = 367.0 * year
                     - Math.Floor(7 * (year + Math.Floor((1 + 9) / 12.0)) * 0.25)
                     + Math.Floor(275 * 1 / 9.0)
                     + 0 + 1721013.5;
        double wholeDays = Math.Floor(epochDays);

        return new Tle
        {
            Name = name?.Trim(),
            Line1 = line1,
            Line2 = line2,
            SatNum = satnum.Trim(),
            Classification = l1[7] == ' ' ? 'U' : l1[7],
            IntlDesignator = l1.Substring(9, 8).Trim(),
            EpochYear = year,
            EpochDays = epochDays,
            NDot = ndot / (XpDotP * 1440.0),
            NDDot = nddot * Math.Pow(10.0, nexp) / (XpDotP * 1440.0 * 1440.0),
            BStar = bstar * Math.Pow(10.0, ibexp),
            Inclination = inclo * Deg2Rad,
            Raan = nodeo * Deg2Rad,
            Eccentricity = ecco,
            ArgPerigee = argpo * Deg2Rad,
            MeanAnomaly = mo * Deg2Rad,
            MeanMotion = noKozai / XpDotP,
            RevNumber = revnum,
            JdEpoch = jd0 + wholeDays,
            JdEpochFraction = epochDays - wholeDays,
            // Volutamente come il riferimento Vallado: prima la JD completa in un solo double,
            // poi la sottrazione. Il risultato numerico (e quindi gsto nelle risonanze dei
            // geosincroni) coincide così con tcppver.out (scarto massimo misurato 1,2e-7 km).
            Sgp4Epoch = (jd0 + epochDays) - 2433281.5,
        };
    }

    private static double ParseDouble(string s) =>
        double.Parse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);

    private static int ParseInt(string s) =>
        int.Parse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture);

    public override string ToString() => Name ?? SatNum;

    /// <summary>
    /// Numero di catalogo da formato Alpha-5 ("A0001" = 100001; lettere senza I e O).
    /// Restituisce −1 se il testo non è valido.
    /// </summary>
    public static int Alpha5ToNumber(string satnum)
    {
        string s = satnum.Trim();
        if (int.TryParse(s, out int n)) return n;
        if (s.Length != 5 || !int.TryParse(s.AsSpan(1), out int rest)) return -1;
        char c = char.ToUpperInvariant(s[0]);
        if (c is < 'A' or > 'Z' or 'I' or 'O') return -1;
        int v = c - 'A' + 10;
        if (c > 'I') v--;
        if (c > 'O') v--;
        return v * 10000 + rest;
    }

    /// <summary>Numero di catalogo nelle cinque colonne del TLE (Alpha-5 da 100000 in su); null se non ci sta.</summary>
    public static string? NumberToAlpha5(int n)
    {
        if (n is < 0 or > 339999) return null;
        if (n < 100000) return n.ToString("00000", CultureInfo.InvariantCulture);
        return "ABCDEFGHJKLMNPQRSTUVWXYZ"[n / 10000 - 10] + (n % 10000).ToString("0000", CultureInfo.InvariantCulture);
    }

    /// <summary>La riga con un altro numero di catalogo e la somma di controllo rifatta.</summary>
    public static string WithNumber(string line, string satnum)
    {
        string l = line[..2] + satnum + line[7..68];
        int sum = 0;
        foreach (char c in l) sum += c is >= '0' and <= '9' ? c - '0' : c == '-' ? 1 : 0;
        return l + (char)('0' + sum % 10);
    }
}
