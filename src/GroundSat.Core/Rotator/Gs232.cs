// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.IO.Ports;
using System.Text.RegularExpressions;

namespace GroundSat.Core.Rotator;

/// <summary>Posizione letta dal rotore; elevazione null per i rotori solo azimut.</summary>
public readonly record struct RotatorPosition(double AzDeg, double? ElDeg);

/// <summary>
/// Protocollo Yaesu GS-232 (A e B), parlato da ARCO, ERC-M, interfacce Yaesu e molte altre.
/// Comandi usati: <c>C2</c> legge azimut ed elevazione, <c>C</c> solo l'azimut, <c>Maaa</c>
/// muove l'azimut, <c>Waaa eee</c> muove azimut ed elevazione, <c>S</c> ferma tutto.
/// </summary>
public static partial class Gs232
{
    public const string ReadBoth = "C2";
    public const string ReadAz = "C";
    public const string Stop = "S";

    /// <summary>Movimento: <c>Maaa</c> (solo azimut) o <c>Waaa eee</c>. Gradi interi, azimut fino a 450.</summary>
    public static string Move(double azDeg, double? elDeg)
    {
        int az = (int)Math.Round(Math.Clamp(azDeg, 0, 450));
        if (elDeg is not double el) return $"M{az:000}";
        int e = (int)Math.Round(Math.Clamp(el, 0, 180));
        return $"W{az:000} {e:000}";
    }

    /// <summary>
    /// Interpreta la risposta alla lettura: GS-232A <c>+0030+0000</c> (ARCO), GS-232B
    /// <c>AZ=030  EL=000</c>, oppure solo azimut <c>+0030</c> / <c>AZ=030</c>.
    /// </summary>
    public static bool TryParse(string? reply, out RotatorPosition pos)
    {
        pos = default;
        if (string.IsNullOrWhiteSpace(reply)) return false;
        var s = reply.Trim();
        var b = GsB().Match(s);
        if (b.Success)
        {
            double az = double.Parse(b.Groups[1].Value, CultureInfo.InvariantCulture);
            double? el = b.Groups[2].Success ? double.Parse(b.Groups[2].Value, CultureInfo.InvariantCulture) : null;
            pos = new RotatorPosition(az, el);
            return true;
        }
        var a = GsA().Match(s);
        if (a.Success)
        {
            double az = double.Parse(a.Groups[1].Value, CultureInfo.InvariantCulture);
            double? el = a.Groups[2].Success ? double.Parse(a.Groups[2].Value, CultureInfo.InvariantCulture) : null;
            pos = new RotatorPosition(az, el);
            return true;
        }
        return false;
    }

    [GeneratedRegex(@"AZ\s*=\s*(-?\d+(?:\.\d+)?)(?:\s*EL\s*=\s*(-?\d+(?:\.\d+)?))?", RegexOptions.IgnoreCase)]
    private static partial Regex GsB();

    [GeneratedRegex(@"^\+?(-?\d{3,4})(?:\s*\+?(-?\d{3,4}))?$")]
    private static partial Regex GsA();
}

/// <summary>Canale di comunicazione con il rotore: una riga di comando, una riga di risposta.</summary>
public interface IRotatorLink : IDisposable
{
    bool IsOpen { get; }
    /// <summary>Invia un comando (senza CR) e, se <paramref name="expectReply"/>, legge una riga di risposta.</summary>
    string? Exchange(string command, bool expectReply);
}

/// <summary>Collegamento su porta seriale (anche USB CDC come l'ARCO, dove il baud è irrilevante).</summary>
public sealed class SerialRotatorLink : IRotatorLink
{
    private readonly SerialPort _port;
    private readonly object _sync = new();

    public SerialRotatorLink(string portName, int baud = 9600)
    {
        _port = new SerialPort(portName, baud, Parity.None, 8, StopBits.One)
        {
            NewLine = "\r",
            ReadTimeout = 700,
            WriteTimeout = 700,
            DtrEnable = true,
            RtsEnable = true,
        };
        _port.Open();
    }

    public bool IsOpen => _port.IsOpen;

    public string? Exchange(string command, bool expectReply)
    {
        lock (_sync)
        {
            _port.DiscardInBuffer();
            _port.Write(command + "\r");
            if (!expectReply) return null;
            // risposta terminata da CR (con o senza LF)
            string line = _port.ReadLine();
            return line.Trim('\n', '\r', ' ');
        }
    }

    public void Dispose()
    {
        try { if (_port.IsOpen) _port.Close(); } catch (IOException) { }
        _port.Dispose();
    }
}
