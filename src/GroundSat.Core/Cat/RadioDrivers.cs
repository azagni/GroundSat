// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO.Ports;
using System.Text;

namespace GroundSat.Core.Cat;

/// <summary>Collegamento a byte con la radio (porta seriale, o finto nei test).</summary>
public interface ICatPort : IDisposable
{
    bool IsOpen { get; }
    void Write(byte[] data);
    /// <summary>Legge fino al terminatore compreso; <see cref="TimeoutException"/> se la radio tace.</summary>
    byte[] ReadUntil(byte terminator);
    void DiscardInput();
}

public sealed class SerialCatPort : ICatPort
{
    private readonly SerialPort _port;

    /// <param name="portName">Porta COM.</param>
    /// <param name="baud">Velocità.</param>
    /// <param name="rts">RTS alto: il TS-2000 usa RTS/CTS e senza RTS non risponde; sulle interfacce Icom resta basso.</param>
    public SerialCatPort(string portName, int baud, bool rts = false)
    {
        _port = new SerialPort(portName, baud, Parity.None, 8, StopBits.One)
        {
            ReadTimeout = 400,
            WriteTimeout = 700,
            Handshake = Handshake.None,
            DtrEnable = false,   // DTR/RTS alti su molte interfacce CI-V/USB mandano la radio in TX o in CW
            RtsEnable = rts,
        };
        _port.Open();
    }

    public bool IsOpen => _port.IsOpen;
    public void Write(byte[] data) => _port.Write(data, 0, data.Length);
    public void DiscardInput() => _port.DiscardInBuffer();

    public byte[] ReadUntil(byte terminator)
    {
        var buf = new List<byte>(32);
        while (true)
        {
            int b = _port.ReadByte();
            if (b < 0) throw new IOException("porta chiusa");
            buf.Add((byte)b);
            if (b == terminator) return buf.ToArray();
            if (buf.Count > 256) throw new IOException("risposta troppo lunga");
        }
    }

    public void Dispose() { if (_port.IsOpen) _port.Close(); _port.Dispose(); }
}

/// <summary>Comandi CAT di una radio; tutte le chiamate avvengono nel thread del <see cref="CatService"/>.</summary>
public interface IRadioDriver
{
    RadioModel Model { get; }
    /// <summary>Prepara la radio (modo satellite su TS-2000 e IC-9700).</summary>
    void Init(ICatPort p);
    void SetRx(ICatPort p, long hz, CatMode? mode);
    void SetTx(ICatPort p, long hz, CatMode? mode);
    /// <summary>Frequenza di ricezione letta dalla radio (per seguire la manopola).</summary>
    long? ReadRx(ICatPort p);
    /// <summary>True se la radio trasmette; null se non si sa.</summary>
    bool? Transmitting(ICatPort p);
    /// <summary>Passa in trasmissione o torna in ricezione.</summary>
    void SetPtt(ICatPort p, bool on);
    /// <summary>Uplink e downlink contemporanei (altrimenti il TX si scrive di rado e mai in trasmissione).</summary>
    bool FullDuplex => Radios.FullDuplex(Model);
}

public static class RadioDrivers
{
    public static IRadioDriver Create(RadioModel m, byte? civAddress = null) => m switch
    {
        RadioModel.Ts2000 => new Ts2000Driver(),
        RadioModel.Ic9700 => new Ic9700Driver(civAddress ?? Radios.DefaultCivAddress(m)),
        RadioModel.Hamlib => new HamlibDriver(HamlibVfoMode.Split),
        _ => new Ic7000Driver(civAddress ?? Radios.DefaultCivAddress(m)),
    };
}

/// <summary>Base CI-V: ignora l'eco dei propri comandi (bus a un filo) e le trasmissioni "transceive".</summary>
public abstract class IcomDriver : IRadioDriver
{
    protected readonly byte Addr;
    protected IcomDriver(byte addr) { Addr = addr; }
    public abstract RadioModel Model { get; }
    public abstract void Init(ICatPort p);
    public abstract void SetRx(ICatPort p, long hz, CatMode? mode);
    public abstract void SetTx(ICatPort p, long hz, CatMode? mode);
    public abstract long? ReadRx(ICatPort p);
    public virtual bool? Transmitting(ICatPort p) => null;
    /// <summary>1C 00 01 trasmette, 1C 00 00 riceve.</summary>
    public void SetPtt(ICatPort p, bool on)
    {
        if (!CmdOk(p, 0x1C, 0x00, on ? (byte)1 : (byte)0)) throw new InvalidOperationException("la radio rifiuta il comando PTT");
    }

    /// <summary>Invia un comando e restituisce il corpo della risposta (da <c>cmd</c> in poi, oppure FB/FA).</summary>
    protected byte[] Cmd(ICatPort p, params byte[] body)
    {
        p.DiscardInput();
        p.Write(IcomCiv.Frame(Addr, body));
        for (int i = 0; i < 8; i++)
        {
            byte[] f = p.ReadUntil(IcomCiv.End);
            int s = Array.IndexOf(f, IcomCiv.Preamble);
            if (s < 0 || f.Length - s < 6 || f[s + 1] != IcomCiv.Preamble) continue;
            byte to = f[s + 2], from = f[s + 3];
            if (from == IcomCiv.Controller || to != IcomCiv.Controller || from != Addr) continue; // eco o broadcast
            return f[(s + 4)..^1];
        }
        throw new TimeoutException("nessuna risposta CI-V");
    }

