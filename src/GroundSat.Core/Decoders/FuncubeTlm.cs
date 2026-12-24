// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Text;

namespace GroundSat.Core.Decoders;

/// <summary>
/// Telemetria del FUNcube-1 (AO-73): 1 byte di intestazione, 55 di telemetria in tempo reale, 200 di carico.
/// Formato e calibrazioni dai documenti pubblici di AMSAT-UK: «FUNcube-1 Downlink Data» 1.0 (as flown) e
/// «FUNcube-1 telemetry equations». Le grandezze dell'EPS arrivano già in mV, mA e °C.
/// </summary>
public sealed class FuncubeTlm
{
    /// <summary>Campi in ordine di trasmissione, il bit più significativo per primo: nome e numero di bit.</summary>
    private static readonly (string Name, int Bits)[] Layout =
    [
        ("pv1", 16), ("pv2", 16), ("pv3", 16), ("ipv", 16), ("vbat", 16), ("isys", 16), ("reboot", 16), ("eperr", 16),
        ("tb1", 8), ("tb2", 8), ("tb3", 8), ("tbat", 8), ("lu5", 8), ("lu3", 8), ("reset", 8), ("ppt", 8),
        ("sunx", 10), ("suny", 10), ("sunz", 10), ("txp", 10), ("txm", 10), ("typ", 10), ("tym", 10), ("v3", 10), ("i3", 10), ("v5", 10),
        ("dopp", 8), ("rssi", 8), ("trf", 8), ("irx", 8), ("itx3", 8), ("itx5", 8),
        ("prev", 8), ("pfwd", 8), ("tpa", 8), ("ipa", 8),
        ("ta0", 8), ("ta1", 8), ("dep0", 1), ("dep1", 1), ("dep2", 1), ("dep3", 1),
        ("seq", 24), ("ncmd", 6), ("lastcmd", 5), ("cmdok", 1),
        ("okasib", 1), ("okeps", 1), ("okpa", 1), ("okrf", 1), ("okmse", 1), ("okantb", 1), ("okanta", 1),
        ("eclipse", 1), ("safe", 1), ("hwabf", 1), ("swabf", 1), ("wait", 1),
    ];

    // temperatura della scheda PA: °C e conteggio dell'ADC, interpolati
    private static readonly (double C, double Adc)[] PaTable =
    [
        (87.983, 0), (55.3, 79), (49.6, 91), (45.3, 103), (41.1, 115), (37.6, 125), (35.7, 129), (33.6, 137), (30.6, 145), (27.6, 154),
        (25.1, 161), (22.6, 169), (20, 176), (17.6, 183), (15.1, 189), (12.6, 196), (10, 203), (7.5, 208), (5, 214), (2.4, 220), (0, 224),
        (-2.9, 230), (-5, 233), (-7.5, 237), (-10, 241), (-12.3, 244), (-15, 247), (-20, 252), (-22.846, 255),
    ];

    private static readonly string[] Types =
        [.. Enumerable.Range(1, 12).Select(i => "WO" + i), "HR1", "FM1", "FM2", "FM3", "HR2", "FM4", "FM5", "FM6", "HR3", "FM7", "FM8", "FM9"];
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    private readonly Dictionary<string, int> _raw = [];

    public string Satellite { get; private init; } = "";
    /// <summary>WO1…12 orbita intera, HR1…3 alta risoluzione, FM1…9 messaggi.</summary>
    public string FrameType { get; private init; } = "";
    /// <summary>Testo del messaggio (trame FM), altrimenti vuoto.</summary>
    public string Message { get; private init; } = "";

    /// <summary>Valore grezzo di un campo.</summary>
    public int Raw(string name) => _raw[name];
    public bool Flag(string name) => _raw[name] != 0;

