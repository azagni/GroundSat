// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Numerics;

namespace GroundSat.Core.Decoders;

/// <summary>
/// Messaggi da 77 bit di FT4 e FT8 (protocollo pubblicato in QEX, luglio/agosto 2020): nominativi standard con
/// locatore o rapporto, /P e /R, nominativi speciali, testo libero, telemetria, contest RTTY.
/// I nominativi trasmessi solo come hash si mostrano fra ‹ › se sono già stati ricevuti per esteso, altrimenti ‹...›.
/// Un'istanza ricorda i nominativi sentiti; non è adatta a più thread insieme.
/// </summary>
public sealed class FtxMessage
{
    private const uint Tokens = 2063592, Max22 = 4194304, MaxGrid = 32400;
    private const string Alnum = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string A1 = " " + Alnum, A4 = " ABCDEFGHIJKLMNOPQRSTUVWXYZ", A38 = A1 + "/", A42 = A1 + "+-./?";

    private readonly Dictionary<uint, string> _h22 = [], _h12 = [];

    // ---- bit

    private static ulong Take(ReadOnlySpan<byte> bits, ref int pos, int n)
    {
        ulong v = 0;
        for (int i = 0; i < n; i++) v = v << 1 | bits[pos++];
        return v;
    }

    private static void Put(byte[] bits, ref int pos, ulong v, int n)
    {
        for (int i = n - 1; i >= 0; i--) bits[pos++] = (byte)(v >> i & 1);
    }

    /// <summary>77 bit (uno per byte) impacchettati in 10 byte, il primo bit in testa.</summary>
    public static byte[] Pack(ReadOnlySpan<byte> bits)
    {
        var b = new byte[(bits.Length + 7) / 8];
        for (int i = 0; i < bits.Length; i++) b[i / 8] |= (byte)(bits[i] << (7 - i % 8));
        return b;
    }

    // ---- hash dei nominativi

    private static uint Hash22(string call)
    {
        ulong n = 0;
        foreach (char c in call.PadRight(11)[..11]) n = 38 * n + (ulong)Math.Max(0, A38.IndexOf(c));
        return (uint)(unchecked(47055833459UL * n) >> 42);
    }

    /// <summary>Ricorda un nominativo (il proprio, o uno ricevuto) per riconoscerne l'hash.</summary>
    public void Remember(string call)
    {
        call = call.Trim().ToUpperInvariant();
        if (call.Length < 3 || call.Any(c => !A38.Contains(c))) return;
        uint h = Hash22(call);
        _h22[h] = call;
        _h12[h >> 10] = call;
    }

    private static string Known(Dictionary<uint, string> t, uint h) => t.TryGetValue(h, out var c) ? $"<{c}>" : "<...>";

    // ---- nominativo in 28 bit

    private string? Call28(uint n)
    {
        if (n == 0) return "DE";
        if (n == 1) return "QRZ";
        if (n == 2) return "CQ";
        if (n < 1003) return $"CQ {n - 3:000}";
        if (n < 532444)
        {
            uint v = n - 1003;
            var s = new char[4];
            for (int i = 3; i >= 0; i--) { s[i] = A4[(int)(v % 27)]; v /= 27; }
            string t = new string(s).Trim();
            return t.Length == 0 || t.Contains(' ') ? null : "CQ " + t;
        }
        if (n < Tokens) return null;
        n -= Tokens;
        if (n < Max22) return Known(_h22, n);
        n -= Max22;
        if (n >= 37u * 36 * 10 * 27 * 27 * 27) return null;
        var c = new char[6];
        for (int i = 5; i >= 3; i--) { c[i] = A4[(int)(n % 27)]; n /= 27; }
        c[2] = (char)('0' + n % 10); n /= 10;
        c[1] = Alnum[(int)(n % 36)]; n /= 36;
        c[0] = A1[(int)n];
        string call = new string(c).Trim();
        if (call.Contains(' ') || call.Length < 3) return null;
        if (call.StartsWith("3D0") && call.Length > 3) call = "3DA0" + call[3..];
        else if (call[0] == 'Q' && call.Length > 1 && char.IsLetter(call[1])) call = "3X" + call[1..];
        return call;
    }