    protected bool CmdOk(ICatPort p, params byte[] body)
    {
        var r = Cmd(p, body);
        return r.Length == 1 && r[0] == IcomCiv.Ok;
    }

    protected void SetFreq(ICatPort p, long hz)
    {
        var body = new byte[6];
        body[0] = 0x05;
        IcomCiv.Bcd(hz).CopyTo(body, 1);
        if (!CmdOk(p, body)) throw new InvalidOperationException($"la radio rifiuta {hz / 1e6:0.000000} MHz");
    }

    protected void SetMode(ICatPort p, CatMode m) => CmdOk(p, 0x06, IcomCiv.Mode(m));

    protected long? ReadFreq(ICatPort p)
    {
        var r = Cmd(p, 0x03);
        return r.Length >= 6 && r[0] == 0x03 ? IcomCiv.FromBcd(r.AsSpan(1, 5)) : null;
    }
}

/// <summary>
/// IC-7000: un solo ricevitore, quindi half duplex. RX su VFO A, TX su VFO B in split
/// (07 00/01 scelgono il VFO, 0F 01 accende lo split). Il VFO B si aggiorna solo in ricezione.
/// </summary>
public sealed class Ic7000Driver(byte addr) : IcomDriver(addr)
{
    private bool _split;
    public override RadioModel Model => RadioModel.Ic7000;

    public override void Init(ICatPort p)
    {
        _split = false;
        CmdOk(p, 0x07, 0x00);  // VFO A
    }

    public override void SetRx(ICatPort p, long hz, CatMode? mode)
    {
        SetFreq(p, hz);        // il VFO selezionato resta sempre A
        if (mode is CatMode m) SetMode(p, m);
    }

    public override void SetTx(ICatPort p, long hz, CatMode? mode)
    {
        CmdOk(p, 0x07, 0x01);  // VFO B
        try
        {
            SetFreq(p, hz);
            if (mode is CatMode m) SetMode(p, m);
        }
        finally { CmdOk(p, 0x07, 0x00); }
        if (!_split) _split = CmdOk(p, 0x0F, 0x01);
    }

    public override long? ReadRx(ICatPort p) => ReadFreq(p);

    /// <summary>1C 00: stato TX; se la radio risponde NG lo stato è ignoto.</summary>
    public override bool? Transmitting(ICatPort p)
    {
        var r = Cmd(p, 0x1C, 0x00);
        return r.Length >= 3 && r[0] == 0x1C ? r[2] != 0 : null;
    }
}

/// <summary>
/// IC-9700 in modo satellite (16 5A 01): banda MAIN = uplink (TX), banda SUB = downlink (RX);
/// 07 D0 / 07 D1 scelgono la banda a cui va il comando 05. Si finisce sempre sulla SUB, così la
/// manopola sintonizza il downlink.
/// </summary>
public sealed class Ic9700Driver(byte addr) : IcomDriver(addr)
{
    public override RadioModel Model => RadioModel.Ic9700;

    public override void Init(ICatPort p)
    {
        if (!CmdOk(p, 0x16, 0x5A, 0x01)) throw new InvalidOperationException("la radio non entra in modo satellite");
        CmdOk(p, 0x07, 0xD1);
    }

    public override void SetRx(ICatPort p, long hz, CatMode? mode)
    {
        CmdOk(p, 0x07, 0xD1);
        SetFreq(p, hz);
        if (mode is CatMode m) SetMode(p, m);
    }

    public override void SetTx(ICatPort p, long hz, CatMode? mode)
    {
        CmdOk(p, 0x07, 0xD0);
        try
        {
            SetFreq(p, hz);
            if (mode is CatMode m) SetMode(p, m);
        }
        finally { CmdOk(p, 0x07, 0xD1); }
    }

    public override long? ReadRx(ICatPort p)
    {
        CmdOk(p, 0x07, 0xD1);
        return ReadFreq(p);
    }
}

/// <summary>
/// TS-2000 in modo satellite: dal manuale (comando SA) "FA" è il downlink e "FB" l'uplink.
/// GroundSat spegne il TRACE della radio, perché il legame fra le due frequenze lo calcola lui.
/// I modi si impostano con MD sulla banda di controllo, quindi qui non si toccano: restano quelli
/// della memoria satellite in uso.
/// </summary>
public sealed class Ts2000Driver : IRadioDriver
{
    public RadioModel Model => RadioModel.Ts2000;

    private static string Ask(ICatPort p, string cmd)
    {
        p.DiscardInput();
        p.Write(KenwoodCat.Bytes(cmd));
        string r = Encoding.ASCII.GetString(p.ReadUntil((byte)';'));
        if (r.StartsWith('?')) throw new InvalidOperationException($"la radio rifiuta {cmd}");
        return r;
    }

    private static void Send(ICatPort p, string cmd) => p.Write(KenwoodCat.Bytes(cmd));

    public void Init(ICatPort p)
    {
        string sa = Ask(p, "SA;");
        if (KenwoodCat.SatelliteOnCommand(sa) is string on)
        {
            Send(p, on);
            Thread.Sleep(150);
        }
    }

    public void SetRx(ICatPort p, long hz, CatMode? mode) => Send(p, KenwoodCat.Freq("FA", hz));
    public void SetTx(ICatPort p, long hz, CatMode? mode) => Send(p, KenwoodCat.Freq("FB", hz));
    public long? ReadRx(ICatPort p) => KenwoodCat.ParseFreq(Ask(p, "FA;"), "FA");
    public bool? Transmitting(ICatPort p) => null;
    public void SetPtt(ICatPort p, bool on) => Send(p, on ? "TX;" : "RX;");
}
