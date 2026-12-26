// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using GroundSat.Core.Rotator;

namespace GroundSat.Core.Net;

/// <summary>Stato della radio come lo vede GroundSat (frequenze già corrette per il Doppler).</summary>
public sealed record RigSnapshot(long RxHz, long? TxHz, string Mode, int PassbandHz);

/// <summary>Stato del rotore per i programmi esterni.</summary>
public sealed record RotatorSnapshot(double? AzDeg, double? ElDeg, bool Tracking);

/// <summary>Ciò che i server chiedono all'applicazione; chiamato dai thread dei client.</summary>
public interface IRigEndpoint
{
    /// <summary>Null se non c'è un trasmettitore scelto.</summary>
    RigSnapshot? Snapshot { get; }
    /// <summary>Un programma esterno sintonizza l'RX: come girare la manopola. False se non si può.</summary>
    bool SetRxHz(long hz);
}

public interface IRotatorEndpoint
{
    /// <summary>Null se il rotore non è collegato.</summary>
    RotatorSnapshot? Snapshot { get; }
    /// <summary>Movimento chiesto da fuori: spegne TRACK. False se il rotore non c'è.</summary>
    bool SetPosition(double azDeg, double? elDeg);
    void Stop();
    void Park();
    void SetTracking(bool on);
}

/// <summary>Server TCP a righe di testo, un thread per client.</summary>
public abstract class LineServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Thread _accept;
    private volatile bool _quit;
    private int _clients;

    public int Port { get; }
    public int Clients => _clients;

    /// <param name="port">Porta TCP.</param>
    /// <param name="localOnly">Solo da questo PC (127.0.0.1) o da tutta la rete.</param>
    protected LineServer(int port, bool localOnly)
    {
        Port = port;
        _listener = new TcpListener(localOnly ? IPAddress.Loopback : IPAddress.Any, port);
        _listener.Start();
        _accept = new Thread(Accept) { IsBackground = true, Name = $"GroundSat TCP {port}" };
        _accept.Start();
    }

    private void Accept()
    {
        while (!_quit)
        {
            TcpClient c;
            try { c = _listener.AcceptTcpClient(); }
            catch (SocketException) { return; }
            catch (InvalidOperationException) { return; }     // fermato fra il controllo e l'ascolto, o già chiuso
            new Thread(() => Serve(c)) { IsBackground = true, Name = $"GroundSat client {Port}" }.Start();
        }
    }

    private void Serve(TcpClient c)
    {
        Interlocked.Increment(ref _clients);
        try
        {
            using (c)
            using (var s = c.GetStream())
            using (var r = new StreamReader(s, Encoding.ASCII))
            using (var w = new StreamWriter(s, Encoding.ASCII) { NewLine = "\n", AutoFlush = true })
            {
                while (!_quit && r.ReadLine() is string line)
                {
                    if (line.Trim().Length == 0) continue;
                    string? reply = Handle(line.Trim(), out bool close);
                    if (reply is not null) w.Write(reply);
                    if (close) break;
                }
            }
        }
        catch (IOException) { }
        catch (InvalidOperationException) { }                 // chiuso da noi, o client già scollegato
        finally { Interlocked.Decrement(ref _clients); }
    }

    /// <summary>Risposta completa (con gli a capo) a una riga; null per nessuna risposta.</summary>
    public abstract string? Handle(string line, out bool close);

    public void Dispose()
    {
        _quit = true;
        _listener.Stop();
        _accept.Join(1000);
    }
}

