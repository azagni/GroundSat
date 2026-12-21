// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later
//
// La tabella dei controlli di parità LDPC (174,91), i sincronismi di Costas e la sequenza di mascheramento sono
// costanti del protocollo FT4/FT8 (K1JT, K9AN, G4WJS), qui nella forma di ft8_lib:
// Copyright (c) 2018 Kārlis Goba YL3JG, licenza MIT (testo in CREDITS.md).

using System.Numerics;

namespace GroundSat.Core.Decoders;

/// <summary>
/// Codifica di canale dell'FT4: 77 bit di messaggio mascherati, CRC a 14 bit, LDPC (174,91), 87 simboli dati a 4 toni
/// (codice di Gray) fra quattro sincronismi di Costas da 4 simboli, GFSK con BT = 1 a 20,833 baud.
/// </summary>
public static class Ft4Codec
{
    public const int Symbols = 103, CodeBits = 174, InfoBits = 91, MessageBits = 77, Checks = CodeBits - InfoBits;
    /// <summary>Durata di un simbolo (s), passo dei toni (Hz), durata con le due rampe (s), periodo (s).</summary>
    public const double SymbolS = 0.048, ToneHz = 1 / SymbolS, DurationS = 105 * SymbolS, SlotS = 7.5;

    /// <summary>Costas: gruppo → toni; il gruppo g comincia al simbolo 33·g.</summary>
    public static readonly int[][] Costas = [[0, 1, 3, 2], [1, 0, 2, 3], [2, 3, 1, 0], [3, 2, 0, 1]];
    /// <summary>Coppia di bit (0…3) → tono.</summary>
    public static readonly int[] Gray = [0, 1, 3, 2];
    private static readonly byte[] Mask = [0x4A, 0x5E, 0x89, 0xB4, 0xB0, 0x8A, 0x79, 0x55, 0xBE, 0x28];

    /// <summary>Bit (da 1) di ogni controllo di parità.</summary>
    private static readonly int[][] Nm =
    [
        [4, 31, 59, 91, 92, 96, 153], [5, 32, 60, 93, 115, 146], [6, 24, 61, 94, 122, 151], [7, 33, 62, 95, 96, 143],
        [8, 25, 63, 83, 93, 96, 148], [6, 32, 64, 97, 126, 138], [5, 34, 65, 78, 98, 107, 154], [9, 35, 66, 99, 139, 146],
        [10, 36, 67, 100, 107, 126], [11, 37, 67, 87, 101, 139, 158], [12, 38, 68, 102, 105, 155], [13, 39, 69, 103, 149, 162],
        [8, 40, 70, 82, 104, 114, 145], [14, 41, 71, 88, 102, 123, 156], [15, 42, 59, 106, 123, 159], [1, 33, 72, 106, 107, 157],
        [16, 43, 73, 108, 141, 160], [17, 37, 74, 81, 109, 131, 154], [11, 44, 75, 110, 121, 166], [45, 55, 64, 111, 130, 161, 173],
        [8, 46, 71, 112, 119, 166], [18, 36, 76, 89, 113, 114, 143], [19, 38, 77, 104, 116, 163], [20, 47, 70, 92, 138, 165],
        [2, 48, 74, 113, 128, 160], [21, 45, 78, 83, 117, 121, 151], [22, 47, 58, 118, 127, 164], [16, 39, 62, 112, 134, 158],
        [23, 43, 79, 120, 131, 145], [19, 35, 59, 73, 110, 125, 161], [20, 36, 63, 94, 136, 161], [14, 31, 79, 98, 132, 164],
        [3, 44, 80, 124, 127, 169], [19, 46, 81, 117, 135, 167], [7, 49, 58, 90, 100, 105, 168], [12, 50, 61, 118, 119, 144],
        [13, 51, 64, 114, 118, 157], [24, 52, 76, 129, 148, 149], [25, 53, 69, 90, 101, 130, 156], [20, 46, 65, 80, 120, 140, 170],
        [21, 54, 77, 100, 140, 171], [35, 82, 133, 142, 171, 174], [14, 30, 83, 113, 125, 170], [4, 29, 68, 120, 134, 173],
        [1, 4, 52, 57, 86, 136, 152], [26, 51, 56, 91, 122, 137, 168], [52, 84, 110, 115, 145, 168], [7, 50, 81, 99, 132, 173],
        [23, 55, 67, 95, 172, 174], [26, 41, 77, 109, 141, 148], [2, 27, 41, 61, 62, 115, 133], [27, 40, 56, 124, 125, 126],
        [18, 49, 55, 124, 141, 167], [6, 33, 85, 108, 116, 156], [28, 48, 70, 85, 105, 129, 158], [9, 54, 63, 131, 147, 155],
        [22, 53, 68, 109, 121, 174], [3, 13, 48, 78, 95, 123], [31, 69, 133, 150, 155, 169], [12, 43, 66, 89, 97, 135, 159],
        [5, 39, 75, 102, 136, 167], [2, 54, 86, 101, 135, 164], [15, 56, 87, 108, 119, 171], [10, 44, 82, 91, 111, 144, 149],
        [23, 34, 71, 94, 127, 153], [11, 49, 88, 92, 142, 157], [29, 34, 87, 97, 147, 162], [30, 50, 60, 86, 137, 142, 162],
        [10, 53, 66, 84, 112, 128, 165], [22, 57, 85, 93, 140, 159], [28, 32, 72, 103, 132, 166], [28, 29, 84, 88, 117, 143, 150],
        [1, 26, 45, 80, 128, 147], [17, 27, 89, 103, 116, 153], [51, 57, 98, 163, 165, 172], [21, 37, 73, 138, 152, 169],
        [16, 47, 76, 130, 137, 154], [3, 24, 30, 72, 104, 139], [9, 40, 90, 106, 134, 151], [15, 58, 60, 74, 111, 150, 163],
        [18, 42, 79, 144, 146, 152], [25, 38, 65, 99, 122, 160], [17, 42, 75, 129, 170, 172],
    ];

