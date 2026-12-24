// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace GroundSat.Core.Cat;

/// <summary>Come Hamlib gestisce le due frequenze.</summary>
public enum HamlibVfoMode
{
    /// <summary>Half duplex: RX sul VFO A, TX in split (set_split_freq), come l'IC-7000 nativo.</summary>
    Split,
    /// <summary>Full duplex in modo satellite: downlink sulla banda Sub, uplink sulla Main.</summary>
    MainSub,
}

/// <summary>
/// Collegamento TCP con attesa massima, fatto tutto nel thread chiamante. ConnectAsync().Wait() ha bisogno di un thread
/// libero del pool per accorgersi che il collegamento è riuscito: col PC molto occupato scade anche se il server è pronto.
/// </summary>
public static class TcpConnector
{
    /// <summary>Collega provando prima gli indirizzi IPv4 (rigctld ascolta di solito solo lì, anche con "localhost").</summary>
    /// <exception cref="TimeoutException">nessuna risposta entro <paramref name="timeoutMs"/></exception>
    /// <exception cref="SocketException">collegamento rifiutato o nome sconosciuto</exception>
    public static TcpClient Connect(string host, int port, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        IPAddress[] all = IPAddress.TryParse(host, out var ip) ? [ip] : Dns.GetHostAddresses(host);
        SocketException? last = null;
        foreach (var a in all.OrderBy(x => x.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
        {
            int left = timeoutMs - (int)sw.ElapsedMilliseconds;
            if (left <= 0) break;
            try
            {
                if (TryConnect(new IPEndPoint(a, port), left) is Socket s) return new TcpClient { Client = s };
            }
            catch (SocketException ex) { last = ex; }
        }
        throw last ?? (Exception)new TimeoutException($"{host}:{port} non risponde");
    }

    /// <summary>Socket collegato, null se il tempo scade; un rifiuto lancia SocketException.</summary>
    private static Socket? TryConnect(IPEndPoint ep, int timeoutMs)
    {
        var s = new Socket(ep.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            s.Blocking = false;
            try { s.Connect(ep); }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.WouldBlock or SocketError.InProgress) { }
            var write = new List<Socket> { s };
            var error = new List<Socket> { s };       // Windows segnala qui il rifiuto, Linux come "scrivibile"
            Socket.Select(null, write, error, TimeSpan.FromMilliseconds(timeoutMs));
            if (write.Count == 0 && error.Count == 0) { s.Dispose(); return null; }
            int err = (int)s.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Error)!;
            if (err != 0) throw new SocketException(err);
            if (write.Count == 0) throw new SocketException((int)SocketError.ConnectionRefused);
            s.Blocking = true;
            return s;
        }
        catch { s.Dispose(); throw; }
    }
}

/// <summary>Collegamento testuale a un rigctld via TCP (righe chiuse da '\n').</summary>
public sealed class TcpCatPort : ICatPort
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;

    public TcpCatPort(string host, int port, int timeoutMs = 3000)
    {
        try { _client = TcpConnector.Connect(host, port, timeoutMs); }
        catch (TimeoutException ex) { throw new TimeoutException($"rigctld non risponde su {host}:{port}", ex); }
        catch (SocketException ex)
        {
            throw new IOException($"rigctld non raggiungibile su {host}:{port} ({ex.SocketErrorCode})", ex);
        }
        _client.NoDelay = true;
        _client.ReceiveTimeout = _client.SendTimeout = timeoutMs;
        _stream = _client.GetStream();
    }

    public bool IsOpen => _client.Connected;

    public void Write(byte[] data)
    {
        try { _stream.Write(data, 0, data.Length); }
        catch (IOException) { _client.Close(); throw; }
    }

    public void DiscardInput()
    {
        var b = new byte[512];
        while (_client.Available > 0 && _stream.Read(b, 0, Math.Min(b.Length, _client.Available)) > 0) { }
    }

    public byte[] ReadUntil(byte terminator)
    {
        var buf = new List<byte>(64);
        try
        {
            while (true)
            {
                int b = _stream.ReadByte();
                if (b < 0) { _client.Close(); throw new IOException("rigctld ha chiuso il collegamento"); }
                buf.Add((byte)b);
                if (b == terminator) return buf.ToArray();
                if (buf.Count > 4096) throw new IOException("risposta di rigctld troppo lunga");
            }
        }
        catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.TimedOut })
        {
            throw new TimeoutException("rigctld non risponde", ex);
        }
    }

    public void Dispose()
    {
        _stream?.Dispose();
        _client.Dispose();
    }
}

