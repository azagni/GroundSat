// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text;

namespace GroundSat.Core.Decoders;

/// <summary>
/// Trame AX.25: FCS (CRC-16 CCITT riflesso, come X.25/HDLC), lettura degli indirizzi e testo nel formato
/// TNC2 (<c>SORGENTE&gt;DESTINAZIONE,DIGI*:informazioni</c>), costruzione di una trama UI (per le prove).
/// </summary>
public static class Ax25
{
    /// <summary>Lunghezza minima di una trama con la FCS: due indirizzi (14), controllo (1), FCS (2).</summary>
    public const int MinFrame = 17;
    /// <summary>Lunghezza massima accettata (256 byte d'informazioni più intestazione con 8 digipeater).</summary>
    public const int MaxFrame = 340;

    /// <summary>FCS di AX.25/HDLC: polinomio x¹⁶+x¹²+x⁵+1 riflesso (0x8408), inizio 0xFFFF, complemento finale.</summary>
    public static ushort Fcs(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x8408 : crc >> 1;
        }
        return (ushort)(~crc & 0xFFFF);
    }

    /// <summary>Vero se gli ultimi due byte (basso, poi alto) sono la FCS dei precedenti.</summary>
    public static bool CheckFcs(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 3) return false;
        ushort fcs = Fcs(frame[..^2]);
        return frame[^2] == (fcs & 0xFF) && frame[^1] == fcs >> 8;
    }

    /// <summary>
    /// Trama (con la FCS in coda) in formato TNC2; trame non leggibili come AX.25: esadecimale.
    /// Le trame UI con PID 0xF0 (APRS, testo) restano come sono; le altre hanno davanti all'informazione il
    /// controllo scomposto e il protocollo, per esempio <c>&lt;I S4 R4 FlexNet&gt;</c> o <c>&lt;RR R6 P&gt;</c>.
    /// L'informazione è testo se quasi tutta stampabile, altrimenti esadecimale.
    /// </summary>
    public static string ToText(ReadOnlySpan<byte> frame)
    {
        var body = frame.Length >= 2 ? frame[..^2] : frame;
        if (!TryParse(body, out var src, out var dst, out var path, out int ctrl, out int pid, out int infoAt))
            return Hex(body);
        var sb = new StringBuilder();
        sb.Append(src).Append('>').Append(dst);
        foreach (var d in path) sb.Append(',').Append(d);
        sb.Append(':');
        var info = body[infoAt..];
        if ((ctrl & 0xEF) == 0x03 && pid == 0xF0)                    // trama UI senza livello 3: APRS, testo
        {
            AppendInfo(sb, info);
            return sb.ToString();
        }
        // comando o risposta (AX.25 v2): bit C della destinazione e della sorgente
        bool? command = ((body[6] & 0x80) != 0, (body[13] & 0x80) != 0) switch
        {
            (true, false) => true,
            (false, true) => false,
            _ => null,
        };
        sb.Append('<').Append(ControlText(ctrl, command));
        if (pid >= 0) sb.Append(' ').Append(PidName(pid));
        sb.Append('>');
        if (info.Length > 0)
        {
            if (MostlyText(info)) AppendInfo(sb, info);
            else sb.Append(' ').Append(Hex(info));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Campo controllo (modulo 8) in breve: <c>I S4 R4</c> (trama I con N(S), N(R)), <c>RR R6</c>, <c>RNR</c>,
    /// <c>REJ</c>, <c>SREJ</c> (supervisione con N(R)), <c>SABM</c>, <c>UA</c>, <c>DISC</c>, <c>DM</c>,
    /// <c>FRMR</c>, <c>UI</c>, <c>XID</c>, <c>TEST</c> (non numerate). Il bit P/F è «P» in un comando, «F» in
    /// una risposta, «P/F» se non si sa.
    /// </summary>
    public static string ControlText(int ctrl, bool? command = null)
    {
        string t;
        if ((ctrl & 0x01) == 0)
            t = $"I S{(ctrl >> 1) & 7} R{(ctrl >> 5) & 7}";
        else if ((ctrl & 0x03) == 0x01)
            t = ((ctrl >> 2) & 3) switch { 0 => "RR", 1 => "RNR", 2 => "REJ", _ => "SREJ" } + $" R{(ctrl >> 5) & 7}";
        else
            t = (ctrl & 0xEF) switch
            {
                0x2F => "SABM",
                0x6F => "SABME",
                0x43 => "DISC",
                0x0F => "DM",
                0x63 => "UA",
                0x87 => "FRMR",
                0x03 => "UI",
                0xAF => "XID",
                0xE3 => "TEST",
                _ => $"U 0x{ctrl & 0xEF:X2}",
            };
        if ((ctrl & 0x10) != 0) t += command switch { true => " P", false => " F", _ => " P/F" };
        return t;
    }

    /// <summary>Protocollo di livello 3 indicato dal PID (AX.25 2.2), o il PID in esadecimale.</summary>
    public static string PidName(int pid) => pid switch
    {
        0xF0 => "testo",
        0xCF => "NET/ROM",
        0xCE => "FlexNet",
        0xCC => "IP",
        0xCD => "ARP",
        0xCB => "AppleTalk ARP",
        0xCA => "AppleTalk",
        0xC4 => "Link Quality",
        0xC3 => "TEXNET",
        0x08 => "segmento",
        0x01 => "X.25 PLP",
        0x06 => "TCP/IP compresso",
        0x07 => "TCP/IP",
        0xFF => "escape",
        _ => $"PID 0x{pid:X2}",
    };

    /// <summary>Almeno tre quarti dei byte sono caratteri stampabili, CR, LF o tabulazioni.</summary>
    private static bool MostlyText(ReadOnlySpan<byte> info)
    {
        int ok = 0;
        foreach (byte b in info)
            if (b is (>= 0x20 and < 0x7F) or 0x0D or 0x0A or 0x09) ok++;
        return ok * 4 >= info.Length * 3;
    }

    /// <summary>Legge gli indirizzi: destinazione, sorgente, digipeater (con * se già ripetuto).</summary>
    public static bool TryParse(ReadOnlySpan<byte> body, out string src, out string dst, out List<string> path,
                                out int control, out int pid, out int infoAt)
    {
        src = dst = "";
        path = [];
        control = pid = -1;
        infoAt = 0;
        int n = 0, p = 0;
        var addrs = new List<string>();
        while (true)
        {
            if (p + 7 > body.Length || n >= 10) return false;
            var a = body.Slice(p, 7);
            var call = new StringBuilder(6);
            for (int i = 0; i < 6; i++)
            {
                if ((a[i] & 1) != 0) return false;                    // il bit 0 dei caratteri è sempre 0
                char c = (char)(a[i] >> 1);
                if (c == ' ') continue;
                if (c is < '0' or > 'Z' || (c > '9' && c < 'A')) return false;
                call.Append(c);
            }
            if (call.Length == 0) return false;
            int ssid = (a[6] >> 1) & 0x0F;
            string s = ssid == 0 ? call.ToString() : $"{call}-{ssid}";
            if (n >= 2 && (a[6] & 0x80) != 0) s += "*";               // H: già ripetuto dal digipeater
            addrs.Add(s);
            p += 7;
            n++;
            if ((a[6] & 1) != 0) break;                               // ultimo indirizzo
        }
        if (n < 2 || p >= body.Length) return false;
        dst = addrs[0];
        src = addrs[1];
        path = addrs.Skip(2).ToList();
        control = body[p++];
        bool hasPid = (control & 0x01) == 0 || (control & 0xEF) == 0x03;   // trame I e UI hanno il PID
        if (hasPid)
        {
            if (p >= body.Length) return false;
            pid = body[p++];
        }
        infoAt = p;
        return true;
    }

    /// <summary>
    /// Trama grezza (modo KISS), senza la FCS e senza interpretarla: testo se è quasi tutta stampabile, altrimenti i byte in
    /// esadecimale e, dopo una barra, gli stessi come caratteri.
    /// </summary>
    public static string RawText(ReadOnlySpan<byte> frame)
    {
        var body = frame.Length >= 2 ? frame[..^2] : frame;
        var sb = new StringBuilder();
        if (MostlyText(body))
        {
            AppendInfo(sb, body);
            return sb.ToString();
        }
        sb.Append(Hex(body)).Append(" │ ");
        foreach (byte b in body) sb.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
        return sb.ToString();
    }

    private static void AppendInfo(StringBuilder sb, ReadOnlySpan<byte> info)
    {
        foreach (byte b in info)
        {
            if (b is >= 0x20 and < 0x7F) sb.Append((char)b);
            else if (b is 0x0D or 0x0A) sb.Append('⏎');
            else sb.Append($"<{b:X2}>");
        }
    }

    public static string Hex(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder(data.Length * 3);
        foreach (byte b in data) sb.Append(b.ToString("X2")).Append(' ');
        return sb.ToString().TrimEnd();
    }

    /// <summary>Trama UI con la FCS (per le prove e la simulazione).</summary>
    public static byte[] BuildUi(string src, string dst, IEnumerable<string> path, string info, byte pid = 0xF0)
    {
        var list = new List<string> { dst, src };
        list.AddRange(path);
        var bytes = new List<byte>();
        for (int k = 0; k < list.Count; k++)
            bytes.AddRange(Address(list[k], last: k == list.Count - 1));
        bytes.Add(0x03);
        bytes.Add(pid);
        bytes.AddRange(Encoding.ASCII.GetBytes(info));
        ushort fcs = Fcs(bytes.ToArray());
        bytes.Add((byte)(fcs & 0xFF));
        bytes.Add((byte)(fcs >> 8));
        return bytes.ToArray();
    }

    private static byte[] Address(string addr, bool last)
    {
        bool rep = addr.EndsWith('*');
        addr = addr.TrimEnd('*');
        int ssid = 0;
        int dash = addr.IndexOf('-');
        if (dash > 0)
        {
            ssid = int.Parse(addr[(dash + 1)..]);
            addr = addr[..dash];
        }
        var a = new byte[7];
        string call = addr.ToUpperInvariant().PadRight(6)[..6];
        for (int i = 0; i < 6; i++) a[i] = (byte)(call[i] << 1);
        a[6] = (byte)(0x60 | (ssid << 1) | (last ? 1 : 0) | (rep ? 0x80 : 0));
        return a;
    }
}

/// <summary>
/// Ricevitore HDLC: dai bit già decodificati NRZI ricava le trame fra due flag (01111110), togliendo gli
/// zeri di riempimento (dopo cinque 1). Sette 1 di seguito annullano la trama in corso.
/// </summary>
public sealed class HdlcDeframer
{
    private readonly List<byte> _bytes = new(Ax25.MaxFrame + 8);
    private readonly int _min, _max;
    private int _ones;
    private int _cur, _nbits;
    private bool _inFrame;
    // gli 1 si scrivono subito: se arriva un flag, i suoi primi 7 bit (0 + sei 1) vanno tolti
    private int _pendingOnes;

    /// <summary>Trama completa (con la FCS), già verificata o no: <c>ok</c> dice se la FCS torna.</summary>
    public event Action<byte[], bool>? Frame;

    /// <param name="raw">Trame di qualunque contenuto: da 4 a 2048 byte di dati, oltre alla FCS.</param>
    public HdlcDeframer(bool raw = false) => (_min, _max) = raw ? (6, 2050) : (Ax25.MinFrame, Ax25.MaxFrame);

    public void Bit(int bit)
    {
        if (bit != 0)
        {
            _ones++;
            if (_ones >= 7) { Abort(); return; }
            _pendingOnes++;
            return;
        }
        // bit 0
        if (_ones == 6)
        {
            // flag: chiude la trama in corso (i sei 1 in sospeso e lo 0 iniziale del flag non sono dati)
            Close();
            _inFrame = true;
            ResetFrame();
            _ones = 0;
            _pendingOnes = 0;
            return;
        }
        if (_ones == 5)
        {
            // zero di riempimento: i cinque 1 sono dati, lo zero no
            Flush1s();
            _ones = 0;
            return;
        }
        Flush1s();
        Push(0);
        _ones = 0;
    }

    private void Flush1s()
    {
        for (; _pendingOnes > 0; _pendingOnes--) Push(1);
    }

    private void Push(int b)
    {
        if (!_inFrame) return;
        _cur |= b << _nbits;                       // LSB per primo
        if (++_nbits == 8)
        {
            if (_bytes.Count >= _max) { Abort(); return; }
            _bytes.Add((byte)_cur);
            _cur = 0;
            _nbits = 0;
        }
    }

    private void Close()
    {
        // lo 0 iniziale del flag è già stato scritto come dato: si toglie l'ultimo bit
        if (!_inFrame) return;
        int bits = _bytes.Count * 8 + _nbits - 1;
        if (bits < _min * 8 || bits % 8 != 0) return;
        var frame = _bytes.Take(bits / 8).ToArray();
        Frame?.Invoke(frame, Ax25.CheckFcs(frame));
    }

    private void ResetFrame()
    {
        _bytes.Clear();
        _cur = 0;
        _nbits = 0;
    }

    private void Abort()
    {
        _inFrame = false;
        ResetFrame();
        _pendingOnes = 0;
    }
}

/// <summary>Trasmettitore HDLC/NRZI per le prove: flag, riempimento, codifica NRZI (0 = cambio di tono).</summary>
public static class HdlcEncoder
{
    /// <summary>Livelli di tono (true = mark) per una trama, con <paramref name="flagsBefore"/> flag in testa.</summary>
    public static List<bool> Tones(byte[] frame, int flagsBefore = 32, int flagsAfter = 4, bool startTone = true)
    {
        var bits = new List<int>();
        void Flag() { for (int i = 0; i < 8; i++) bits.Add((0x7E >> i) & 1); }
        for (int k = 0; k < flagsBefore; k++) Flag();
        int ones = 0;
        foreach (byte b in frame)
            for (int i = 0; i < 8; i++)
            {
                int bit = (b >> i) & 1;
                bits.Add(bit);
                if (bit == 1 && ++ones == 5) { bits.Add(0); ones = 0; }
                else if (bit == 0) ones = 0;
            }
        for (int k = 0; k < flagsAfter; k++) Flag();
        var tones = new List<bool>(bits.Count);
        bool t = startTone;
        foreach (int bit in bits)
        {
            if (bit == 0) t = !t;
            tones.Add(t);
        }
        return tones;
    }
}