    // la matrice in forma piatta per il decodificatore: lati per controllo e per bit
    private static readonly int[][] Row;         // controllo → bit (da 0)
    private static readonly (int C, int K)[][] Col;   // bit → (controllo, posizione nella riga)
    /// <summary>Generatore ricavato dai controlli: bit di parità → bit d'informazione che lo compongono.</summary>
    private static readonly int[][] Gen;

    static Ft4Codec()
    {
        Row = Nm.Select(r => r.Select(b => b - 1).ToArray()).ToArray();
        var col = Enumerable.Range(0, CodeBits).Select(_ => new List<(int, int)>()).ToArray();
        for (int c = 0; c < Checks; c++)
            for (int k = 0; k < Row[c].Length; k++) col[Row[c][k]].Add((c, k));
        Col = col.Select(l => l.ToArray()).ToArray();

        // eliminazione di Gauss su GF(2): la parte di parità diventa l'identità
        var h = new bool[Checks][];
        for (int c = 0; c < Checks; c++)
        {
            h[c] = new bool[CodeBits];
            foreach (int b in Row[c]) h[c][b] = true;
        }
        for (int i = 0; i < Checks; i++)
        {
            int piv = i;
            while (!h[piv][InfoBits + i]) piv++;
            (h[i], h[piv]) = (h[piv], h[i]);
            for (int r = 0; r < Checks; r++)
                if (r != i && h[r][InfoBits + i])
                    for (int b = 0; b < CodeBits; b++) h[r][b] ^= h[i][b];
        }
        Gen = h.Select(r => Enumerable.Range(0, InfoBits).Where(b => r[b]).ToArray()).ToArray();
    }

    /// <summary>CRC a 14 bit (polinomio 0x2757) sui 77 bit seguiti da 5 zeri.</summary>
    public static int Crc14(ReadOnlySpan<byte> bits)
    {
        int r = 0;
        for (int i = 0; i < 82; i++)
        {
            int top = r >> 13 & 1 ^ (i < MessageBits ? bits[i] : 0);
            r = r << 1 & 0x3FFF;
            if (top != 0) r ^= 0x2757;
        }
        return r;
    }

    /// <summary>Parola di codice da 174 bit per 77 bit (senza mascheramento: vale anche per l'FT8).</summary>
    public static byte[] Codeword(ReadOnlySpan<byte> msg)
    {
        var w = new byte[CodeBits];
        msg[..MessageBits].CopyTo(w);
        int crc = Crc14(msg);
        for (int i = 0; i < 14; i++) w[MessageBits + i] = (byte)(crc >> (13 - i) & 1);
        for (int i = 0; i < Checks; i++)
        {
            int x = 0;
            foreach (int b in Gen[i]) x ^= w[b];
            w[InfoBits + i] = (byte)x;
        }
        return w;
    }

    private static byte[] Masked(ReadOnlySpan<byte> msg)
    {
        var m = new byte[MessageBits];
        for (int i = 0; i < m.Length; i++) m[i] = (byte)(msg[i] ^ (Mask[i / 8] >> (7 - i % 8) & 1));
        return m;
    }

