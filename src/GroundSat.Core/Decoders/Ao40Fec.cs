// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Decoders;

/// <summary>
/// Codice di canale «AO-40 FEC» (Phil Karn KA9Q, 2002), quello della telemetria FUNcube: 256 byte di dati
/// → due parole Reed-Solomon (160,128) intercalate (byte pari e dispari) → scrambler CCSDS → convoluzionale
/// r = 1/2, K = 7 (171/133 ottale, G2 invertito, 6 bit di coda) → 5132 simboli scritti per righe dalla
/// seconda riga in una matrice 80 × 65 e letti per colonne, con la prima riga occupata dal sincronismo di
/// 65 bit. In tutto 5200 simboli di canale per trama.
/// Scritto da zero dalla specifica di Karn; convenzioni dei polinomi controllate sui parametri pubblicati.
/// </summary>
public static class Ao40Fec
{
    public const int DataBytes = 256;
    public const int Rows = 80, Cols = 65;
    public const int ChannelSymbols = Rows * Cols;                 // 5200
    public const int CodedSymbols = (2048 + 512 + 6) * 2;          // 5132
    private const int RsBytes = 320;

    /// <summary>Sincronismo distribuito: 65 bit da x⁷ + x³ + 1 partendo da tutti 1 (come nella specifica).</summary>
    public static readonly byte[] Sync =
        "11111110000111011110010110010010000001000100110001011101011011000".Select(c => (byte)(c - '0')).ToArray();

    /// <summary>Sequenza dello scrambler CCSDS (x⁸ + x⁷ + x⁵ + x³ + 1, partenza tutti 1), 320 byte.</summary>
    public static readonly byte[] Pn = GeneratePn();

    private static byte[] GeneratePn()
    {
        var bits = new List<int>(RsBytes * 8);
        for (int i = 0; i < 8; i++) bits.Add(1);
        while (bits.Count < RsBytes * 8)
        {
            int n = bits.Count - 8;                      // b[n+8] = b[n+7] ^ b[n+5] ^ b[n+3] ^ b[n]
            bits.Add(bits[n + 7] ^ bits[n + 5] ^ bits[n + 3] ^ bits[n]);
        }
        var pn = new byte[RsBytes];
        for (int i = 0; i < pn.Length; i++)
            for (int k = 0; k < 8; k++) pn[i] |= (byte)(bits[8 * i + k] << (7 - k));
        return pn;
    }

    private const int PolyA = 0x4F, PolyB = 0x6D;                    // 171 e 133 ottale, bit più recente a destra

    private static int Parity(int x) => System.Numerics.BitOperations.PopCount((uint)x) & 1;

    /// <summary>Codifica una trama: 5200 bit di canale (0/1) nell'ordine di trasmissione.</summary>
    public static byte[] Encode(ReadOnlySpan<byte> data)
    {
        if (data.Length != DataBytes) throw new ArgumentException("servono 256 byte", nameof(data));
        var cw0 = new byte[160];
        var cw1 = new byte[160];
        for (int k = 0; k < 128; k++) { cw0[k] = data[2 * k]; cw1[k] = data[2 * k + 1]; }
        Rs.Encode(cw0);
        Rs.Encode(cw1);
        var blk = new byte[RsBytes];
        for (int k = 0; k < 160; k++) { blk[2 * k] = (byte)(cw0[k] ^ Pn[2 * k]); blk[2 * k + 1] = (byte)(cw1[k] ^ Pn[2 * k + 1]); }

        var coded = new byte[CodedSymbols];
        int sr = 0, o = 0;
        for (int i = 0; i < RsBytes * 8 + 6; i++)
        {
            int bit = i < RsBytes * 8 ? (blk[i >> 3] >> (7 - (i & 7))) & 1 : 0;
            sr = ((sr << 1) | bit) & 0x7F;
            coded[o++] = (byte)Parity(sr & PolyA);
            coded[o++] = (byte)(Parity(sr & PolyB) ^ 1);
        }

        var ch = new byte[ChannelSymbols];
        for (int c = 0; c < Cols; c++) ch[c * Rows] = Sync[c];
        for (int i = 0; i < CodedSymbols; i++)
        {
            int row = 1 + i / Cols, col = i % Cols;
            ch[col * Rows + row] = coded[i];
        }
        return ch;
    }

