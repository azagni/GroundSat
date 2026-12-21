// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using GroundSat.Core.Sdr;

namespace GroundSat.Core.Decoders;

/// <summary>Un messaggio FT4 trovato in un periodo.</summary>
/// <param name="Bits">I 77 bit del messaggio.</param>
/// <param name="Text">Testo.</param>
/// <param name="SnrDb">SNR in 2500 Hz (dB), come WSJT-X.</param>
/// <param name="Dt">Ritardo (s) rispetto all'inizio nominale, 0,5 s dopo l'inizio del periodo.</param>
/// <param name="FreqHz">Frequenza audio del tono più basso.</param>
public sealed record Ft4Result(byte[] Bits, string Text, double SnrDb, double Dt, double FreqHz);

/// <summary>
/// Ricerca e demodulazione dei segnali FT4 in una finestra di campioni complessi a <see cref="Rate"/> campioni/s,
/// centrati a <see cref="CenterHz"/> Hz audio: un simbolo è lungo 256 campioni, quindi i toni cadono sulle righe della FFT.
/// </summary>
public static class Ft4Engine
{
    public const double Rate = 256 / Ft4Codec.SymbolS, CenterHz = 1500;     // 5333,3 campioni/s
    private const int Sym = 256, BigN = 65536, SmallN = BigN / 8, SSym = Sym / 8;
    private static readonly Fft Big = new(BigN), Small = new(SmallN), Spec = new(2 * Sym);

    /// <summary>
    /// Decodifica la finestra. <paramref name="start"/>: posizione (campioni) dell'inizio nominale del segnale (DT = 0).
    /// Tre passate: i segnali decodificati si sottraggono, così emergono quelli sotto.
    /// </summary>
    public static List<Ft4Result> Decode(Complex[] window, double start, FtxMessage messages, double lowHz = 100, double highHz = 2900,
                                         double minDt = -1.1, double maxDt = 1.1, int passes = 3,
                                         string myCall = "", double maxDistance = 0.07)
    {
        var x = (Complex[])window.Clone();
        var found = new List<Ft4Result>();
        // inizi di messaggio probabili: aiutano i segnali al limite (circa 32 bit su 77 sono già noti)
        var known = new[] { "CQ", myCall }.Where(c => c.Length > 0).Select(FtxMessage.KnownBits).OfType<sbyte[]>().ToArray();
        for (int pass = 0; pass < passes; pass++)
        {
            int before = found.Count;
            var (pow, noise) = Spectrogram(x);
            var cand = Candidates(pow, start, lowHz, highHz, minDt, maxDt);
            cand.InsertRange(0, SpectrumPeaks(pow, noise, lowHz, highHz).Select(f => (f, double.NaN)));
            var spec = new Complex[BigN];
            Array.Copy(x, spec, Math.Min(x.Length, BigN));
            Big.Transform(spec);
            foreach (var (f, t) in cand)
            {
                // già sottratto in questa passata, o lo stesso segnale da una riga vicina
                if (found.Skip(before).Any(r => Math.Abs(r.FreqHz - f) < 20 && !(Math.Abs(r.Dt * Rate + start - t) >= Sym))) continue;
                if (Try(spec, noise, f, t, minDt, maxDt, start, messages, known, maxDistance) is not { } hit) continue;
                Subtract(x, hit.Tones, hit.R.FreqHz, start + hit.R.Dt * Rate);
                if (!found.Any(r => r.Text == hit.R.Text)) found.Add(hit.R);
            }
            if (found.Count == before) break;
        }
        return found;
    }