/// <summary>Protocollo esteso di rigctld (comandi con '+'): ogni risposta finisce con "RPRT n".</summary>
public static class HamlibProtocol
{
    /// <summary>Esito e campi "Nome: valore" di una risposta estesa.</summary>
    public sealed record Reply(int Code, IReadOnlyDictionary<string, string> Fields);

    public static Reply Parse(IEnumerable<string> lines)
    {
        int code = 0;
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in lines)
        {
            string l = raw.Trim();
            if (l.StartsWith("RPRT", StringComparison.Ordinal))
            {
                int.TryParse(l.AsSpan(4).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out code);
                break;
            }
            int c = l.IndexOf(':');
            if (c > 0 && c < l.Length - 1) fields[l[..c].Trim()] = l[(c + 1)..].Trim();
        }
        return new Reply(code, fields);
    }

    /// <summary>Codici d'errore di Hamlib (RIG_E…), in italiano.</summary>
    public static string Error(int code) => -code switch
    {
        1 => "parametro non valido",
        2 => "configurazione non valida",
        4 => "funzione non implementata per questa radio",
        5 => "la radio non risponde",
        6 => "errore di comunicazione con la radio",
        7 => "errore interno di Hamlib",
        8 => "errore di protocollo",
        9 => "comando rifiutato dalla radio",
        11 => "funzione non disponibile su questa radio",
        12 => "VFO non previsto per questa radio",
        16 => "VFO non valido",
        17 => "valore fuori campo",
        20 => "radio spenta",
        _ => $"errore {code}",
    };

    public static string Mode(CatMode m) => m switch
    {
        CatMode.Lsb => "LSB",
        CatMode.Cw => "CW",
        CatMode.Fm => "FM",
        CatMode.Am => "AM",
        _ => "USB",
    };
}

/// <summary>
/// Qualunque radio supportata da Hamlib, tramite rigctld (protocollo esteso). In <see cref="HamlibVfoMode.Split"/>
/// è half duplex come l'IC-7000: RX con set_freq sul VFO corrente, TX con set_split_freq. In
/// <see cref="HamlibVfoMode.MainSub"/> è full duplex: si accende il modo satellite se la radio lo prevede,
/// il downlink va sulla banda Sub e l'uplink sulla Main, e si torna sempre sulla Sub.
/// </summary>
public sealed class HamlibDriver(HamlibVfoMode mode) : IRadioDriver
{
    private bool _split;

    public RadioModel Model => RadioModel.Hamlib;
    public HamlibVfoMode VfoMode => mode;
    public bool FullDuplex => mode == HamlibVfoMode.MainSub;

    /// <summary>Invia un comando esteso e restituisce la risposta (Code != 0 non lancia).</summary>
    public static HamlibProtocol.Reply Ask(ICatPort p, string cmd)
    {
        p.DiscardInput();
        p.Write(Encoding.ASCII.GetBytes("+" + cmd + "\n"));
        var lines = new List<string>();
        for (int i = 0; i < 32; i++)
        {
            string l = Encoding.ASCII.GetString(p.ReadUntil((byte)'\n')).TrimEnd('\r', '\n');
            lines.Add(l);
            if (l.StartsWith("RPRT", StringComparison.Ordinal)) return HamlibProtocol.Parse(lines);
        }
        throw new IOException("risposta di rigctld senza RPRT");
    }

    /// <summary>Come <see cref="Ask"/>, ma un errore diventa un'eccezione (la radio che tace: timeout).</summary>
    private static HamlibProtocol.Reply Must(ICatPort p, string cmd)
    {
        var r = Ask(p, cmd);
        if (r.Code == -5) throw new TimeoutException("Hamlib: la radio non risponde");
        if (r.Code != 0) throw new InvalidOperationException($"Hamlib, {cmd.Split(' ')[0]}: {HamlibProtocol.Error(r.Code)}");
        return r;
    }