    public double BatteryV => Raw("vbat") / 1000.0;
    public int SolarMa => Raw("ipv");
    public int SystemMa => Raw("isys");
    /// <summary>Temperatura con segno in complemento a due (°C).</summary>
    public int Celsius(string name) => (sbyte)Raw(name);
    public double PanelC(string name) => name switch
    {
        "txp" => 158.239 - 0.2073 * Raw(name),
        "txm" => 159.227 - 0.2083 * Raw(name),
        "typ" => 158.656 - 0.2076 * Raw(name),
        _ => 159.045 - 0.2087 * Raw(name),
    };
    public double RfC => 193.672 - 0.857 * Raw("trf");
    public double PaC => Interpolate(Raw("tpa"));
    public double PaMa => 0.5496 * Raw("ipa") + 2.5435;
    /// <summary>Potenze del PA (mW).</summary>
    public double ForwardMw => 0.005 * Math.Pow(Raw("pfwd"), 2.0629);
    public double ReverseMw => 0.005 * Math.Pow(Raw("prev"), 2.0629);

    /// <summary>
    /// Null se la trama non è del FUNcube-1: gli altri satelliti della famiglia (identificativo 1 o «esteso») hanno
    /// la stessa codifica di canale ma altri campi.
    /// </summary>
    public static FuncubeTlm? Parse(ReadOnlySpan<byte> d)
    {
        if (d.Length != Ao40Fec.DataBytes) return null;
        int id = d[0] >> 6, type = d[0] & 63;
        if (id is not (0 or 2) || type >= Types.Length) return null;
        string msg = "";
        if (Types[type].StartsWith("FM"))
        {
            var sb = new StringBuilder();
            foreach (byte b in d[56..])
            {
                if (b == 0) break;
                sb.Append(b is >= 32 and < 127 ? (char)b : ' ');
            }
            msg = sb.ToString().Trim();
        }
        var t = new FuncubeTlm { Satellite = id == 2 ? "FUNcube-1" : "FUNcube-1 EM", FrameType = Types[type], Message = msg };
        int pos = 8;
        foreach (var (name, bits) in Layout)
        {
            int v = 0;
            for (int k = 0; k < bits; k++, pos++) v = v << 1 | d[pos >> 3] >> (7 - (pos & 7)) & 1;
            t._raw[name] = v;
        }
        return t;
    }

    /// <summary>Compone una trama (sorgente simulata e test): campi non indicati a zero.</summary>
    public static byte[] Build(int type, IReadOnlyDictionary<string, int> values, string message = "")
    {
        var d = new byte[Ao40Fec.DataBytes];
        d[0] = (byte)(2 << 6 | type);
        int pos = 8;
        foreach (var (name, bits) in Layout)
        {
            int v = values.GetValueOrDefault(name);
            for (int k = bits - 1; k >= 0; k--, pos++) d[pos >> 3] |= (byte)((v >> k & 1) << (7 - (pos & 7)));
        }
        Encoding.ASCII.GetBytes(message.Length > 200 ? message[..200] : message).CopyTo(d, 56);
        return d;
    }

    private static double Interpolate(double adc)
    {
        for (int i = 1; i < PaTable.Length; i++)
        {
            var (c1, a1) = PaTable[i];
            var (c0, a0) = PaTable[i - 1];
            if (adc <= a1) return c0 + (c1 - c0) * (adc - a0) / (a1 - a0);
        }
        return PaTable[^1].C;
    }

    private static string N(double v, string format) => v.ToString(format, It).Replace('-', '−');

    /// <summary>I valori principali in una riga; quelli che il satellite dichiara non validi sono omessi.</summary>
    public string Summary()
    {
        var p = new List<string>();
        if (Flag("okeps")) p.Add($"batteria {N(BatteryV, "0.00")} V {N(Celsius("tbat"), "0")} °C · pannelli {SolarMa} mA · consumo {SystemMa} mA");
        if (Flag("okpa")) p.Add($"PA {N(ForwardMw, "0")} mW {N(PaC, "0")} °C");
        if (Flag("eclipse")) p.Add("eclisse");
        if (Flag("safe")) p.Add("SAFE MODE");
        p.Add($"seq {Raw("seq")}");
        return (Message.Length > 0 ? $"«{Message}» · " : "") + string.Join(" · ", p);
    }