    /// <summary>Potenza per tempo (quarti di simbolo) e frequenza (mezzi toni), e rumore mediano per frequenza.</summary>
    private static (float[][] Pow, double[] Noise) Spectrogram(Complex[] x)
    {
        int n = (x.Length - Sym) / (Sym / 4) + 1;
        var pow = new float[n][];
        Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var b = new Complex[2 * Sym];
            Array.Copy(x, i * (Sym / 4), b, 0, Sym);
            Spec.Transform(b);
            var p = new float[2 * Sym];
            for (int k = 0; k < p.Length; k++)
            {
                var v = b[(k + Sym) & (2 * Sym - 1)];               // frequenze in ordine, dal centro −fs/2
                p[k] = (float)((v.Real * v.Real + v.Imaginary * v.Imaginary) / ((double)Sym * Sym));
            }
            pow[i] = p;
        });
        // rumore: media nel tempo con finestra di Hann (i lobi di un segnale forte non lo alzano), poi il 25° percentile
        // su ±300 Hz
        var avg = new double[2 * Sym];
        int used = 0;
        var h = new Complex[2 * Sym];
        for (int o = 0; o + h.Length <= x.Length; o += Sym)
        {
            double e = 0;
            for (int i = 0; i < h.Length; i++)
            {
                h[i] = x[o + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / h.Length));
                e += h[i].Magnitude;
            }
            if (e <= 0) continue;                                   // finestra incompleta (decoder appena acceso)
            used++;
            Spec.Transform(h);
            for (int k = 0; k < avg.Length; k++)
            {
                var v = h[(k + Sym) & (2 * Sym - 1)];
                // stessa scala di pow: il rumore cresce con la somma dei quadrati della finestra (3/8 · 512)
                avg[k] += (v.Real * v.Real + v.Imaginary * v.Imaginary) / (0.375 * 2 * Sym) / Sym;
            }
        }
        var noise = new double[2 * Sym];
        for (int k = 0; k < noise.Length; k++)
        {
            int a = Math.Max(0, k - 29), z = Math.Min(noise.Length, k + 30);
            var s = avg[a..z];
            Array.Sort(s);
            noise[k] = Math.Max(1e-30, s[s.Length / 4] / Math.Max(1, used));
        }
        return (pow, noise);
    }

    /// <summary>
    /// Frequenze dove lo spettro medio del periodo, su una larghezza di 4 toni, sale sul rumore: trova i segnali deboli
    /// meglio del solo Costas perché usa l'energia di tutti i 103 simboli. L'istante si cerca poi in coerenza.
    /// </summary>
    private static IEnumerable<double> SpectrumPeaks(float[][] pow, double[] noise, double lowHz, double highHz)
    {
        var s = new double[2 * Sym];
        int used = 0;
        foreach (var p in pow)
        {
            if (p[0] <= 0) continue;
            used++;
            for (int k = 0; k < s.Length; k++) s[k] += p[k];
        }
        if (used == 0) return [];
        for (int k = 0; k < s.Length; k++) s[k] /= used * noise[k];
        var w = new double[2 * Sym];
        for (int k = 0; k < w.Length - 6; k++) w[k] = (s[k] + s[k + 1] + s[k + 2] + s[k + 3] + s[k + 4] + s[k + 5] + s[k + 6]) / 7;
        return Enumerable.Range(1, w.Length - 8)
            .Where(k => BinHz(k) >= lowHz && BinHz(k) <= highHz && w[k] > 1.10 && w[k] >= w[k - 1] && w[k] >= w[k + 1])
            .OrderByDescending(k => w[k]).Take(40).Select(BinHz).ToList();
    }

    private static double BinHz(int k) => CenterHz + (k - Sym) * Ft4Codec.ToneHz / 2;

    /// <summary>
    /// Punti (frequenza, campione d'inizio) dove i 16 simboli di Costas portano l'energia nel tono atteso: la misura è
    /// la frazione sul totale dei 4 toni (0,25 sul rumore), che non dipende dal livello.
    /// </summary>
    private static List<(double F, double T)> Candidates(float[][] pow, double start, double lowHz, double highHz, double minDt, double maxDt)
    {
        const int hop = Sym / 4;
        int t0 = (int)Math.Ceiling((start + minDt * Rate) / hop), t1 = (int)((start + maxDt * Rate) / hop);
        var list = new List<(double S, int K, int T)>();
        for (int k = 0; k < 2 * Sym - 6; k++)
        {
            double f = BinHz(k);
            if (f < lowHz || f > highHz) continue;
            var sc = new double[Math.Max(0, t1 - t0 + 1)];
            for (int t = t0; t <= t1; t++)
            {
                double s = 0;
                int m = 0;
                for (int g = 0; g < 4; g++)
                    for (int j = 0; j < 4; j++)
                    {
                        int i = t + 4 * (1 + 33 * g + j);
                        if (i < 0 || i >= pow.Length) continue;
                        var p = pow[i];
                        double sum = p[k] + p[k + 2] + p[k + 4] + p[k + 6];
                        if (sum <= 0) continue;
                        s += p[k + 2 * Ft4Codec.Costas[g][j]] / sum;
                        m++;
                    }
                sc[t - t0] = m >= 12 ? s / m : 0;
            }
            // i due tempi migliori (non adiacenti) di ogni frequenza
            for (int r = 0; r < 2; r++)
            {
                int b = Array.IndexOf(sc, sc.DefaultIfEmpty(0).Max());
                if (b < 0 || sc[b] < 0.46) break;
                list.Add((sc[b], k, b + t0));
                for (int j = Math.Max(0, b - 3); j <= Math.Min(sc.Length - 1, b + 3); j++) sc[j] = 0;
            }
        }
        var keep = new List<(double S, int K, int T)>();
        foreach (var c in list.OrderByDescending(c => c.S))
        {
            if (keep.Any(o => Math.Abs(o.K - c.K) <= 1 && Math.Abs(o.T - c.T) <= 2)) continue;
            keep.Add(c);
            if (keep.Count >= 40) break;
        }
        return keep.Select(c => (BinHz(c.K), (double)c.T * hop)).ToList();
    }

    private static (Ft4Result R, int[] Tones)? Try(Complex[] spec, double[] noise, double f0, double t0, double minDt, double maxDt, double start, FtxMessage messages,
                                                      sbyte[][] known, double maxDistance)
    {
        // banda base del solo segnale: 8192 righe attorno a f0, a 1/8 della velocità (32 campioni per simbolo)
        const double bin = Rate / BigN;
        var y = new Complex[SmallN];
        int k0 = (int)Math.Round((f0 - CenterHz) / bin);
        double fc = CenterHz + k0 * bin;
        for (int k = (int)(-60 / bin); k <= (int)(122 / bin); k++)
        {
            double hz = k * bin, w = Math.Clamp(Math.Min(hz + 60, 122 - hz) / 20, 0, 1);
            y[k & (SmallN - 1)] = Complex.Conjugate(spec[(k0 + k) & (BigN - 1)]) * w;
        }
        Small.Transform(y);
        for (int i = 0; i < y.Length; i++) y[i] = Complex.Conjugate(y[i]) / BigN;

        if (!double.IsNaN(t0))
        {
            int tm = (int)Math.Round(t0 / 8);
            return Demodulate(y, noise, fc, Sync(y, -7.5, 7.5, tm - 12, tm + 12, 1)[0], start, messages, known, maxDistance);
        }
        foreach (var s in Sync(y, -18, 18, (int)((start + minDt * Rate) / 8), (int)((start + maxDt * Rate) / 8), 3))
            if (Demodulate(y, noise, fc, s, start, messages, known, maxDistance) is { } hit) return hit;
        return null;
    }

    /// <summary>
    /// Sincronismo fine: i 4 simboli di ogni Costas si sommano in coerenza (banda 5 Hz), i 4 gruppi in ampiezza, così una
    /// deriva di qualche Hz nel periodo non conta. Restituisce i <paramref name="count"/> istanti migliori, distinti.
    /// </summary>
    private static List<(double F, int T)> Sync(Complex[] y, double f1, double f2, int a, int b, int count)
    {
        double Score((double[] Re, double[] Im)[] refs, int t)
        {
            double s = 0;
            for (int g = 0; g < 4; g++)
            {
                int o = t + SSym * (1 + 33 * g);
                if (o < 0 || o + 4 * SSym > SmallN) continue;
                var (rr, ri) = refs[g];
                double re = 0, im = 0;
                for (int i = 0; i < rr.Length; i++)
                {
                    var v = y[o + i];
                    re += v.Real * rr[i] - v.Imaginary * ri[i];
                    im += v.Real * ri[i] + v.Imaginary * rr[i];
                }
                s += Math.Sqrt(re * re + im * im);
            }
            return s;
        }
        const int st = 4;
        var best = new (double S, double F)[(b - a) / st + 1];
        for (double df = f1; df <= f2 + 1e-9; df += 2)
        {
            var refs = SyncRefs(df);
            for (int i = 0; i < best.Length; i++)
            {
                double s = Score(refs, a + i * st);
                if (s > best[i].S) best[i] = (s, df);
            }
        }
        var res = new List<(double, int)>();
        for (int n = 0; n < count; n++)
        {
            int m = 0;
            for (int i = 1; i < best.Length; i++) if (best[i].S > best[m].S) m = i;
            var (top, f) = best[m];
            if (n > 0 && top <= 0) break;
            int t = a + m * st, bt = t;
            double bf = f, bs = -1;
            for (double df = f - 1.5; df <= f + 1.5 + 1e-9; df += 0.5)
            {
                var refs = SyncRefs(df);
                for (int k = t - 3; k <= t + 3; k++)
                {
                    double s = Score(refs, k);
                    if (s > bs) (bs, bf, bt) = (s, df, k);
                }
            }
            res.Add((bf, bt));
            for (int i = Math.Max(0, m - 4); i <= Math.Min(best.Length - 1, m + 4); i++) best[i].S = 0;
        }
        return res;
    }

    private static (Ft4Result R, int[] Tones)? Demodulate(Complex[] y, double[] noise, double fc, (double F, int T) sync, double start,
                                                          FtxMessage messages, sbyte[][] known, double maxDistance)
    {
        var (bestF, bestT) = sync;
        // ampiezza complessa dei 4 toni in ogni simbolo
        var cs = new Complex[Ft4Codec.Symbols, 4];
        for (int s = 0; s < Ft4Codec.Symbols; s++)
        {
            int o = bestT + SSym * (1 + s);
            if (o < 0 || o + SSym > SmallN) continue;
            for (int m = 0; m < 4; m++)
            {
                double w = -2 * Math.PI * (bestF + m * Ft4Codec.ToneHz) / (Rate / 8);
                Complex rot = Complex.FromPolarCoordinates(1, w), p = Complex.FromPolarCoordinates(1, w * (o - bestT)), a = 0;
                for (int i = 0; i < SSym; i++) { a += y[o + i] * p; p *= rot; }
                cs[s, m] = a / SSym;
            }
        }
        int hard = 0;
        for (int g = 0; g < 4; g++)
            for (int j = 0; j < 4; j++)
            {
                int bm = 0;
                for (int m = 1; m < 4; m++) if (cs[33 * g + j, m].Magnitude > cs[33 * g + j, bm].Magnitude) bm = m;
                if (bm == Ft4Codec.Costas[g][j]) hard++;
            }
        if (hard < 7) return null;                                  // sul rumore in media 4 su 16

        // affidabilità dei bit su 1, 2 e 4 simboli insieme (più sono, più conta la coerenza di fase)
        var l1 = SoftBits(cs, 1);
        var l2 = SoftBits(cs, 2);
        var l4 = SoftBits(cs, 4);
        var mix = new double[l1.Length];
        for (int i = 0; i < mix.Length; i++) mix[i] = (l1[i] + l2[i] + l4[i]) / 3;
        byte[]? code = null;
        foreach (var llr in new[] { l4, mix, l2, l1 })
            if ((code = Ft4Codec.Decode(llr)) is not null) break;
        if (code is null && hard >= 8)
        {
            foreach (var llr in new[] { l4, mix })
            {
                code = Ft4Codec.DecodeOrdered(llr, out double dist);
                if (code is not null && dist <= maxDistance) break;
                code = null;
            }
        }
        if (code is null && hard >= 8)
            foreach (var k in known)
            {
                var ap = (double[])l4.Clone();
                for (int i = 0; i < k.Length; i++) if (k[i] >= 0) ap[i] = (k[i] ^ Ft4Codec.MaskBit(i)) != 0 ? 20 : -20;
                if ((code = Ft4Codec.Decode(ap)) is not null) break;
            }
        if (code is not null)
        {
            var msg = Ft4Codec.Message(code);
            if (messages.Unpack(msg) is not { } text) return null;
            var tones = Ft4Codec.TonesOf(code);
            double sig = 0;
            for (int s = 0; s < tones.Length; s++) sig += Math.Pow(cs[s, tones[s]].Magnitude, 2);
            sig /= tones.Length;
            double fHz = fc + bestF;
            int nb = Math.Clamp((int)Math.Round((fHz + 31 - CenterHz) * 2 / Ft4Codec.ToneHz) + Sym, 0, noise.Length - 1);
            double snr = Math.Max(1e-3, sig / noise[nb] - 1) * Ft4Codec.ToneHz / 2500;
            return (new Ft4Result(msg, text, 10 * Math.Log10(snr), (bestT * 8.0 - start) / Rate, fHz), tones);
        }
        return null;
    }

    private static (double[] Re, double[] Im)[] SyncRefs(double df)
    {
        var refs = new (double[] Re, double[] Im)[4];
        for (int g = 0; g < 4; g++)
        {
            var (re, im) = refs[g] = (new double[4 * SSym], new double[4 * SSym]);
            double ph = 0;
            for (int i = 0; i < re.Length; i++)
            {
                (im[i], re[i]) = Math.SinCos(-ph);
                ph += 2 * Math.PI * (df + Ft4Codec.Costas[g][i / SSym] * Ft4Codec.ToneHz) / (Rate / 8);
            }
        }
        return refs;
    }

    /// <summary>
    /// Per ogni bit: la migliore ampiezza coerente fra le sequenze di <paramref name="n"/> simboli con quel bit a 1, meno la
    /// migliore con il bit a 0. L'indice di modulazione è 1: ogni simbolo riparte con la stessa fase in ogni tono, quindi
    /// le ampiezze complesse si sommano direttamente.
    /// </summary>
    private static double[] SoftBits(Complex[,] cs, int n)
    {
        var llr = new double[Ft4Codec.CodeBits];
        Span<double> one = stackalloc double[8], zero = stackalloc double[8];
        int d = 0;
        for (int block = 0; block < 3; block++)
            for (int s = 0; s < 29;)
            {
                int m = Math.Min(n, 29 - s), first = 33 * block + 4 + s, nb = 2 * m;
                if (m == 3) m = 2;
                nb = 2 * m;
                one.Fill(double.MinValue);
                zero.Fill(double.MinValue);
                for (int v = 0; v < 1 << nb; v++)
                {
                    Complex a = 0;
                    for (int j = 0; j < m; j++) a += cs[first + j, Ft4Codec.Gray[v >> (nb - 2 - 2 * j) & 3]];
                    double mag = a.Magnitude;
                    for (int b = 0; b < nb; b++)
                        if ((v >> (nb - 1 - b) & 1) != 0) one[b] = Math.Max(one[b], mag);
                        else zero[b] = Math.Max(zero[b], mag);
                }
                for (int b = 0; b < nb; b++) llr[d++] = one[b] - zero[b];
                s += m;
            }
        double rms = Math.Sqrt(llr.Sum(v => v * v) / llr.Length);
        if (rms > 0) for (int i = 0; i < llr.Length; i++) llr[i] *= 4 / rms;
        return llr;
    }

    /// <summary>Toglie dalla finestra un segnale decodificato: ampiezza e fase si stimano con una media mobile di circa 0,2 s.</summary>
    private static void Subtract(Complex[] x, int[] tones, double f0, double t0)
    {
        var (ph, am) = Ft4Codec.Waveform(tones, f0 - CenterHz, Rate);
        int o = (int)Math.Round(t0), n = ph.Length;
        var c = new Complex[n];
        var w = new double[n];
        for (int i = 0; i < n; i++)
        {
            int k = o + i;
            if (k < 0 || k >= x.Length) continue;
            c[i] = x[k] * Complex.FromPolarCoordinates(am[i], -ph[i]);
            w[i] = am[i] * am[i];
        }
        for (int r = 0; r < 2; r++) { c = Box(c, 512); w = Box(w.Select(v => (Complex)v).ToArray(), 512).Select(v => v.Real).ToArray(); }
        for (int i = 0; i < n; i++)
        {
            int k = o + i;
            if (k < 0 || k >= x.Length || w[i] < 1e-6) continue;
            x[k] -= c[i] / w[i] * Complex.FromPolarCoordinates(am[i], ph[i]);
        }
    }

    private static Complex[] Box(Complex[] v, int len)
    {
        var r = new Complex[v.Length];
        Complex s = 0;
        int h = len / 2;
        for (int i = -h; i < v.Length; i++)
        {
            if (i + h < v.Length) s += v[i + h];
            if (i - h - 1 >= 0) s -= v[i - h - 1];
            if (i >= 0) r[i] = s;
        }
        return r;
    }
}