    private static uint? Std28(string call)
    {
        if (call.StartsWith("3DA0") && call.Length > 4) call = "3D0" + call[4..];
        else if (call.StartsWith("3X") && call.Length > 2 && char.IsLetter(call[2])) call = "Q" + call[2..];
        // la cifra d'area va al terzo posto: "I2KBD" → " I2KBD"
        string c = call.Length >= 3 && char.IsDigit(call[2]) ? call : call.Length >= 2 && char.IsDigit(call[1]) ? " " + call : "";
        if (c.Length is < 3 or > 6) return null;
        c = c.PadRight(6);
        int i0 = A1.IndexOf(c[0]), i1 = Alnum.IndexOf(c[1]), i2 = c[2] - '0';
        int i3 = A4.IndexOf(c[3]), i4 = A4.IndexOf(c[4]), i5 = A4.IndexOf(c[5]);
        if (i0 < 0 || i1 < 0 || i3 < 0 || i4 < 0 || i5 < 0) return null;
        return Tokens + Max22 + (uint)(((((i0 * 36 + i1) * 10 + i2) * 27 + i3) * 27 + i4) * 27 + i5);
    }

    /// <summary>Nominativo che entra nei 28 bit dei messaggi standard (senza prefissi o suffissi con la barra).</summary>
    public static bool IsStandardCall(string call) => Std28(call) is not null;

    private static uint? Pack28(string s)
    {
        if (s == "DE") return 0;
        if (s == "QRZ") return 1;
        if (s == "CQ") return 2;
        if (s.StartsWith("CQ "))
        {
            string t = s[3..];
            if (t.Length == 3 && t.All(char.IsAsciiDigit)) return 3 + uint.Parse(t, CultureInfo.InvariantCulture);
            if (t.Length is 0 or > 4 || !t.All(char.IsAsciiLetterUpper)) return null;
            uint v = 0;
            foreach (char c in t.PadLeft(4)) v = 27 * v + (uint)A4.IndexOf(c);
            return 1003 + v;
        }
        if (s.StartsWith('<') && s.EndsWith('>')) return Tokens + Hash22(s[1..^1]);
        return Std28(s);
    }

    // ---- 77 bit → testo

