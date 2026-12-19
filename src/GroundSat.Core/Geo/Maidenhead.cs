// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Geo;

/// <summary>Locatore QTH Maidenhead (4, 6, 8 o 10 caratteri).</summary>
public static class Maidenhead
{
    /// <summary>Locatore di un punto; <paramref name="length"/> pari tra 2 e 10.</summary>
    public static string FromPoint(double latDeg, double lonDeg, int length = 6)
    {
        double lon = Math.Clamp(lonDeg + 180, 0, 359.999999999);
        double lat = Math.Clamp(latDeg + 90, 0, 179.999999999);
        var sb = new System.Text.StringBuilder(length);
        double lonStep = 20, latStep = 10;
        for (int pair = 0; pair < length / 2; pair++)
        {
            int div = pair == 0 ? 18 : (pair % 2 == 1 ? 10 : 24);
            if (pair > 0) { lonStep /= div; latStep /= div; }
            int a = (int)(lon / lonStep), b = (int)(lat / latStep);
            lon -= a * lonStep; lat -= b * latStep;
            if (pair % 2 == 1)
            {
                sb.Append((char)('0' + a)).Append((char)('0' + b));
            }
            else
            {
                char basech = pair == 0 ? 'A' : 'a';
                sb.Append((char)(basech + a)).Append((char)(basech + b));
            }
        }
        return sb.ToString();
    }

    /// <summary>Centro del riquadro indicato dal locatore; false se il testo non è valido.</summary>
    public static bool TryToPoint(string locator, out double latDeg, out double lonDeg)
    {
        latDeg = lonDeg = 0;
        string s = locator.Trim();
        if (s.Length < 2 || s.Length > 10 || s.Length % 2 != 0) return false;
        double lon = 0, lat = 0, lonStep = 20, latStep = 10;
        for (int pair = 0; pair < s.Length / 2; pair++)
        {
            char x = char.ToUpperInvariant(s[2 * pair]), y = char.ToUpperInvariant(s[2 * pair + 1]);
            int a, b;
            if (pair % 2 == 1)
            {
                if (x is < '0' or > '9' || y is < '0' or > '9') return false;
                a = x - '0'; b = y - '0';
            }
            else
            {
                int max = pair == 0 ? 18 : 24;
                a = x - 'A'; b = y - 'A';
                if (a < 0 || a >= max || b < 0 || b >= max) return false;
            }
            if (pair > 0)
            {
                int div = pair % 2 == 1 ? 10 : 24;
                lonStep /= div; latStep /= div;
            }
            lon += a * lonStep; lat += b * latStep;
        }
        lonDeg = lon + lonStep / 2 - 180;
        latDeg = lat + latStep / 2 - 90;
        return true;
    }
}