/// <summary>
/// Decoder FT4: periodi di 7,5 s allineati all'orologio UTC del PC (deve essere giusto entro circa mezzo secondo).
/// Banda audio 100–2900 Hz: dalla scheda audio, oppure dal canale complesso dell'SDR sopra il cursore (USB) o sotto
/// (LSB). Ogni periodo si decodifica 6,8 s dopo il suo inizio, su un altro thread.
/// </summary>
public sealed class Ft4Decoder : IAudioDecoder, IIqDecoder
{
    private const double Before = 0.7, After = 6.8, Early = 6.05;                 // finestra attorno all'inizio del periodo (s)
    private const int Ring = 65536, RowFft = 2048, RowHop = 640;    // 12,3 s; cascata a 8,3 righe/s
    /// <summary>Estremi audio (Hz) delle righe della cascata.</summary>
    public const double WaterfallHz = 3000;

    private readonly Resampler _res;
    private readonly FrequencyShifter _mix;
    private readonly Complex[] _ring = new Complex[Ring];
    private readonly Fft _fft = new(RowFft);
    private readonly Complex[] _row = new Complex[RowFft];
    private readonly double[] _win = new double[RowFft];
    private readonly FtxMessage _messages = new();
    private readonly object _decodeLock = new();
    private string _myCall = "";
    private float[] _work = [];
    private long _count;                                            // campioni entrati nell'anello
    private int _sinceRow;
    private double _tail = double.NaN;                              // ora (s dall'epoca) dell'ultimo campione
    private long _slot = long.MinValue, _earlySlot = long.MinValue;
    private volatile bool _lsb;
    private (Complex[] X, double Start, DateTime Utc)? _lastWindow;