    private static string Hz(long hz) => hz.ToString(CultureInfo.InvariantCulture);

    public void Init(ICatPort p)
    {
        _split = false;
        Must(p, "f");                                   // la radio risponde?
        if (mode == HamlibVfoMode.MainSub)
        {
            Ask(p, "U SATMODE 1");                      // non tutte le radio lo prevedono: si ignora l'esito
            var r = Ask(p, "V Sub");
            if (r.Code != 0)
                throw new InvalidOperationException("Hamlib: la radio non accetta le bande Main/Sub; scegli «Split VFO A/B» o il driver nativo");
        }
        else Ask(p, "V VFOA");                          // radio senza VFO: errore innocuo
    }

    public void SetRx(ICatPort p, long hz, CatMode? m)
    {
        if (mode == HamlibVfoMode.MainSub) Must(p, "V Sub");
        Must(p, "F " + Hz(hz));
        if (m is CatMode cm) Must(p, $"M {HamlibProtocol.Mode(cm)} 0");
    }

    public void SetTx(ICatPort p, long hz, CatMode? m)
    {
        if (mode == HamlibVfoMode.MainSub)
        {
            Must(p, "V Main");
            try
            {
                Must(p, "F " + Hz(hz));
                if (m is CatMode cm) Must(p, $"M {HamlibProtocol.Mode(cm)} 0");
            }
            finally { Ask(p, "V Sub"); }
            return;
        }
        if (!_split)
        {
            Must(p, "S 1 VFOB");
            _split = true;
        }
        Must(p, "I " + Hz(hz));
        if (m is CatMode sm) Must(p, $"X {HamlibProtocol.Mode(sm)} 0");
    }

    public long? ReadRx(ICatPort p)
    {
        var r = Must(p, "f");
        return r.Fields.TryGetValue("Frequency", out string? f) &&
               double.TryParse(f, NumberStyles.Float, CultureInfo.InvariantCulture, out double hz) ? (long)Math.Round(hz) : null;
    }

    public void SetPtt(ICatPort p, bool on) => Must(p, on ? "T 1" : "T 0");

    public bool? Transmitting(ICatPort p)
    {
        var r = Ask(p, "t");
        return r.Code == 0 && r.Fields.TryGetValue("PTT", out string? v) ? v != "0" : null;
    }
}

/// <summary>Una radio dell'elenco di Hamlib.</summary>
public sealed record HamlibRig(int Id, string Maker, string Model, string Status)
{
    public override string ToString() => $"{Maker} {Model}  ({Id})";
}

/// <summary>rigctld avviato da GroundSat: si trova l'eseguibile, si elencano le radio, si avvia e si chiude.</summary>
public sealed class Rigctld : IDisposable
{
    private readonly string _exe, _args;
    private readonly int _tcpPort;
    private Process? _proc;
    private string _lastErr = "";

    public Rigctld(string exe, int rigModel, string serialPort, int baud, int tcpPort, string? civHex = null)
    {
        _exe = exe;
        _tcpPort = tcpPort;
        var a = new StringBuilder();
        a.Append(CultureInfo.InvariantCulture, $"-m {rigModel} -t {tcpPort} -T 127.0.0.1");
        if (!string.IsNullOrWhiteSpace(serialPort)) a.Append(CultureInfo.InvariantCulture, $" -r {serialPort} -s {baud}");
        if (!string.IsNullOrWhiteSpace(civHex)) a.Append(" -c 0x").Append(civHex.Trim());
        _args = a.ToString();
    }

    public string Arguments => _args;
    public bool Running => _proc is { HasExited: false };