    /// <summary>Testo del messaggio; null se i bit non corrispondono a nessun messaggio valido.</summary>
    public string? Unpack(ReadOnlySpan<byte> bits)
    {
        int p = 74;
        int i3 = (int)Take(bits, ref p, 3);
        p = 71;
        int n3 = (int)Take(bits, ref p, 3);
        p = 0;
        switch (i3)
        {
            case 0 when n3 == 0:
            {
                UInt128 v = 0;
                for (int i = 0; i < 71; i++) v = v << 1 | bits[i];
                var s = new char[13];
                for (int i = 12; i >= 0; i--) { s[i] = A42[(int)(v % 42)]; v /= 42; }
                string t = new string(s).Trim();
                return v != 0 || t.Length == 0 ? null : t;
            }
            case 0 when n3 == 5:
            {
                UInt128 v = 0;
                for (int i = 0; i < 71; i++) v = v << 1 | bits[i];
                string t = v.ToString("X", CultureInfo.InvariantCulture).TrimStart('0');
                return t.Length == 0 ? null : t;
            }
            case 1 or 2:
            {
                uint n1 = (uint)Take(bits, ref p, 28);
                bool s1 = Take(bits, ref p, 1) == 1;
                uint n2 = (uint)Take(bits, ref p, 28);
                bool s2 = Take(bits, ref p, 1) == 1, r = Take(bits, ref p, 1) == 1;
                uint g = (uint)Take(bits, ref p, 15);
                if (Call28(n1) is not { } c1 || Call28(n2) is not { } c2 || n2 < Tokens) return null;
                string suf = i3 == 1 ? "/R" : "/P";
                bool std1 = n1 >= Tokens + Max22, std2 = n2 >= Tokens + Max22;
                if (std1 && s1) c1 += suf;
                if (std2 && s2) c2 += suf;
                string tail;
                if (g < MaxGrid)
                    tail = (r ? "R " : "") + (char)('A' + g / 1800) + (char)('A' + g / 100 % 18) + (char)('0' + g / 10 % 10) + (char)('0' + g % 10);
                else
                {
                    int k = (int)(g - MaxGrid);
                    if (k == 0) return null;
                    if (k <= 4 && r) return null;
                    int db = k - 35;
                    if (db > 50) db -= 101;
                    tail = k switch { 1 => "", 2 => "RRR", 3 => "RR73", 4 => "73",
                                      _ => (r ? "R" : "") + (db < 0 ? "-" : "+") + Math.Abs(db).ToString("00", CultureInfo.InvariantCulture) };
                    if (k > 4 && db is < -50 or > 50) return null;
                }
                if (c1.StartsWith("CQ") && r) return null;
                if (std1) Remember(c1);
                if (std2) Remember(c2);
                return $"{c1} {c2} {tail}".TrimEnd();
            }
            case 3:
            {
                bool tu = Take(bits, ref p, 1) == 1;
                uint n1 = (uint)Take(bits, ref p, 28), n2 = (uint)Take(bits, ref p, 28);
                bool r = Take(bits, ref p, 1) == 1;
                int rst = (int)Take(bits, ref p, 3), s = (int)Take(bits, ref p, 13);
                if (Call28(n1) is not { } c1 || Call28(n2) is not { } c2) return null;
                string ex = s is > 0 and < 8000 ? s.ToString("0000", CultureInfo.InvariantCulture)
                          : s > 8000 && s - 8001 < States.Length ? States[s - 8001] : "";
                if (ex.Length == 0) return null;
                return $"{(tu ? "TU; " : "")}{c1} {c2} {(r ? "R " : "")}5{rst + 2}9 {ex}";
            }
            case 4:
            {
                uint h = (uint)Take(bits, ref p, 12);
                ulong n = Take(bits, ref p, 58);
                bool flip = Take(bits, ref p, 1) == 1;
                int r = (int)Take(bits, ref p, 2);
                bool cq = Take(bits, ref p, 1) == 1;
                var s = new char[11];
                for (int i = 10; i >= 0; i--) { s[i] = A38[(int)(n % 38)]; n /= 38; }
                string call = new string(s).Trim();
                if (n != 0 || call.Length < 3 || call.Contains(' ')) return null;
                Remember(call);
                if (cq) return "CQ " + call;
                string other = Known(_h12, h), tail = r switch { 1 => " RRR", 2 => " RR73", 3 => " 73", _ => "" };
                return (flip ? $"{call} {other}" : $"{other} {call}") + tail;
            }
            // Field Day, DXpedition, contest VHF con hash: il CRC è giusto ma il contenuto non si interpreta
            case 0 when n3 is 1 or 3 or 4: return $"[FT4 tipo 0.{n3}]";
            case 5: return "[FT4 tipo 5]";
            default: return null;
        }
    }

    private static readonly string[] States =
    [
        "AL", "AK", "AZ", "AR", "CA", "CO", "CT", "DE", "FL", "GA", "HI", "ID", "IL", "IN", "IA", "KS", "KY", "LA", "ME", "MD",
        "MA", "MI", "MN", "MS", "MO", "MT", "NE", "NV", "NH", "NJ", "NM", "NY", "NC", "ND", "OH", "OK", "OR", "PA", "RI", "SC",
        "SD", "TN", "TX", "UT", "VT", "VA", "WA", "WV", "WI", "WY",
    ];

    // ---- testo → 77 bit (prove e sorgente simulata)