    public string Name => DecoderCatalog.Ft4;
    public double SampleRate { get; }
    public DecoderStats Stats { get; } = new();
    public event Action<DecodedFrame>? Frame;
    /// <summary>Fine della decodifica di un periodo: inizio del periodo e messaggi trovati (anche zero).</summary>
    public event Action<DateTime, int>? SlotDone;
    /// <summary>Riga della cascata (dB), da 0 a <see cref="WaterfallHz"/> Hz audio.</summary>
    public event Action<float[]>? Row;
    /// <summary>
    /// Anche una prima decodifica 6,05 s dopo l'inizio del periodo (ritardi fino a mezzo secondo), per avere il messaggio
    /// prima che cominci il periodo seguente: serve per rispondere. Quella completa segue comunque.
    /// </summary>
    public bool EarlyDecode { get; set; }
    /// <summary>Orologio UTC (le prove ne mettono uno guidato dai campioni).</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;
    /// <summary>Decodifica nel thread dei campioni invece che a parte (per le prove).</summary>
    public bool Synchronous { get; set; }

    public Ft4Decoder(double sampleRate)
    {
        SampleRate = sampleRate;
        _res = new Resampler(sampleRate, Ft4Engine.Rate, 2600);
        _mix = new FrequencyShifter(sampleRate) { OffsetHz = Ft4Engine.CenterHz };
        for (int i = 0; i < RowFft; i++) _win[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (RowFft - 1));
    }