    /// <summary>I 103 toni (0…3) di un messaggio da 77 bit.</summary>
    public static int[] Tones(ReadOnlySpan<byte> msg) => TonesOf(Codeword(Masked(msg)));

    internal static int[] TonesOf(byte[] code)
    {
        var t = new int[Symbols];
        int d = 0;
        for (int s = 0; s < Symbols; s++)
        {
            int g = s / 33, r = s % 33;
            t[s] = r < 4 ? Costas[g][r] : Gray[2 * code[d++] + code[d++]];
        }
        return t;
    }

    /// <summary>
    /// Fase (rad) e ampiezza (0…1) del segnale campione per campione, 105 simboli con le rampe: fase continua,
    /// impulso di frequenza gaussiano con BT = 1.
    /// </summary>
    public static (double[] Phase, double[] Amp) Waveform(int[] tones, double f0, double fs)
    {
        double sps = fs * SymbolS;
        int n = (int)Math.Round(DurationS * fs);
        var ph = new double[n];
        var am = new double[n];
        double c = Math.PI * Math.Sqrt(2 / Math.Log(2)), p = 0;
        int Tone(int k) => tones[Math.Clamp(k, 0, Symbols - 1)];
        for (int i = 0; i < n; i++)
        {
            double u = i / sps;                                   // in simboli, la rampa iniziale è il simbolo 0
            int k = (int)u;
            double f = 0;
            for (int j = k - 1; j <= k + 1; j++)
            {
                double x = u - j - 0.5;
                f += Tone(j - 1) * 0.5 * (Erf(c * (x + 0.5)) - Erf(c * (x - 0.5)));
            }
            ph[i] = p;
            p += 2 * Math.PI * (f0 + f * ToneHz) / fs;
            am[i] = u < 1 ? 0.5 - 0.5 * Math.Cos(Math.PI * u) : u > 104 ? 0.5 + 0.5 * Math.Cos(Math.PI * (u - 104)) : 1;
        }
        return (ph, am);
    }