    /// <summary>
    /// Decodifica 5200 simboli soffici (positivo = 1) allineati sul sincronismo. Null se il Reed-Solomon non
    /// corregge; altrimenti i 256 byte e il numero di byte corretti nelle due parole.
    /// </summary>
    public static (byte[] Data, int Corrected)? Decode(ReadOnlySpan<float> soft)
    {
        if (soft.Length < ChannelSymbols) throw new ArgumentException("servono 5200 simboli", nameof(soft));
        var coded = new float[CodedSymbols];
        for (int i = 0; i < CodedSymbols; i++)
            coded[i] = soft[(i % Cols) * Rows + 1 + i / Cols];
        var bits = Viterbi(coded, RsBytes * 8 + 6);
        var blk = new byte[RsBytes];
        for (int i = 0; i < RsBytes * 8; i++) blk[i >> 3] |= (byte)(bits[i] << (7 - (i & 7)));
        for (int i = 0; i < RsBytes; i++) blk[i] ^= Pn[i];
        var cw0 = new byte[160];
        var cw1 = new byte[160];
        for (int k = 0; k < 160; k++) { cw0[k] = blk[2 * k]; cw1[k] = blk[2 * k + 1]; }
        int e0 = Rs.Decode(cw0), e1 = Rs.Decode(cw1);
        if (e0 < 0 || e1 < 0) return null;
        var data = new byte[DataBytes];
        for (int k = 0; k < 128; k++) { data[2 * k] = cw0[k]; data[2 * k + 1] = cw1[k]; }
        return (data, e0 + e1);
    }

    /// <summary>Viterbi a decisioni soffici, 64 stati, partenza e arrivo nello stato 0.</summary>
    private static byte[] Viterbi(float[] sym, int nbits)
    {
        const int S = 64;
        var metric = new float[S];
        var next = new float[S];
        Array.Fill(metric, -1e30f);
        metric[0] = 0;
        var dec = new byte[nbits * S];                     // 1: il predecessore aveva il bit alto a 1
        // simboli attesi (±1) per ognuno dei 128 valori del registro
        var ea = new float[128];
        var eb = new float[128];
        for (int sr = 0; sr < 128; sr++)
        {
            ea[sr] = Parity(sr & PolyA) == 1 ? 1 : -1;
            eb[sr] = Parity(sr & PolyB) == 0 ? 1 : -1;     // G2 invertito
        }
        for (int t = 0; t < nbits; t++)
        {
            float a = sym[2 * t], b = sym[2 * t + 1];
            for (int ns = 0; ns < S; ns++)
            {
                int s0 = ns >> 1, s1 = s0 | 32;
                int r0 = ns, r1 = ns | 64;                 // registro di 7 bit per le due provenienze
                float m0 = metric[s0] + a * ea[r0] + b * eb[r0];
                float m1 = metric[s1] + a * ea[r1] + b * eb[r1];
                if (m1 > m0) { next[ns] = m1; dec[t * S + ns] = 1; }
                else next[ns] = m0;
            }
            (metric, next) = (next, metric);
        }
        var bits = new byte[nbits];
        int st = 0;
        for (int t = nbits - 1; t >= 0; t--)
        {
            bits[t] = (byte)(st & 1);
            st = (st >> 1) | (dec[t * S + st] << 5);
        }
        return bits;
    }

    /// <summary>
    /// Reed-Solomon (255,223) CCSDS in base convenzionale, accorciato a (160,128): campo x⁸+x⁷+x²+x+1,
    /// radici del generatore α^(11·j) per j = 112…143. Byte 0 = coefficiente di grado più alto.
    /// </summary>
    public static class Rs
    {
        private const int NRoots = 32, Fcr = 112, Prim = 11, N = 160;
        private static readonly byte[] Exp = new byte[512];
        private static readonly int[] Log = new int[256];
        /// <summary>Coefficienti del generatore, dal grado 32 (monico) al grado 0.</summary>
        public static readonly byte[] Generator;