    /// <summary>Nominativo proprio: si riconosce anche quando arriva come hash.</summary>
    public void SetMyCall(string call) { lock (_decodeLock) { _myCall = call.Trim().ToUpperInvariant(); _messages.Remember(_myCall); } }

    /// <summary>LSB: la banda audio sta sotto il cursore, rovesciata. Negli altri modi sopra. Vale dal blocco successivo.</summary>
    public void SetIqMode(DemodMode mode) => _lsb = mode == DemodMode.Lsb;

    public void Process(ReadOnlySpan<float> audio)
    {
        if (_work.Length < 2 * audio.Length) _work = new float[2 * audio.Length];
        double acc = 0;
        for (int i = 0; i < audio.Length; i++)
        {
            _work[2 * i] = audio[i];
            _work[2 * i + 1] = 0;
            acc += audio[i] * audio[i];
        }
        if (audio.Length > 0) Stats.Level = (float)Math.Sqrt(acc / audio.Length);
        Feed(_work.AsSpan(0, 2 * audio.Length));
    }

    public void ProcessIq(ReadOnlySpan<float> iq)
    {
        if (_work.Length < iq.Length) _work = new float[iq.Length];
        var w = _work.AsSpan(0, iq.Length);
        iq.CopyTo(w);
        double acc = 0;
        foreach (float v in iq) acc += v * v;
        if (iq.Length > 1) Stats.Level = (float)Math.Sqrt(acc / (iq.Length / 2));
        if (_lsb) for (int i = 1; i < w.Length; i += 2) w[i] = -w[i];
        Feed(w);
    }

