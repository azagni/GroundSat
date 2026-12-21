// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO.Ports;

namespace GroundSat.Core.Cat;

/// <summary>Comando di trasmissione della radio.</summary>
public interface IPtt : IDisposable
{
    void Set(bool on);
    /// <summary>La radio è in trasmissione (per quanto se ne sa).</summary>
    bool IsOn { get; }
}

/// <summary>Nessun comando: VOX della radio, o sorgente simulata.</summary>
public sealed class NoPtt : IPtt
{
    public bool IsOn { get; private set; }
    public void Set(bool on) => IsOn = on;
    public void Dispose() { }
}

/// <summary>PTT dal collegamento CAT già aperto; <see cref="CatService"/> lo rilascia comunque dopo 10 s.</summary>
public sealed class CatPtt(CatService cat) : IPtt
{
    public bool IsOn => cat.PttOn;
    public void Set(bool on)
    {
        if (on && !cat.Connected) throw new IOException("radio non collegata");
        cat.SetPtt(on);
    }
    public void Dispose() => cat.SetPtt(false);
}

/// <summary>PTT sulla linea RTS o DTR di una porta seriale; all'apertura le due linee sono basse.</summary>
public sealed class SerialPtt : IPtt
{
    private readonly SerialPort _port;
    private readonly bool _dtr;

    public SerialPtt(string port, bool dtr)
    {
        _dtr = dtr;
        _port = new SerialPort(port, 9600) { Handshake = Handshake.None, DtrEnable = false, RtsEnable = false };
        _port.Open();
    }

    public bool IsOn { get; private set; }

    public void Set(bool on)
    {
        if (!on && !_port.IsOpen) { IsOn = false; return; }              // porta sparita: le linee sono già cadute
        if (_dtr) _port.DtrEnable = on; else _port.RtsEnable = on;
        IsOn = on;
    }

    public void Dispose()
    {
        try { Set(false); } catch (Exception) { }
        _port.Dispose();
    }
}