/// <summary>Riga di comando Hamlib: '+' iniziale per le risposte estese, nome lungo con '\'.</summary>
internal readonly record struct HamlibCmd(bool Extended, string Name, string[] Args)
{
    public static HamlibCmd Parse(string line, IReadOnlyDictionary<string, string> longNames)
    {
        bool ext = line.StartsWith('+');
        if (ext) line = line[1..].TrimStart();
        string name;
        string rest;
        if (line.StartsWith('\\'))
        {
            int sp = line.IndexOf(' ');
            string lng = sp < 0 ? line[1..] : line[1..sp];
            rest = sp < 0 ? "" : line[(sp + 1)..];
            name = longNames.TryGetValue(lng, out var sh) ? sh : lng;
        }
        else
        {
            name = line[..1];
            rest = line[1..];
        }
        return new HamlibCmd(ext, name, rest.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}

/// <summary>
/// Server compatibile con rigctld di Hamlib (porta 4532): i programmi esterni (SDR++, SDR Console,
/// WSJT-X con "Hamlib NET rigctl"…) leggono la frequenza di ricezione già corretta per il Doppler e,
/// sintonizzando, spostano l'ascolto nel transponder. La PTT non passa da GroundSat.
/// Risposte ricalcate su rigctld 4.7 (radio fittizia, protocollo 1).
/// </summary>
public sealed class RigctldServer(IRigEndpoint rig, int port = 4532, bool localOnly = true) : LineServer(port, localOnly)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly Dictionary<string, string> Long = new()
    {
        ["get_freq"] = "f", ["set_freq"] = "F", ["get_mode"] = "m", ["set_mode"] = "M",
        ["get_vfo"] = "v", ["set_vfo"] = "V", ["get_ptt"] = "t", ["set_ptt"] = "T",
        ["get_split_vfo"] = "s", ["set_split_vfo"] = "S", ["get_split_freq"] = "i", ["set_split_freq"] = "I",
        ["get_info"] = "_", ["quit"] = "q",
    };

    /// <summary>Come rigctld 4.7 con la radio fittizia (modello 1), con PTT assente e chiusura "done".</summary>
    internal const string DumpState =
        "1\n1\n0\n" +
        "150000.000000 1500000000.000000 0x1ff -1 -1 0x17e00007 0x1f\n0 0 0 0 0 0 0\n" +
        "150000.000000 1500000000.000000 0x1ff 5000 100000 0x17e00007 0x1f\n0 0 0 0 0 0 0\n" +
        "0x1ff 1\n0x1ff 0\n0 0\n" +
        "0xc 2400\n0xc 1800\n0xc 3000\n0xc 0\n0x2 500\n0x2 2400\n0x2 50\n0x2 0\n0x10 300\n0x10 2400\n0x10 50\n0x10 0\n" +
        "0x1 8000\n0x1 2400\n0x1 10000\n0x20 15000\n0x20 8000\n0x40 230000\n0 0\n" +
        "9990\n9990\n10000\n0\n10 \n10 20 30 \n" +
        "0xffffffffffffffff\n0xffffffffffffffff\n0xfffffffff7ffffff\n0xfffeff7083ffffff\n0xffffffffffffffff\n0xffffffffffffffbf\n" +
        // blocco chiave=valore dei client Hamlib 4.x, chiuso da "done" (senza, il client resta in attesa)
        "vfo_ops=0x0\nptt_type=0x0\ntargetable_vfo=0x0\nhas_set_vfo=1\nhas_get_vfo=1\nhas_set_freq=1\nhas_get_freq=1\n" +
        "has_set_conf=0\nhas_get_conf=0\nhas_power2mW=0\nhas_mW2power=0\ntimeout=0\nrig_model=2\n" +
        "rigctld_version=GroundSat\ndone\n";

    private static string Rprt(int code) => $"RPRT {code}\n";

    public override string? Handle(string line, out bool close)
    {
        close = false;
        var c = HamlibCmd.Parse(line, Long);
        var snap = rig.Snapshot;
        switch (c.Name)
        {
            case "dump_state": return DumpState;
            case "chk_vfo": return c.Extended ? "chk_vfo:\nCHKVFO: 0\nRPRT 0\n" : "0\n";
            case "get_powerstat": return c.Extended ? "get_powerstat:\nPower Status: 1\nRPRT 0\n" : "1\n";
            case "_": return c.Extended ? "get_info:\nInfo: GroundSat\nRPRT 0\n" : "GroundSat\n";
            case "q": case "Q": close = true; return null;

            case "f":
                if (snap is null) return Rprt(-11);
                return c.Extended ? $"get_freq:\nFrequency: {snap.RxHz}\nRPRT 0\n" : $"{snap.RxHz}\n";
            case "F":
            {
                if (c.Args.Length == 0 || !double.TryParse(c.Args[^1], NumberStyles.Float, Inv, out double hz)) return Rprt(-1);
                int code = rig.SetRxHz((long)Math.Round(hz)) ? 0 : -11;
                return (c.Extended ? $"set_freq: {c.Args[^1]}\n" : "") + Rprt(code);
            }
            case "m":
                if (snap is null) return Rprt(-11);
                return c.Extended ? $"get_mode:\nMode: {snap.Mode}\nPassband: {snap.PassbandHz}\nRPRT 0\n" : $"{snap.Mode}\n{snap.PassbandHz}\n";
            case "v":
                return c.Extended ? "get_vfo:\nVFO: VFOA\nRPRT 0\n" : "VFOA\n";
            case "t":
                return c.Extended ? "get_ptt:\nPTT: 0\nRPRT 0\n" : "0\n";
            case "s":
            {
                bool split = snap?.TxHz is not null;
                string vfo = split ? "VFOB" : "None";
                return c.Extended ? $"get_split_vfo:\nSplit: {(split ? 1 : 0)}\nTX VFO: {vfo}\nRPRT 0\n" : $"{(split ? 1 : 0)}\n{vfo}\n";
            }
            case "i":
            {
                long tx = snap?.TxHz ?? 0;
                return c.Extended ? $"get_split_freq:\nTX Frequency: {tx}\nRPRT 0\n" : $"{tx}\n";
            }
            // modo e VFO: li decide GroundSat dal trasmettitore; si accettano senza effetto
            case "M": case "V": case "S":
                return (c.Extended ? $"{c.Name}: {string.Join(' ', c.Args)}\n" : "") + Rprt(0);
            // la trasmissione e l'uplink non si comandano da fuori
            case "T": case "I":
                return Rprt(-11);
            default:
                return Rprt(-4);
        }
    }
}

/// <summary>
/// Server compatibile con rotctld di Hamlib (porta 4533): Gpredict, Look4Sat e simili leggono e
/// muovono il rotore di GroundSat. Un movimento chiesto da fuori spegne TRACK.
/// </summary>
public sealed class RotctldServer(IRotatorEndpoint rot, RotatorLimits limits, int port = 4533, bool localOnly = true)
    : LineServer(port, localOnly)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly Dictionary<string, string> Long = new()
    {
        ["get_pos"] = "p", ["set_pos"] = "P", ["stop"] = "S", ["park"] = "K", ["get_info"] = "_", ["quit"] = "q",
    };

    private static string Rprt(int code) => $"RPRT {code}\n";

    public override string? Handle(string line, out bool close)
    {
        close = false;
        var c = HamlibCmd.Parse(line, Long);
        switch (c.Name)
        {
            case "dump_state":
                return $"1\n1\n{limits.MinAz.ToString("F6", Inv)}\n{limits.MaxAz.ToString("F6", Inv)}\n" +
                       $"{limits.MinEl.ToString("F6", Inv)}\n{limits.MaxEl.ToString("F6", Inv)}\n";
            case "_": return c.Extended ? "get_info:\nInfo: GroundSat\nRPRT 0\n" : "GroundSat\n";
            case "q": case "Q": close = true; return null;
            case "p":
            {
                if (rot.Snapshot is not { AzDeg: double az } s) return Rprt(-11);
                string a = az.ToString("F6", Inv), e = (s.ElDeg ?? 0).ToString("F6", Inv);
                return c.Extended ? $"get_pos:\nAzimuth: {a}\nElevation: {e}\nRPRT 0\n" : $"{a}\n{e}\n";
            }
            case "P":
            {
                if (c.Args.Length < 1 || !double.TryParse(c.Args[0], NumberStyles.Float, Inv, out double az)) return Rprt(-1);
                double? el = c.Args.Length > 1 && double.TryParse(c.Args[1], NumberStyles.Float, Inv, out double e) ? e : null;
                if (az < limits.MinAz || az > limits.MaxAz || el < limits.MinEl || el > limits.MaxEl) return Rprt(-1);
                int code = rot.SetPosition(az, el) ? 0 : -11;
                return (c.Extended ? $"set_pos: {string.Join(' ', c.Args)}\n" : "") + Rprt(code);
            }
            case "S":
                rot.Stop();
                return (c.Extended ? "stop:\n" : "") + Rprt(0);
            case "K":
                rot.Park();
                return (c.Extended ? "park:\n" : "") + Rprt(0);
            default:
                return Rprt(-4);
        }
    }
}