    private void Feed(Span<float> iq)
    {
        // ora dell'ultimo campione: avanza con i campioni e segue piano l'orologio, così la cadenza irregolare
        // dei blocchi non sposta l'inizio dei periodi
        double now = (Clock() - DateTime.UnixEpoch).TotalSeconds, dur = iq.Length / 2 / SampleRate;
        double t = _tail + dur;
        _tail = double.IsNaN(_tail) || Math.Abs(now - t) > 0.25 ? now : t + 0.02 * (now - t);

        _mix.Process(iq);
        foreach (var c in _res.Process(iq))
        {
            _ring[_count++ & (Ring - 1)] = c;
            if (++_sinceRow >= RowHop && _count >= RowFft) { _sinceRow = 0; MakeRow(); }
        }

        long early = (long)Math.Floor((_tail - Early) / Ft4Codec.SlotS);
        if (early != _earlySlot)
        {
            bool start = _earlySlot == long.MinValue;
            _earlySlot = early;
            if (EarlyDecode && !start)
            {
                var ew = Window(early);
                if (Synchronous) DecodeWindow(ew, false, false);
                else Task.Run(() => DecodeWindow(ew, false, false));
            }
        }
        long slot = (long)Math.Floor((_tail - After) / Ft4Codec.SlotS);
        if (slot == _slot) return;
        bool first = _slot == long.MinValue;
        _slot = slot;
        if (first) return;                                           // acceso a metà di un periodo già chiuso
        var w = Window(slot);
        _lastWindow = w;
        if (Synchronous) DecodeWindow(w, false, true);
        else Task.Run(() => DecodeWindow(w, false, true));
    }