    /// <summary>
    /// Codifica un messaggio: standard («CQ I2KBD JN45», «IZ2AMW I2KBD R-07», anche /P e un nominativo fra &lt; &gt;)
    /// oppure, se non è standard, testo libero di 13 caratteri. Null se non si può codificare.
    /// </summary>
    public static byte[]? Encode(string text)
    {
        text = text.Trim().ToUpperInvariant();
        var b = new byte[77];
        int p = 0;
        var w = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (w.Count >= 3 && w[0] == "CQ" && (w[1].Length == 3 && w[1].All(char.IsAsciiDigit)
                                             || w[1].Length <= 4 && w[1].All(char.IsAsciiLetterUpper)))
        {
            w[0] = "CQ " + w[1];
            w.RemoveAt(1);
        }
        if (w.Count is >= 2 and <= 4)
        {
            bool p1 = w[0].EndsWith("/P"), p2 = w[1].EndsWith("/P"), r1 = w[0].EndsWith("/R"), r2 = w[1].EndsWith("/R");
            string a = p1 || r1 ? w[0][..^2] : w[0], c = p2 || r2 ? w[1][..^2] : w[1];
            bool r = w.Count == 4 && w[2] == "R";
            string tail = w.Count == 2 ? "" : w[^1];
            uint? g = Tail(tail, ref r);
            if ((w.Count < 4 || r) && g is { } gg && Pack28(a) is { } n1 && Pack28(c) is { } n2 && n2 >= Tokens && !((p1 || p2) && (r1 || r2)))
            {
                Put(b, ref p, n1, 28); Put(b, ref p, p1 || r1 ? 1u : 0, 1);
                Put(b, ref p, n2, 28); Put(b, ref p, p2 || r2 ? 1u : 0, 1);
                Put(b, ref p, r ? 1u : 0, 1); Put(b, ref p, gg, 15); Put(b, ref p, p1 || p2 ? 2u : 1u, 3);
                return b;
            }
        }
        if (text.Length is 0 or > 13 || text.Any(c => !A42.Contains(c))) return null;
        UInt128 v = 0;
        foreach (char c in text.PadLeft(13)) v = 42 * v + (UInt128)A42.IndexOf(c);
        for (int i = 70; i >= 0; i--) { b[i] = (byte)(v & 1); v >>= 1; }
        return b;
    }

    /// <summary>
    /// Bit noti in anticipo di un messaggio standard che comincia con <paramref name="first"/> («CQ» o un nominativo):
    /// il primo campo da 28 bit, il suo /R a zero e il tipo 1. Gli altri valgono −1. Null se non è codificabile.
    /// </summary>
    internal static sbyte[]? KnownBits(string first)
    {
        if (Pack28(first) is not { } n) return null;
        var b = new byte[77];
        int p = 0;
        Put(b, ref p, n, 28);
        p = 74;
        Put(b, ref p, 1, 3);
        return b.Select((v, i) => i < 29 || i >= 74 ? (sbyte)v : (sbyte)-1).ToArray();
    }

    private static uint? Tail(string t, ref bool r)
    {
        switch (t)
        {
            case "": return MaxGrid + 1;
            case "RRR": return MaxGrid + 2;
            case "RR73": return 32373;                        // il «locatore» RR73, come WSJT-X
            case "73": return MaxGrid + 4;
        }
        if (t.Length == 4 && t[0] is >= 'A' and <= 'R' && t[1] is >= 'A' and <= 'R' && char.IsAsciiDigit(t[2]) && char.IsAsciiDigit(t[3]))
            return (uint)(((t[0] - 'A') * 18 + t[1] - 'A') * 100 + (t[2] - '0') * 10 + t[3] - '0');
        if (t.StartsWith('R')) { r = true; t = t[1..]; }
        if (t.Length == 3 && t[0] is '+' or '-' && int.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int db)
            && db is >= -50 and <= 49)
            return (uint)(MaxGrid + 35 + (db < -30 ? db + 101 : db));
        return null;
    }
}
