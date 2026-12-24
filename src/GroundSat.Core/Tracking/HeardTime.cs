// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;

namespace GroundSat.Core.Tracking;

/// <summary>Ora di un ascolto scritta a mano: «21:34», «21.34.10», «23/12 21:34», «23/12/2026 21:34:10».</summary>
public static class HeardTime
{
    private static readonly string[] TimeOnly = ["H:m", "H:m:s"];
    private static readonly string[] Full = ["d/M/yyyy H:m", "d/M/yyyy H:m:s", "d/M/yy H:m", "d/M/yy H:m:s", "yyyy-M-d H:m", "yyyy-M-d H:m:s"];

    /// <param name="now">Ora attuale nello stesso fuso della scritta: completa giorno e anno mancanti con gli ultimi passati.</param>
    public static bool TryParse(string? text, DateTime now, out DateTime t)
    {
        t = default;
        string s = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        int sp = s.IndexOf(' ');
        s = s[..(sp + 1)] + s[(sp + 1)..].Replace('.', ':');         // 21.34 è un'ora; nella data il punto non si tocca
        bool P(string[] f, string x, out DateTime d) => DateTime.TryParseExact(x, f, CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        var late = now.AddHours(1);                                  // un'ora di margine per gli orologi diversi
        if (P(TimeOnly, s, out var h))
        {
            t = now.Date + h.TimeOfDay;
            if (t > late) t = t.AddDays(-1);
        }
        else if (sp > 0 && P(Full, s, out var f)) t = f;
        else if (sp > 0 && P(["d/M/yyyy H:m", "d/M/yyyy H:m:s"], s[..sp] + "/" + now.Year + s[sp..], out var d))
        {
            t = d;
            if (t > late) t = t.AddYears(-1);
        }
        else return false;
        t = DateTime.SpecifyKind(t, now.Kind);
        return true;
    }
}