/// <summary>Limiti dichiarati ai client rotctld.</summary>
public sealed record RotatorLimits(double MinAz, double MaxAz, double MinEl, double MaxEl);

/// <summary>
/// Server UDP compatibile con l'«UDP Control» di PstRotator (porta 12000): i programmi che sanno
/// comandare PstRotator comandano il rotore di GroundSat. Risposte (AZ:, EL:, MODE:) alla porta + 1
/// dell'indirizzo che ha mandato la domanda.
/// </summary>
public sealed class PstUdpServer : IDisposable
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly UdpClient _udp;
    private readonly IRotatorEndpoint _rot;
    private readonly Thread _thread;
    private volatile bool _quit;

    public int Port { get; }
    public DateTime LastMessageUtc { get; private set; }

    public PstUdpServer(IRotatorEndpoint rot, int port = PstProtocol.DefaultPort, bool localOnly = true)
    {
        _rot = rot;
        Port = port;
        _udp = new UdpClient(new IPEndPoint(localOnly ? IPAddress.Loopback : IPAddress.Any, port));
        _thread = new Thread(Run) { IsBackground = true, Name = "GroundSat PST UDP" };
        _thread.Start();
    }

    private void Run()
    {
        while (!_quit)
        {
            IPEndPoint? from = null;
            byte[] data;
            try { data = _udp.Receive(ref from); }
            catch (SocketException) { if (_quit) return; continue; }
            catch (ObjectDisposedException) { return; }
            LastMessageUtc = DateTime.UtcNow;
            foreach (string reply in Process(Encoding.ASCII.GetString(data)))
            {
                byte[] b = Encoding.ASCII.GetBytes(reply);
                try { _udp.Send(b, b.Length, new IPEndPoint(from!.Address, Port + 1)); }
                catch (SocketException) { }
            }
        }
    }

    /// <summary>Esegue un messaggio e restituisce le risposte da mandare.</summary>
    public IEnumerable<string> Process(string msg)
    {
        var parsed = PstProtocol.Parse(msg);
        if (parsed is not { } p) yield break;
        double? az = null, el = null;
        foreach (var (name, value) in p.Commands)
        {
            switch (name)
            {
                case "STOP" when value == "1": _rot.Stop(); break;
                case "PARK" when value == "1": _rot.Park(); break;
                case "TRACK": _rot.SetTracking(value == "1"); break;
                case "AZIMUTH" when double.TryParse(value, NumberStyles.Float, Inv, out double a): az = a; break;
                case "ELEVATION" when double.TryParse(value, NumberStyles.Float, Inv, out double e): el = e; break;
            }
        }
        if (az is not null || el is not null)
        {
            var s = _rot.Snapshot;
            double target = az ?? s?.AzDeg ?? 0;
            _rot.SetPosition(target, el ?? (az is null ? null : s?.ElDeg));
        }
        foreach (string q in p.Queries)
        {
            var s = _rot.Snapshot;
            switch (q)
            {
                case "AZ?" when s?.AzDeg is double a: yield return $"AZ:{a.ToString("0.0", Inv)}\r"; break;
                case "EL?" when s is not null: yield return $"EL:{(s.ElDeg ?? 0).ToString("0.0", Inv)}\r"; break;
                case "MODE?": yield return $"MODE:{(s?.Tracking == true ? 1 : 0)}\r"; break;
            }
        }
    }

    public void Dispose()
    {
        _quit = true;
        _udp.Dispose();
        _thread.Join(1000);
    }
}