    // Abramowitz-Stegun 7.1.26, errore sotto 1,5e-7
    private static double Erf(double x)
    {
        double a = Math.Abs(x), t = 1 / (1 + 0.3275911 * a);
        double y = 1 - ((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-a * a);
        return x < 0 ? -y : y;
    }

    /// <summary>
    /// LDPC a propagazione di credenze (somma-prodotto). <paramref name="llr"/>: positivo = bit 1. Restituisce la
    /// parola di codice se tutti i controlli tornano e il CRC è giusto.
    /// </summary>
    internal static byte[]? Decode(ReadOnlySpan<double> llr, int iterations = 40)
    {
        var toBit = new double[Checks][];
        for (int c = 0; c < Checks; c++) toBit[c] = new double[Row[c].Length];
        var post = new double[CodeBits];
        var w = new byte[CodeBits];
        Span<double> th = stackalloc double[8];
        for (int it = 0; it <= iterations; it++)
        {
            for (int b = 0; b < CodeBits; b++)
            {
                double s = llr[b];
                foreach (var (c, k) in Col[b]) s += toBit[c][k];
                post[b] = s;
                w[b] = s > 0 ? (byte)1 : (byte)0;
            }
            bool ok = true;
            for (int c = 0; c < Checks && ok; c++)
            {
                int x = 0;
                foreach (int b in Row[c]) x ^= w[b];
                ok = x == 0;
            }
            if (ok) return CrcOk(w) ? w : null;
            for (int c = 0; c < Checks; c++)
            {
                var row = Row[c];
                for (int k = 0; k < row.Length; k++) th[k] = Math.Tanh(-0.5 * Math.Clamp(post[row[k]] - toBit[c][k], -30, 30));
                for (int k = 0; k < row.Length; k++)
                {
                    double prod = 1;
                    for (int j = 0; j < row.Length; j++) if (j != k) prod *= th[j];
                    toBit[c][k] = -2 * Math.Atanh(Math.Clamp(prod, -0.9999999, 0.9999999));
                }
            }
        }
        return null;
    }

    /// <summary>Bit di mascheramento i (0…76).</summary>
    internal static int MaskBit(int i) => Mask[i / 8] >> (7 - i % 8) & 1;

    /// <summary>
    /// Decodifica a statistiche ordinate (ordine 2), quando la propagazione di credenze non converge: si ricodifica
    /// dai 91 bit indipendenti più affidabili, provando a rovesciarne uno o due, e si tiene la parola più vicina a
    /// quella ricevuta. Vale solo se il CRC torna; <paramref name="distance"/> è la distanza pesata (0…1).
    /// </summary>
    internal static byte[]? DecodeOrdered(double[] llr, out double distance)
    {
        var ord = Enumerable.Range(0, CodeBits).OrderByDescending(b => Math.Abs(llr[b])).ToArray();
        // righe del generatore con le colonne in ordine d'affidabilità, 174 bit in tre parole
        var g = new ulong[InfoBits, 3];
        var where = new int[CodeBits];
        for (int i = 0; i < CodeBits; i++) where[ord[i]] = i;
        void Set(int r, int b) { int c = where[b]; g[r, c >> 6] |= 1UL << (c & 63); }
        for (int r = 0; r < InfoBits; r++) Set(r, r);
        for (int p = 0; p < Checks; p++) foreach (int b in Gen[p]) Set(b, InfoBits + p);
        var basis = new int[InfoBits];
        int row = 0;
        for (int c = 0; c < CodeBits && row < InfoBits; c++)
        {
            int w = c >> 6, piv = row;
            ulong m = 1UL << (c & 63);
            while (piv < InfoBits && (g[piv, w] & m) == 0) piv++;
            if (piv == InfoBits) continue;                       // dipendente dalle precedenti
            if (piv != row) for (int k = 0; k < 3; k++) (g[piv, k], g[row, k]) = (g[row, k], g[piv, k]);
            for (int r = 0; r < InfoBits; r++)
                if (r != row && (g[r, w] & m) != 0) for (int k = 0; k < 3; k++) g[r, k] ^= g[row, k];
            basis[row++] = c;
        }
        var a = new double[CodeBits];
        ulong h0 = 0, h1 = 0, h2 = 0, x0 = 0, x1 = 0, x2 = 0;
        double total = 0;
        for (int i = 0; i < CodeBits; i++)
        {
            a[i] = Math.Abs(llr[ord[i]]);
            total += a[i];
            if (llr[ord[i]] <= 0) continue;
            if (i < 64) h0 |= 1UL << i; else if (i < 128) h1 |= 1UL << (i - 64); else h2 |= 1UL << (i - 128);
        }
        for (int r = 0; r < InfoBits; r++)
            if (llr[ord[basis[r]]] > 0) { x0 ^= g[r, 0]; x1 ^= g[r, 1]; x2 ^= g[r, 2]; }
        // da qui x è la differenza fra la parola provata e quella ricevuta
        x0 ^= h0; x1 ^= h1; x2 ^= h2;
        double best = double.MaxValue;
        (ulong, ulong, ulong) bx = default;
        void Test(ulong y0, ulong y1, ulong y2)
        {
            double d = 0;
            for (ulong y = y0; y != 0 && d < best; y &= y - 1) d += a[BitOperations.TrailingZeroCount(y)];
            for (ulong y = y1; y != 0 && d < best; y &= y - 1) d += a[64 + BitOperations.TrailingZeroCount(y)];
            for (ulong y = y2; y != 0 && d < best; y &= y - 1) d += a[128 + BitOperations.TrailingZeroCount(y)];
            if (d < best) (best, bx) = (d, (y0, y1, y2));
        }
        Test(x0, x1, x2);
        for (int i = 0; i < InfoBits; i++)
        {
            ulong y0 = x0 ^ g[i, 0], y1 = x1 ^ g[i, 1], y2 = x2 ^ g[i, 2];
            Test(y0, y1, y2);
            for (int j = i + 1; j < InfoBits; j++) Test(y0 ^ g[j, 0], y1 ^ g[j, 1], y2 ^ g[j, 2]);
        }
        distance = total > 0 ? best / total : 1;
        var (w0, w1, w2) = (bx.Item1 ^ h0, bx.Item2 ^ h1, bx.Item3 ^ h2);
        var code = new byte[CodeBits];
        for (int i = 0; i < CodeBits; i++)
            code[ord[i]] = (byte)((i < 64 ? w0 >> i : i < 128 ? w1 >> (i - 64) : w2 >> (i - 128)) & 1);
        return CrcOk(code) ? code : null;
    }

    private static bool CrcOk(byte[] w)
    {
        int crc = 0;
        for (int i = 0; i < 14; i++) crc = crc << 1 | w[MessageBits + i];
        if (Crc14(w) != crc) return false;
        for (int i = 0; i < InfoBits; i++) if (w[i] != 0) return true;
        return false;                                            // tutti zeri: parola valida ma mai trasmessa
    }

    /// <summary>I 77 bit del messaggio da una parola di codice (toglie il mascheramento).</summary>
    internal static byte[] Message(byte[] code) => Masked(code);
}