    /// <summary>Copia dall'anello la finestra di un periodo; i campioni non ancora arrivati restano a zero.</summary>
    private (Complex[] X, double Start, DateTime Utc) Window(long slot)
    {
        double begin = slot * Ft4Codec.SlotS;
        int n = (int)((Before + After) * Ft4Engine.Rate);
        // campione d'anello che corrisponde all'inizio della finestra
        long i0 = _count - (long)Math.Round((_tail - (begin - Before)) * Ft4Engine.Rate);
        var x = new Complex[n];
        for (int i = 0; i < n; i++)
        {
            long k = i0 + i;
            if (k >= 0 && k < _count && k >= _count - Ring) x[i] = _ring[k & (Ring - 1)];
        }
        return (x, (Before + 0.5) * Ft4Engine.Rate, DateTime.UnixEpoch.AddSeconds(begin));
    }

    /// <summary>Ridecodifica l'ultimo periodo completo (tasto DECODE); escono solo i messaggi non ancora visti.</summary>
    public void DecodeAgain() => Task.Run(() => { if (_lastWindow is { } w) DecodeWindow(w, true, true); });

    /// <summary>Dimentica i messaggi già usciti: <see cref="DecodeAgain"/> li ripete tutti (schermo cancellato).</summary>
    public void Forget() => _forget = true;

    private volatile bool _forget;
    private readonly HashSet<(DateTime, string)> _seen = [];