        static Rs()
        {
            int x = 1;
            for (int i = 0; i < 255; i++)
            {
                Exp[i] = (byte)x;
                Log[x] = i;
                x <<= 1;
                if ((x & 0x100) != 0) x ^= 0x187;
            }
            for (int i = 255; i < 512; i++) Exp[i] = Exp[i - 255];
            Log[0] = -1;
            // g(x) = ∏ (x − α^(11·(112+j)))
            var g = new byte[NRoots + 1];
            g[0] = 1;                                           // g[i]: coefficiente di x^i
            for (int j = 0; j < NRoots; j++)
            {
                byte root = Exp[(Prim * (Fcr + j)) % 255];
                var ng = new byte[NRoots + 1];
                for (int i = 0; i <= j; i++)
                {
                    ng[i + 1] ^= g[i];
                    ng[i] ^= Mul(g[i], root);
                }
                g = ng;
            }
            Generator = new byte[NRoots + 1];
            for (int i = 0; i <= NRoots; i++) Generator[i] = g[NRoots - i];
        }

        public static byte Mul(byte a, byte b) => a == 0 || b == 0 ? (byte)0 : Exp[Log[a] + Log[b]];
        private static byte Div(byte a, byte b) => a == 0 ? (byte)0 : Exp[(Log[a] - Log[b] + 255) % 255];
        private static byte Pow(int logBase, int e) => Exp[(int)(((long)logBase * e % 255 + 255) % 255)];
        public static int LogOf(byte a) => Log[a];

        /// <summary>Riempie gli ultimi 32 byte (parità) dei 160: i primi 128 sono i dati.</summary>
        public static void Encode(byte[] cw)
        {
            var rem = new byte[NRoots];
            for (int i = 0; i < N - NRoots; i++)
            {
                byte fb = (byte)(cw[i] ^ rem[0]);
                for (int k = 0; k < NRoots - 1; k++) rem[k] = (byte)(rem[k + 1] ^ Mul(fb, Generator[k + 1]));
                rem[NRoots - 1] = Mul(fb, Generator[NRoots]);
            }
            Array.Copy(rem, 0, cw, N - NRoots, NRoots);
        }

