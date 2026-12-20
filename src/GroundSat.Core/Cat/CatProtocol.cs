// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Text;
using GroundSat.Core.Tracking;

namespace GroundSat.Core.Cat;

/// <summary>Modi operativi che GroundSat imposta sulla radio.</summary>
public enum CatMode { Lsb, Usb, Cw, Fm, Am }

/// <summary>Radio supportate.</summary>
public enum RadioModel { Ic7000, Ts2000, Ic9700, Hamlib }

public static class Radios
{
    public static string Name(RadioModel m) => m switch
    {
        RadioModel.Ic7000 => "Icom IC-7000",
        RadioModel.Ts2000 => "Kenwood TS-2000",
        RadioModel.Ic9700 => "Icom IC-9700",
        RadioModel.Hamlib => "Hamlib (rigctld)",
        _ => m.ToString(),
    };

    /// <summary>Velocità predefinita: IC-9700 USB 115200, TS-2000 9600 (menu 56), IC-7000 19200.</summary>
    public static int DefaultBaud(RadioModel m) => m switch
    {
        RadioModel.Ic9700 => 115200,
        RadioModel.Ts2000 => 9600,
        _ => 19200,
    };

    /// <summary>Indirizzo CI-V predefinito (solo Icom).</summary>
    public static byte DefaultCivAddress(RadioModel m) => m == RadioModel.Ic9700 ? (byte)0xA2 : (byte)0x70;

    /// <summary>Full duplex vero (uplink e downlink contemporanei): TS-2000 e IC-9700 in modo satellite.
    /// Per Hamlib dipende dalla gestione dei VFO: vale <see cref="IRadioDriver.FullDuplex"/>.</summary>
    public static bool FullDuplex(RadioModel m) => m is RadioModel.Ts2000 or RadioModel.Ic9700;
}

/// <summary>Modi da impostare per downlink e uplink, ricavati dai campi SatNOGS.</summary>
public static class CatModes
{
    /// <summary>Modo SatNOGS (es. "FM", "USB", "SSB", "CW", "AFSK", "BPSK") nel modo radio corrispondente.</summary>
    public static CatMode? FromSatnogs(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode)) return null;
        string m = mode.Trim().ToUpperInvariant();
        if (m.Contains("LSB")) return CatMode.Lsb;
        if (m.Contains("USB") || m.Contains("SSB") || m.Contains("LINEAR") || m.Contains("BPSK") || m.Contains("PSK")) return CatMode.Usb;
        if (m.StartsWith("CW", StringComparison.Ordinal)) return CatMode.Cw;
        if (m.StartsWith("AM", StringComparison.Ordinal) && !m.StartsWith("AMSAT", StringComparison.Ordinal)) return CatMode.Am;
        // FM, AFSK, GMSK, FSK, APRS, SSTV e simili si ricevono con il ricevitore FM
        if (m.Contains("FM") || m.Contains("FSK") || m.Contains("GMSK") || m.Contains("APRS") || m.Contains("SSTV") || m.Contains("DSTAR") || m.Contains("DMR")) return CatMode.Fm;
        return null;
    }

    /// <summary>
    /// Modi di downlink e uplink. Su un transponder invertente con SSB, se SatNOGS non dà il modo di
    /// salita, la salita è nella banda laterale opposta (USB giù → LSB su).
    /// </summary>
    public static (CatMode? Rx, CatMode? Tx) For(Transmitter tx)
    {
        CatMode? rx = FromSatnogs(tx.Mode);
        CatMode? up = FromSatnogs(tx.UplinkMode);
        if (tx.UplinkLow is null) return (rx, null);
        if (up is null || (tx.Invert && up == rx && rx is CatMode.Usb or CatMode.Lsb))
            up = rx switch
            {
                CatMode.Usb when tx.Invert => CatMode.Lsb,
                CatMode.Lsb when tx.Invert => CatMode.Usb,
                _ => up ?? rx,
            };
        return (rx, up);
    }
}