    private void DecodeWindow((Complex[] X, double Start, DateTime Utc) w, bool again, bool final)
    {
        lock (_decodeLock)
        {
            var list = Ft4Engine.Decode(w.X, w.Start, _messages, passes: again ? 5 : final ? 3 : 1, myCall: _myCall);
            if (_forget) { _forget = false; _seen.Clear(); }
            _seen.RemoveWhere(s => (w.Utc - s.Item1).TotalSeconds > 60);
            if (final) Stats.Locked = list.Count > 0;
            foreach (var r in list.OrderBy(r => r.FreqHz))
            {
                if (!_seen.Add((w.Utc, r.Text))) continue;
                Stats.Good(DateTime.UtcNow);
                Frame?.Invoke(new DecodedFrame(w.Utc, true, DecoderCatalog.Ft4, FtxMessage.Pack(r.Bits), r.Text, r.SnrDb) { Dt = r.Dt, FreqHz = r.FreqHz });
            }
            if (final) SlotDone?.Invoke(w.Utc, list.Count);
        }
    }

    private void MakeRow()
    {
        if (Row is not { } h) return;
        for (int i = 0; i < RowFft; i++) _row[i] = _ring[(_count - RowFft + i) & (Ring - 1)] * _win[i];
        _fft.Transform(_row);
        int half = (int)(WaterfallHz / 2 / (Ft4Engine.Rate / RowFft));
        var db = new float[2 * half];
        for (int k = -half; k < half; k++)
        {
            var v = _row[k & (RowFft - 1)];
            db[k + half] = (float)(10 * Math.Log10(v.Real * v.Real + v.Imaginary * v.Imaginary + 1e-20));
        }
        h(db);
    }

    /// <summary>Ricampionatore complesso a rapporto qualsiasi: FIR a seno cardinale con 128 fasi tabulate.</summary>
    private sealed class Resampler
    {
        private const int Phases = 128;
        private readonly int _taps;
        private readonly float[][] _h;
        private readonly double _step;
        private readonly float[] _i, _q;
        private readonly List<Complex> _out = [];
        private int _pos;
        private double _next;

        public Resampler(double fsIn, double fsOut, double cutHz)
        {
            _step = fsIn / fsOut;
            _taps = (int)Math.Ceiling(fsIn / 2300 * 4.6) | 1;        // Blackman: da ±1500 a ±3800 Hz
            _h = new float[Phases + 1][];
            for (int p = 0; p <= Phases; p++)
            {
                _h[p] = new float[_taps];
                double sum = 0;
                for (int k = 0; k < _taps; k++)
                {
                    double t = k - (_taps - 1) / 2.0 + (double)p / Phases - 0.5, u = (t / _taps) + 0.5;
                    double s = Math.Abs(t) < 1e-9 ? 1 : Math.Sin(2 * Math.PI * cutHz / fsIn * t) / (2 * Math.PI * cutHz / fsIn * t);
                    double w = u is <= 0 or >= 1 ? 0 : 0.42 - 0.5 * Math.Cos(2 * Math.PI * u) + 0.08 * Math.Cos(4 * Math.PI * u);
                    _h[p][k] = (float)(s * w);
                    sum += s * w;
                }
                for (int k = 0; k < _taps; k++) _h[p][k] /= (float)sum;
            }
            _i = new float[2 * _taps];
            _q = new float[2 * _taps];
        }

        public List<Complex> Process(ReadOnlySpan<float> iq)
        {
            _out.Clear();
            for (int k = 0; k + 1 < iq.Length; k += 2)
            {
                _i[_pos] = _i[_pos + _taps] = iq[k];
                _q[_pos] = _q[_pos + _taps] = iq[k + 1];
                if (++_pos == _taps) _pos = 0;
                // _next: campioni d'ingresso che mancano al prossimo campione d'uscita
                _next -= 1;
                while (_next <= 0)
                {
                    var h = new ReadOnlySpan<float>(_h[Math.Clamp((int)Math.Round(-_next * Phases), 0, Phases)]);
                    // l'uscita cade (−_next) campioni prima dell'ultimo entrato: la fase p sposta il centro del filtro indietro di p/128
                    _out.Add(new Complex(System.Numerics.Tensors.TensorPrimitives.Dot(h, new ReadOnlySpan<float>(_i, _pos, _taps)),
                                         System.Numerics.Tensors.TensorPrimitives.Dot(h, new ReadOnlySpan<float>(_q, _pos, _taps))));
                    _next += _step;
                }
            }
            return _out;
        }
    }
}