        /// <summary>Corregge sul posto; restituisce i byte corretti, −1 se non correggibile.</summary>
        public static int Decode(byte[] cw)
        {
            // sindromi S_j = c(β_j), β_j = α^(11·(112+j)); cw[k] è il coefficiente di x^(159−k)
            var s = new byte[NRoots];
            bool zero = true;
            for (int j = 0; j < NRoots; j++)
            {
                int lb = Prim * (Fcr + j) % 255;
                byte acc = 0;
                for (int k = 0; k < N; k++) acc = (byte)(Mul(acc, Exp[lb]) ^ cw[k]);
                s[j] = acc;
                if (acc != 0) zero = false;
            }
            if (zero) return 0;

            // Berlekamp-Massey: Λ(x) = ∏ (1 − X_l x)
            var lambda = new byte[NRoots + 1];
            var bpoly = new byte[NRoots + 1];
            lambda[0] = bpoly[0] = 1;
            int L = 0, m = 1;
            byte bcoef = 1;
            for (int r = 0; r < NRoots; r++)
            {
                byte d = s[r];
                for (int i = 1; i <= L; i++) d ^= Mul(lambda[i], s[r - i]);
                if (d == 0) { m++; continue; }
                var t = (byte[])lambda.Clone();
                byte coef = Div(d, bcoef);
                for (int i = 0; i + m <= NRoots; i++) lambda[i + m] ^= Mul(coef, bpoly[i]);
                if (2 * L <= r)
                {
                    L = r + 1 - L;
                    bpoly = t;
                    bcoef = d;
                    m = 1;
                }
                else m++;
            }
            if (L > NRoots / 2) return -1;

            // Chien: X_l = γ^p (γ = α^11), radici Λ(γ^−p) = 0 per p = 0…159
            var pos = new List<int>();
            for (int p = 0; p < N; p++)
            {
                int linv = (255 - Prim * p % 255) % 255;     // log di γ^−p
                byte v = 0;
                for (int i = 0; i <= L; i++) v ^= Mul(lambda[i], Pow(linv, i));
                if (v == 0) pos.Add(p);
            }
            if (pos.Count != L) return -1;

            // Ω(x) = S(x)·Λ(x) mod x^32
            var omega = new byte[NRoots];
            for (int i = 0; i < NRoots; i++)
            {
                byte acc = 0;
                for (int k = 0; k <= Math.Min(i, L); k++) acc ^= Mul(lambda[k], s[i - k]);
                omega[i] = acc;
            }
            // Forney: Y = X^(1−fcr) · Ω(X⁻¹) / Λ'(X⁻¹)
            foreach (int p in pos)
            {
                int lx = Prim * p % 255;                       // log di X
                int linv = (255 - lx) % 255;
                byte om = 0;
                for (int i = 0; i < NRoots; i++) om ^= Mul(omega[i], i == 0 ? (byte)1 : Pow(linv, i));
                byte dl = 0;
                for (int i = 1; i <= L; i += 2) dl ^= Mul(lambda[i], i == 1 ? (byte)1 : Pow(linv, i - 1));
                if (dl == 0) return -1;
                byte y = Mul(Div(om, dl), Pow(lx, 1 - Fcr));
                cw[N - 1 - p] ^= y;
            }
            return pos.Count;
        }
    }
}

/// <summary>
/// Cerca le trame AO-40 FEC nei simboli soffici di una DBPSK: il simbolo è il prodotto di due decisioni
/// successive (stessa fase = 1). A ogni simbolo controlla il sincronismo distribuito (un bit ogni 80) sugli
/// ultimi 5200; con almeno 57 bit su 65 giusti, in una delle due polarità, prova la decodifica.
/// </summary>
internal sealed class Ao40Framer
{
    private readonly float[] _ring = new float[2 * Ao40Fec.ChannelSymbols];
    private int _pos, _count, _holdOff;
    private float _prev;
    public const int SyncErrors = 8;

    /// <summary>Trama decodificata (256 byte, byte corretti dal RS).</summary>
    public event Action<byte[], int>? Frame;
    /// <summary>Sincronismo trovato ma Reed-Solomon non correggibile.</summary>
    public event Action? Bad;

    /// <summary>Decisione (soffice) del ramo in fase, un valore per bit.</summary>
    public void Decision(float v)
    {
        float s = v * _prev;
        _prev = v;
        int n = Ao40Fec.ChannelSymbols;
        _ring[_pos] = _ring[_pos + n] = s;
        if (++_pos == n) _pos = 0;
        if (_count < n) { _count++; return; }
        if (_holdOff > 0) { _holdOff--; return; }
        // il più vecchio dei 5200 è in _pos
        int ok = 0;
        var sync = Ao40Fec.Sync;
        for (int j = 0; j < Ao40Fec.Cols; j++)
            if ((_ring[_pos + j * Ao40Fec.Rows] > 0 ? 1 : 0) == sync[j]) ok++;
        bool inverted = ok <= SyncErrors;
        if (ok < Ao40Fec.Cols - SyncErrors && !inverted) return;
        var frame = new float[n];
        Array.Copy(_ring, _pos, frame, 0, n);
        if (inverted) for (int i = 0; i < n; i++) frame[i] = -frame[i];
        var r = Ao40Fec.Decode(frame);
        if (r is { } got)
        {
            _holdOff = n - 40;
            Frame?.Invoke(got.Data, got.Corrected);
        }
        else
        {
            _holdOff = 40;
            Bad?.Invoke();
        }
    }
}