    /// <summary>Gli stessi valori in tre righe corte (quattro con un messaggio), per il riquadro dell'ultimo pacchetto.</summary>
    public string Panel() =>
        (Message.Length > 0 ? (Message.Length > 46 ? Message[..45] + "…" : Message) + "\n" : "")
        + (Flag("okeps") ? $"Batt. {N(BatteryV, "0.00")} V {N(Celsius("tbat"), "0")} °C · pann. {SolarMa} mA · cons. {SystemMa} mA" : "EPS: dati non validi") + "\n"
        + (Flag("okpa") ? $"PA {N(ForwardMw, "0")} mW {N(PaC, "0")} °C" : "PA: —") + (Flag("okrf") ? $" · RF {N(RfC, "0")} °C" : "") + $" · seq {Raw("seq")}\n"
        + (Flag("okasib") ? $"X+ {N(PanelC("txp"), "0")}  X− {N(PanelC("txm"), "0")}  Y+ {N(PanelC("typ"), "0")}  Y− {N(PanelC("tym"), "0")} °C" : "Facce: —")
        + (Flag("safe") ? " · SAFE" : Flag("eclipse") ? " · eclisse" : "");

    /// <summary>Tutti i valori calibrati, una riga per sottosistema.</summary>
    public string Details()
    {
        string Ok(string flag) => Flag(flag) ? "" : "  (dati non validi)";
        string reset = Raw("reset") switch { 0 => "accensione", 1 => "esterno", 2 => "calo di tensione", 3 => "watchdog", 4 => "JTAG", _ => "altro" };
        string ppt = Raw("ppt") switch { 0 => "hardware", 1 => "MPPT", 2 => "fisso", _ => Raw("ppt").ToString() };
        string Yes(string f) => Flag(f) ? "sì" : "no";
        return string.Join("\n",
            $"{Satellite} · trama {FrameType} · sequenza {Raw("seq")}" + (Message.Length > 0 ? $"\nMessaggio: {Message}" : ""),
            $"EPS: batteria {N(BatteryV, "0.000")} V, {N(Celsius("tbat"), "0")} °C · corrente pannelli {SolarMa} mA · consumo {SystemMa} mA{Ok("okeps")}",
            $"Pannelli: {Raw("pv1")} / {Raw("pv2")} / {Raw("pv3")} mV · convertitori {N(Celsius("tb1"), "0")} / {N(Celsius("tb2"), "0")} / {N(Celsius("tb3"), "0")} °C · inseguimento {ppt}",
            $"Riavvii {Raw("reboot")} (ultimo: {reset}) · errori {Raw("eperr")} · latch-up 5 V {Raw("lu5")}, 3,3 V {Raw("lu3")}",
            $"Facce: X+ {N(PanelC("txp"), "0.0")} · X− {N(PanelC("txm"), "0.0")} · Y+ {N(PanelC("typ"), "0.0")} · Y− {N(PanelC("tym"), "0.0")} °C{Ok("okasib")}",
            $"Bus: {N(Raw("v3") * 4 / 1000.0, "0.00")} V {Raw("i3")} mA · {N(Raw("v5") * 6 / 1000.0, "0.00")} V",
            $"RF: {N(RfC, "0.0")} °C · RX {N(0.636 * Raw("irx"), "0")} mA · TX 3,3 V {N(0.636 * Raw("itx3"), "0")} mA, 5 V {N(1.272 * Raw("itx5"), "0")} mA · RSSI {Raw("rssi")}, Doppler {Raw("dopp")} (grezzi){Ok("okrf")}",
            $"PA: diretta {N(ForwardMw, "0")} mW · riflessa {N(ReverseMw, "0.0")} mW · {N(PaC, "0.0")} °C · {N(PaMa, "0")} mA{Ok("okpa")}",
            $"Eclisse {Yes("eclipse")} · safe mode {Yes("safe")} · comandi DTMF {Raw("ncmd")}, ultimo {Raw("lastcmd")} {(Flag("cmdok") ? "riuscito" : "non riuscito")}");
    }
}
