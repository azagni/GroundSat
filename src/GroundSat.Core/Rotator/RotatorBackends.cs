// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace GroundSat.Core.Rotator;

/// <summary>Un modo di parlare con il rotore: GS-232 su seriale, oppure PstRotator via UDP.</summary>
public interface IRotatorBackend : IDisposable
{
    bool IsOpen { get; }
    /// <summary>Posizione letta; null se la risposta non si capisce (vedi <see cref="LastReply"/>).</summary>
    RotatorPosition? Read();
    /// <summary>Muove; restituisce il comando inviato (per la barra di stato).</summary>
    string Move(double azDeg, double? elDeg);
    string Stop();
    string? LastReply { get; }
}

/// <summary>Rotore Yaesu GS-232 (ARCO, ERC-M) su un <see cref="IRotatorLink"/>.</summary>
public sealed class Gs232Backend(IRotatorLink link, bool readElevation) : IRotatorBackend
{
    public bool IsOpen => link.IsOpen;
    public string? LastReply { get; private set; }

    public RotatorPosition? Read()
    {
        LastReply = link.Exchange(readElevation ? Gs232.ReadBoth : Gs232.ReadAz, true);
        if (!Gs232.TryParse(LastReply, out var pos)) return null;
        return readElevation ? pos : pos with { ElDeg = null };
    }

    public string Move(double azDeg, double? elDeg)
    {
        string c = Gs232.Move(azDeg, elDeg);
        link.Exchange(c, false);
        return c;
    }

    public string Stop()
    {
        link.Exchange(Gs232.Stop, false);
        return Gs232.Stop;
    }

    public void Dispose() => link.Dispose();
}

/// <summary>
/// Messaggi UDP di PstRotator (manuale, cap. «UDP Control»): comandi <c>&lt;PST&gt;&lt;AZIMUTH&gt;85&lt;/AZIMUTH&gt;&lt;/PST&gt;</c>
/// sulla porta di controllo (12000), risposte <c>AZ:xxx.x</c>/<c>EL:yy.y</c> sulla porta + 1.
/// </summary>
public static partial class PstProtocol
{
    public const int DefaultPort = 12000;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Move(double azDeg, double? elDeg)
    {
        double az = ((azDeg % 360) + 360) % 360;
        var sb = new StringBuilder("<PST><AZIMUTH>").Append(Math.Round(az).ToString("0", Inv)).Append("</AZIMUTH>");
        if (elDeg is double el) sb.Append("<ELEVATION>").Append(Math.Round(Math.Clamp(el, 0, 180)).ToString("0", Inv)).Append("</ELEVATION>");
        return sb.Append("</PST>").ToString();
    }

    public const string Stop = "<PST><STOP>1</STOP></PST>";
    public const string AskAz = "<PST>AZ?</PST>";
    public const string AskEl = "<PST>EL?</PST>";

    [GeneratedRegex(@"^(AZ|EL):\s*(-?\d+(?:\.\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex PositionLine();

    /// <summary>Riconosce <c>AZ:123.4</c> o <c>EL:12.0</c>.</summary>
    public static bool TryParsePosition(string? line, out string axis, out double value)
    {
        axis = ""; value = 0;
        if (line is null) return false;
        var m = PositionLine().Match(line.Trim());
        if (!m.Success) return false;
        axis = m.Groups[1].Value.ToUpperInvariant();
        return double.TryParse(m.Groups[2].Value, NumberStyles.Float, Inv, out value);
    }

    [GeneratedRegex(@"<([A-Z+ ]+)>\s*([^<]*)\s*</\s*\1\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    [GeneratedRegex(@"<PST>\s*([A-Z+]+\?)\s*</PST>", RegexOptions.IgnoreCase)]
    private static partial Regex Query();

    /// <summary>
    /// Scompone un messaggio <c>&lt;PST&gt;…&lt;/PST&gt;</c> in comandi (nome, valore) e interrogazioni
    /// (<c>AZ?</c>, <c>EL?</c>, <c>MODE?</c>…). Null se non è un messaggio PST.
    /// </summary>
    public static (List<(string Name, string Value)> Commands, List<string> Queries)? Parse(string msg)
    {
        string m = msg.Trim();
        if (!m.StartsWith("<PST>", StringComparison.OrdinalIgnoreCase) || !m.EndsWith("</PST>", StringComparison.OrdinalIgnoreCase))
            return null;
        var cmds = new List<(string, string)>();
        string inner = m[5..^6];
        foreach (Match t in Tag().Matches(inner))
            cmds.Add((t.Groups[1].Value.Trim().ToUpperInvariant(), t.Groups[2].Value.Trim()));
        var qs = new List<string>();
        foreach (Match q in Query().Matches(m)) qs.Add(q.Groups[1].Value.ToUpperInvariant());
        return (cmds, qs);
    }
}

/// <summary>
/// Rotore comandato attraverso PstRotator (che a sua volta pilota qualsiasi controller):
/// GroundSat manda azimut ed elevazione alla porta di controllo e legge la posizione con AZ?/EL?,
/// le cui risposte arrivano sulla porta + 1 di questo PC.
/// </summary>
public sealed class PstRotatorBackend : IRotatorBackend
{
    private readonly UdpClient _udp;
    private readonly IPEndPoint _target;
    private readonly bool _readElevation;

    public PstRotatorBackend(string host, int port, bool readElevation)
    {
        var addr = Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                   ?? throw new IOException($"host {host} non trovato");
        _target = new IPEndPoint(addr, port);
        _readElevation = readElevation;
        _udp = new UdpClient(new IPEndPoint(IPAddress.Any, port + 1));   // le risposte arrivano qui
        _udp.Client.ReceiveTimeout = 700;
    }

    public bool IsOpen => true;
    public string? LastReply { get; private set; }

    private void Send(string msg)
    {
        byte[] b = Encoding.ASCII.GetBytes(msg);
        _udp.Send(b, b.Length, _target);
    }

    private void Drain()
    {
        while (_udp.Available > 0) { IPEndPoint? ep = null; _udp.Receive(ref ep); }
    }

    private double Ask(string query, string axis)
    {
        Send(query);
        var until = DateTime.UtcNow.AddMilliseconds(700);
        while (DateTime.UtcNow < until)
        {
            IPEndPoint? ep = null;
            byte[] r;
            try { r = _udp.Receive(ref ep); }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut) { break; }
            LastReply = Encoding.ASCII.GetString(r).Trim();
            foreach (var line in LastReply.Split('\r', '\n', StringSplitOptions.RemoveEmptyEntries))
                if (PstProtocol.TryParsePosition(line, out string a, out double v) && a == axis) return v;
        }
        throw new TimeoutException("PstRotator non risponde (UDP Control attivo?)");
    }

    public RotatorPosition? Read()
    {
        Drain();
        double az = Ask(PstProtocol.AskAz, "AZ");
        double? el = _readElevation ? Ask(PstProtocol.AskEl, "EL") : null;
        return new RotatorPosition(az, el);
    }

    public string Move(double azDeg, double? elDeg)
    {
        string m = PstProtocol.Move(azDeg, _readElevation ? elDeg : null);
        Send(m);
        return m;
    }

    public string Stop()
    {
        Send(PstProtocol.Stop);
        return PstProtocol.Stop;
    }

    public void Dispose() => _udp.Dispose();
}