/// <summary>Trame Icom CI-V: <c>FE FE to from cmd [sub] [data] FD</c>, frequenza in 5 byte BCD dal meno significativo.</summary>
public static class IcomCiv
{
    public const byte Preamble = 0xFE, End = 0xFD, Ok = 0xFB, Ng = 0xFA, Controller = 0xE0;

    public static byte[] Frame(byte to, params byte[] body)
    {
        var f = new byte[body.Length + 5];
        f[0] = Preamble; f[1] = Preamble; f[2] = to; f[3] = Controller;
        body.CopyTo(f, 4);
        f[^1] = End;
        return f;
    }

    /// <summary>Frequenza in Hz → 5 byte BCD, cifre basse per prime (10 cifre, fino a 9,99 GHz).</summary>
    public static byte[] Bcd(long hz)
    {
        if (hz < 0 || hz > 9_999_999_999) throw new ArgumentOutOfRangeException(nameof(hz));
        var b = new byte[5];
        for (int i = 0; i < 5; i++)
        {
            int lo = (int)(hz % 10); hz /= 10;
            int hi = (int)(hz % 10); hz /= 10;
            b[i] = (byte)((hi << 4) | lo);
        }
        return b;
    }

    public static long? FromBcd(ReadOnlySpan<byte> b)
    {
        if (b.Length < 5) return null;
        long hz = 0, mul = 1;
        for (int i = 0; i < 5; i++)
        {
            int lo = b[i] & 0x0F, hi = b[i] >> 4;
            if (lo > 9 || hi > 9) return null;
            hz += lo * mul; mul *= 10;
            hz += hi * mul; mul *= 10;
        }
        return hz;
    }

    /// <summary>Codice del comando 06 (comune a IC-7000 e IC-9700).</summary>
    public static byte Mode(CatMode m) => m switch
    {
        CatMode.Lsb => 0x00,
        CatMode.Usb => 0x01,
        CatMode.Am => 0x02,
        CatMode.Cw => 0x03,
        CatMode.Fm => 0x05,
        _ => 0x01,
    };
}

/// <summary>Comandi Kenwood ASCII terminati da ';' (TS-2000).</summary>
public static class KenwoodCat
{
    /// <summary>Frequenza a 11 cifre in Hz: <c>FA00145800000;</c>.</summary>
    public static string Freq(string vfo, long hz) => vfo + hz.ToString("D11", CultureInfo.InvariantCulture) + ";";

    public static long? ParseFreq(string? reply, string vfo)
    {
        if (reply is null || !reply.StartsWith(vfo, StringComparison.Ordinal) || reply.Length < vfo.Length + 11) return null;
        return long.TryParse(reply.AsSpan(vfo.Length, 11), NumberStyles.None, CultureInfo.InvariantCulture, out long hz) ? hz : null;
    }

    /// <summary>Parametro del comando MD.</summary>
    public static char Mode(CatMode m) => m switch
    {
        CatMode.Lsb => '1',
        CatMode.Usb => '2',
        CatMode.Cw => '3',
        CatMode.Fm => '4',
        CatMode.Am => '5',
        _ => '2',
    };

    /// <summary>
    /// Dalla risposta <c>SA P1..P7 P8(8 car.);</c> il comando che accende il modo satellite con TRACE spento
    /// (GroundSat imposta da sé uplink e downlink), lasciando gli altri parametri come sono.
    /// Null se è già così o la risposta non è valida.
    /// </summary>
    public static string? SatelliteOnCommand(string? saReply)
    {
        if (saReply is null || !saReply.StartsWith("SA", StringComparison.Ordinal) || saReply.Length < 9) return null;
        var p = saReply.Substring(2, 7).ToCharArray();   // P1..P7
        if (p.Any(c => c is < '0' or > '9')) return null;
        if (p[0] == '1' && p[4] == '0') return null;
        p[0] = '1';     // P1 modo satellite ON
        p[4] = '0';     // P5 TRACE OFF
        return "SA" + new string(p) + ";";
    }

    public static byte[] Bytes(string s) => Encoding.ASCII.GetBytes(s);
}