    /// <summary>Avvia rigctld se non gira e aspetta che apra la porta TCP.</summary>
    public void EnsureRunning(int waitMs = 6000)
    {
        if (Running) return;
        // un rigctld rimasto da una sessione precedente (es. dopo un arresto brusco) tiene porta COM e TCP:
        // invece di fallire sulla porta occupata lo si usa così com'è
        if (Listening(_tcpPort)) return;
        if (!File.Exists(_exe)) throw new InvalidOperationException($"rigctld non trovato: {_exe}");
        _proc?.Dispose();
        _lastErr = "";
        var psi = new ProcessStartInfo(_exe, _args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            WorkingDirectory = Path.GetDirectoryName(_exe) ?? "",
        };
        _proc = Process.Start(psi) ?? throw new InvalidOperationException("rigctld non si avvia");
        _proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) _lastErr = e.Data.Trim(); };
        _proc.OutputDataReceived += (_, _) => { };
        _proc.BeginErrorReadLine();
        _proc.BeginOutputReadLine();
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < waitMs)
        {
            if (_proc.HasExited)
                throw new InvalidOperationException("rigctld si è chiuso" + (_lastErr.Length > 0 ? ": " + _lastErr : $" (codice {_proc.ExitCode})"));
            if (Listening(_tcpPort)) return;
            Thread.Sleep(150);
        }
        throw new TimeoutException("rigctld non apre la porta " + _tcpPort);
    }

    private static bool Listening(int port)
    {
        try
        {
            using var c = TcpConnector.Connect("127.0.0.1", port, 300);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException) { return false; }
    }

    public void Dispose()
    {
        try { if (_proc is { HasExited: false } p) { p.Kill(); p.WaitForExit(2000); } }
        catch (InvalidOperationException) { }
        _proc?.Dispose();
        _proc = null;
    }

    /// <summary>Posti dove di solito si trova rigctld: Hamlib installato, poi le copie di WSJT-X e JTDX.</summary>
    public static IEnumerable<string> Candidates()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            @"C:\",
        }.Where(r => !string.IsNullOrEmpty(r)).Distinct();
        foreach (string root in roots)
        {
            IEnumerable<string> dirs;
            try { dirs = Directory.EnumerateDirectories(root, "hamlib*").ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (string d in dirs.OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
            {
                string exe = Path.Combine(d, "bin", "rigctld.exe");
                if (File.Exists(exe)) yield return exe;
            }
        }
        foreach (string p in new[]
                 {
                     @"C:\WSJT\wsjtx\bin\rigctld-wsjtx.exe",
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "wsjtx", "bin", "rigctld-wsjtx.exe"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "wsjtx", "bin", "rigctld-wsjtx.exe"),
                 })
            if (File.Exists(p)) yield return p;
    }

    public static string? Find() => Candidates().FirstOrDefault();

    private static readonly Regex RigLine = new(@"^\s*(\d+)\s+(\S.*?)\s{2,}(\S.*?)\s{2,}(\S+)\s+(\S+)", RegexOptions.Compiled);

    /// <summary>Righe di "rigctld -l" nell'elenco delle radio (si saltano intestazione e righe strane).</summary>
    public static List<HamlibRig> ParseList(string text)
    {
        var list = new List<HamlibRig>();
        foreach (string line in text.Split('\n'))
        {
            var m = RigLine.Match(line.TrimEnd('\r'));
            if (!m.Success || !int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out int id)) continue;
            list.Add(new HamlibRig(id, m.Groups[2].Value.Trim(), m.Groups[3].Value.Trim(), m.Groups[5].Value));
        }
        return list.GroupBy(r => r.Id).Select(g => g.First()).ToList();
    }

    private static Thread Drain(StreamReader r, Action<string> done)
    {
        var t = new Thread(() =>
        {
            try { done(r.ReadToEnd()); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        }) { IsBackground = true };
        t.Start();
        return t;
    }

    /// <summary>Elenco delle radio di questo Hamlib (vuoto se non si riesce a leggerlo).</summary>
    public static List<HamlibRig> ListRigs(string exe)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, "-l")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (p is null) return [];
            // lettura in thread propri: con ReadToEndAsync e il pool occupato nessuno svuota l'uscita e rigctld si blocca
            string text = "";
            var tOut = Drain(p.StandardOutput, t => text = t);
            var tErr = Drain(p.StandardError, _ => { });
            if (!p.WaitForExit(8000)) { p.Kill(); return []; }
            if (!tOut.Join(2000) || !tErr.Join(2000)) return [];
            return ParseList(text);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return [];
        }
    }
}
