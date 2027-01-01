// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Text;

namespace GroundSat.Core.Log;

/// <summary>Un QSO per il file ADIF.</summary>
public sealed record QsoRecord(string Call, string Grid, string RstSent, string RstRcvd, DateTime StartUtc, DateTime EndUtc,
                               string MyCall, string MyGrid, double TxHz = 0, double RxHz = 0, string SatName = "")
{
    public string Mode { get; init; } = "MFSK";
    public string Submode { get; init; } = "FT4";
}

/// <summary>Scrittura dei QSO in ADIF 3: FT4 (MODE MFSK, SUBMODE FT4) e packet (MODE PKT).</summary>
public static class Adif
{
    private static readonly (string Name, double Lo, double Hi)[] Bands =
    [
        ("160m", 1.8, 2), ("80m", 3.5, 4), ("60m", 5.06, 5.45), ("40m", 7, 7.3), ("30m", 10.1, 10.15), ("20m", 14, 14.35),
        ("17m", 18.068, 18.168), ("15m", 21, 21.45), ("12m", 24.89, 24.99), ("10m", 28, 29.7), ("6m", 50, 54), ("4m", 70, 71),
        ("2m", 144, 148), ("1.25m", 222, 225), ("70cm", 420, 450), ("23cm", 1240, 1300), ("13cm", 2300, 2450),
        ("6cm", 5650, 5925), ("3cm", 10000, 10500),
    ];

    public static string Band(double hz) => Bands.FirstOrDefault(b => hz / 1e6 >= b.Lo && hz / 1e6 <= b.Hi).Name ?? "";

    /// <summary>
    /// Sigla del satellite per SAT_NAME: quella fra parentesi se somiglia a una sigla OSCAR («OSCAR 7 (AO-7)» → AO-7),
    /// altrimenti il nome intero.
    /// </summary>
    public static string SatName(string name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(name, @"\(([A-Z]{1,4}-\d+[A-Z]?)\)");
        return m.Success ? m.Groups[1].Value : name.Trim();
    }

    public static string Record(QsoRecord q)
    {
        var s = new StringBuilder();
        void F(string tag, string v) { if (v.Length > 0) s.Append('<').Append(tag).Append(':').Append(v.Length).Append('>').Append(v).Append(' '); }
        string D(DateTime t, string f) => t.ToString(f, CultureInfo.InvariantCulture);
        string M(double hz) => hz > 0 ? (hz / 1e6).ToString("0.000000", CultureInfo.InvariantCulture) : "";
        F("CALL", q.Call); F("GRIDSQUARE", q.Grid); F("MODE", q.Mode); F("SUBMODE", q.Submode);
        F("RST_SENT", q.RstSent); F("RST_RCVD", q.RstRcvd);
        F("QSO_DATE", D(q.StartUtc, "yyyyMMdd")); F("TIME_ON", D(q.StartUtc, "HHmmss"));
        F("QSO_DATE_OFF", D(q.EndUtc, "yyyyMMdd")); F("TIME_OFF", D(q.EndUtc, "HHmmss"));
        F("BAND", Band(q.TxHz)); F("FREQ", M(q.TxHz)); F("BAND_RX", Band(q.RxHz)); F("FREQ_RX", M(q.RxHz));
        F("STATION_CALLSIGN", q.MyCall); F("MY_GRIDSQUARE", q.MyGrid);
        if (q.SatName.Length > 0) { F("PROP_MODE", "SAT"); F("SAT_NAME", q.SatName); }
        return s.Append("<EOR>").ToString();
    }

    /// <summary>Aggiunge il QSO al file, creandolo con la sua intestazione se manca.</summary>
    public static void Append(string path, QsoRecord q)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        string head = File.Exists(path) ? "" : $"GroundSat, log {(q.Submode.Length > 0 ? q.Submode : q.Mode)}\n<ADIF_VER:5>3.1.4 <PROGRAMID:9>GroundSat <EOH>\n";
        File.AppendAllText(path, head + Record(q) + "\n");
    }
}
