// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;

namespace GroundSat.Core.Decoders;

/// <summary>Immagine SSTV in ricezione o ricevuta (RGB, 3 byte per pixel).</summary>
public sealed class SstvImage(SstvMode mode, DateTime startUtc)
{
    public SstvMode Mode { get; } = mode;
    public int Width => Mode.Width;
    public int Height => Mode.Height;
    public byte[] Rgb { get; } = new byte[3 * mode.Width * mode.Height];
    public DateTime StartUtc { get; } = startUtc;
    private int _rows, _version;
    /// <summary>Righe d'immagine già disegnate (dall'alto).</summary>
    public int Rows { get => Volatile.Read(ref _rows); internal set => Volatile.Write(ref _rows, value); }
    /// <summary>Cresce a ogni modifica: l'interfaccia ridisegna quando cambia.</summary>
    public int Version => Volatile.Read(ref _version);
    internal void Touch() => Interlocked.Increment(ref _version);
    public bool Done { get; internal set; }
}

/// <summary>Da quale discriminatore si leggono i pixel.</summary>
public enum SstvFilter
{
    /// <summary>Dall'SNR video misurato all'inizio dell'immagine (sotto 28 dB lo stretto).</summary>
    Auto,
    /// <summary>±1500 Hz: tutto il dettaglio, per segnali forti.</summary>
    Wide,
    /// <summary>±1000 Hz: 3,5 dB di rumore in meno, un po' meno dettaglio.</summary>
    Narrow,
}

/// <summary>Decoder che produce un'immagine (l'interfaccia la mostra mentre arriva).</summary>
public interface IImageSource
{
    /// <summary>L'immagine in ricezione, o l'ultima ricevuta; null prima della prima.</summary>
    SstvImage? Image { get; }
}

/// <summary>
/// Decoder SSTV, scritto da zero. L'audio (uscita del discriminatore FM o della radio in FM/USB) si porta in
/// banda base attorno a 1700 Hz, si decima a circa 12 kHz, si filtra a ±1500 Hz e un discriminatore a
/// quadratura ne dà la frequenza istantanea, campione per campione. Su questa:
/// <list type="bullet">
/// <item>il VIS (leader a 1900 Hz, start e stop a 1200 Hz, 7 bit a 1100/1300 Hz con parità pari) dice il modo
/// e dove comincia l'immagine;</item>
/// <item>per ogni riga si cerca il fronte del sincronismo a 1200 Hz attorno a dove è atteso; una retta ai
/// minimi quadrati (con gli scarti oltre 3 ms tolti) sulle posizioni trovate dà fase e periodo reali delle
/// righe, cioè corregge l'inclinazione dovuta al clock del trasmettitore, e copre i sincronismi persi nel
/// rumore;</item>
/// <item>ogni pixel è la media della frequenza nel suo intervallo (somme cumulative, a costo costante);</item>
/// <item>finita l'immagine, la si ridisegna tutta con la retta finale e la si pubblica in PNG.</item>
/// </list>
/// Senza sincronismi per 20 righe (segnale perso) l'immagine si chiude con le righe ricevute.
/// Con un modo scelto a mano (<see cref="ForcedMode"/>) l'immagine parte anche senza VIS: bastano 4
/// sincronismi consecutivi alla cadenza di riga di quel modo, come quando si aggancia una trasmissione già
/// cominciata.
/// </summary>
public sealed class SstvDecoder : IAudioDecoder, IImageSource, IScopeSource
{
    /// <summary>Semibande dei due discriminatori: largo (dettaglio) e stretto (segnali deboli).</summary>
    private const double WideHz = 1500, NarrowHz = 1000;
    /// <summary>Sotto questo SNR video (misurato sul leader del VIS) l'immagine si legge dal discriminatore stretto.</summary>
    internal const double NarrowBelowDb = 28;
    private const double Center = 1700, Fs2Target = 12000;

    private readonly double _fs, _fs2;
    private readonly FrequencyShifter _mix;
    private readonly Decimator _dec;
    private readonly Discriminator _wide, _narrow;
    private float[] _work = [], _out = [];

    // frequenza istantanea: somme cumulative (indice assoluto del campione − _base) di f, f² e di f < 1350 Hz
    // dal discriminatore largo, e di f da quello stretto
    private readonly List<double> _cf = [0], _cf2 = [0], _cs = [0], _cfn = [0];
    private bool _autoNarrow;                                      // Auto: segnale debole, pixel dallo stretto
    private List<double> Pix => Filter == SstvFilter.Narrow || (Filter == SstvFilter.Auto && _autoNarrow) ? _cfn : _cf;
    private int _syncTick;
    private long _syncStartAfter;                                  // la partenza sui sincronismi guarda solo dopo
    private volatile bool _finishReq;
    private long _base;
    private long N => _base + _cf.Count - 1;                     // campioni elaborati
    private readonly float[] _scope = new float[1024];
    private int _spos, _sdiv;
    private int _visTick;
    private long _visRun0 = -1, _visRun1 = -1;
    private int _visCode;

    // immagine in corso
    private SstvImage? _img;
    private SstvMode? _mode;
    private double _a, _b;                                        // fronte del sincronismo della riga k: _a + _b·k
    private readonly List<(int K, double Pos)> _syncs = [];
    private int _next;                                             // prossima riga trasmessa da disegnare
    private int _lastFound;
    private float[][] _ch = [];                                    // canali grezzi della riga corrente
    private readonly List<(float[]? Cr, float[]? Cb)> _chroma = [];  // Robot 36: crominanza di ogni riga
    private double _imgStart;
    private double _noiseAcc;
    private int _noiseN;

    public string Name { get; }
    public double SampleRate => _fs;
    public DecoderStats Stats { get; } = new();
    public event Action<DecodedFrame>? Frame;
    public SstvImage? Image { get; private set; }
    /// <summary>SNR video stimato sul leader dell'ultimo VIS (dB): escursione nero-bianco sul rumore di frequenza.</summary>
    public double VisSnrDb { get; private set; } = double.NaN;

    /// <summary>
    /// Modo scelto a mano (null: solo dal VIS). Con un modo scelto l'immagine parte anche senza VIS, su 4
    /// sincronismi consecutivi alla cadenza di riga del modo; un VIS ricevuto vale comunque.
    /// </summary>
    public SstvMode? ForcedMode { get; set; }
    /// <summary>Da quale discriminatore si leggono i pixel; si può cambiare anche a immagine in corso.</summary>
    public SstvFilter Filter { get; set; }
    /// <summary>Correzione automatica dell'inclinazione (periodo di riga dai sincronismi); spenta, periodo nominale.</summary>
    public bool AutoSlant { get; set; } = true;
    /// <summary>Chiude subito l'immagine in corso e la pubblica (se ha almeno 16 righe).</summary>
    public void RequestFinish() => _finishReq = true;

    public SstvDecoder(double sampleRate, string name = DecoderCatalog.Sstv)
    {
        _fs = sampleRate;
        Name = name;
        int factor = Math.Max(1, (int)Math.Round(sampleRate / Fs2Target));
        _fs2 = sampleRate / factor;
        _dec = new Decimator(factor);
        _mix = new FrequencyShifter(sampleRate) { OffsetHz = Center };
        // stessa lunghezza (stesso ritardo) per i due filtri: i pixel dell'uno cadono dove i sincronismi dell'altro
        int n = ((int)(_fs2 / NarrowHz * 3)) | 1;
        _wide = new Discriminator(Decimator.LowPass(n, WideHz / _fs2), _fs2);
        _narrow = new Discriminator(Decimator.LowPass(n, NarrowHz / _fs2), _fs2);
    }

    /// <summary>Passa-basso complesso e discriminatore a quadratura (arg z[n]·z*[n−1]), in Hz.</summary>
    private sealed class Discriminator(float[] taps, double fs)
    {
        private readonly float[] _hi = new float[2 * taps.Length], _hq = new float[2 * taps.Length];
        private int _pos;
        private float _pi, _pq;

        public double Next(float zi, float zq)
        {
            int n = taps.Length;
            _hi[_pos] = _hi[_pos + n] = zi;
            _hq[_pos] = _hq[_pos + n] = zq;
            if (++_pos == n) _pos = 0;
            float i = System.Numerics.Tensors.TensorPrimitives.Dot(taps, new ReadOnlySpan<float>(_hi, _pos, n));
            float q = System.Numerics.Tensors.TensorPrimitives.Dot(taps, new ReadOnlySpan<float>(_hq, _pos, n));
            double d = Math.Atan2(q * _pi - i * _pq, i * _pi + q * _pq);
            _pi = i;
            _pq = q;
            return d * fs / (2 * Math.PI);
        }
    }

    private double Ms(double ms) => ms * _fs2 / 1000;

    public void Process(ReadOnlySpan<float> audio)
    {
        if (_work.Length < 2 * audio.Length) _work = new float[2 * audio.Length];
        var w = _work.AsSpan(0, 2 * audio.Length);
        float acc = 0;
        for (int k = 0; k < audio.Length; k++)
        {
            w[2 * k] = audio[k];
            w[2 * k + 1] = 0;
            acc += audio[k] * audio[k];
        }
        if (audio.Length > 0) Stats.Level = MathF.Sqrt(acc / audio.Length);
        _mix.Process(w);
        int need = audio.Length / _dec.Factor + 2;
        if (_out.Length < 2 * need) _out = new float[2 * need];
        int m = _dec.Process(w, _out);
        for (int k = 0; k < m; k++)
            Sample(Center + _wide.Next(_out[2 * k], _out[2 * k + 1]), Center + _narrow.Next(_out[2 * k], _out[2 * k + 1]));
        Stats.Locked = _img is not null;
    }

    private void Sample(double f, double fn)
    {
        // i salti del discriminatore nel rumore non pesano troppo nelle medie
        f = Math.Clamp(f, 900, 2700);
        _cfn.Add(_cfn[^1] + Math.Clamp(fn, 900, 2700));
        _cf.Add(_cf[^1] + f);
        _cf2.Add(_cf2[^1] + f * f);
        _cs.Add(_cs[^1] + (f < 1350 ? 1 : 0));
        if (++_sdiv >= 6)
        {
            _sdiv = 0;
            _scope[_spos] = (float)((f - Center) / 1200);
            _spos = (_spos + 1) & (_scope.Length - 1);
        }
        if (_finishReq)
        {
            _finishReq = false;
            if (_img is not null)
            {
                // il resto della stessa trasmissione non deve riaprire un'immagine sui sincronismi (modo scelto a
                // mano): la partenza sui sincronismi riprende dopo la sua fine prevista (un VIS vale subito)
                var m = _mode!;
                double rest = Ms((m.Lines - _next + 2) * m.LineMs);
                Finish();
                _syncStartAfter = N + (long)rest;
            }
        }
        if (++_visTick >= (int)Ms(1)) { _visTick = 0; CheckVis(); }
        if (_img is not null) Lines();
        else
        {
            var fm = ForcedMode;
            if (fm is not null && ++_syncTick >= (int)Ms(50)) { _syncTick = 0; CheckSyncStart(fm); }
            if (_cf.Count > Ms(20000)) Trim((long)Ms(3000 + (fm is null ? 0 : 5 * fm.LineMs)));
        }
    }

    /// <summary>Tiene solo gli ultimi <paramref name="keep"/> campioni (fra un'immagine e l'altra).</summary>
    private void Trim(long keep)
    {
        int drop = (int)(_cf.Count - 1 - keep);
        if (drop <= 0) return;
        _cf.RemoveRange(0, drop);
        _cf2.RemoveRange(0, drop);
        _cs.RemoveRange(0, drop);
        _cfn.RemoveRange(0, drop);
        _base += drop;
    }

    // ---- medie su intervalli (indici assoluti, frazionari)

    private double Cum(List<double> c, double t)
    {
        double x = t - _base;
        int i = (int)Math.Floor(x);
        if (i < 0) return c[0];
        if (i >= c.Count - 1) return c[^1];
        return c[i] + (x - i) * (c[i + 1] - c[i]);
    }

    private double Mean(List<double> c, double t0, double t1) => t1 - t0 < 1e-9 ? double.NaN : (Cum(c, t1) - Cum(c, t0)) / (t1 - t0);

    private (double Mean, double Std) Stat(double t0, double t1)
    {
        double m = Mean(_cf, t0, t1), m2 = Mean(_cf2, t0, t1);
        return (m, Math.Sqrt(Math.Max(0, m2 - m * m)));
    }

    // ---- VIS

    /// <summary>
    /// Ogni millisecondo: c'è un VIS il cui bit di start è cominciato 300 ms fa? La corsa di posizioni che
    /// soddisfano tutte le condizioni dà, al centro, l'istante giusto.
    /// </summary>
    private void CheckVis()
    {
        long t0 = N - (long)Ms(300);
        if (t0 - Ms(270) < _base) return;
        int code = VisAt(t0);
        if (code >= 0 && (_visRun0 < 0 || code == _visCode))
        {
            if (_visRun0 < 0) { _visRun0 = t0; _visCode = code; }
            _visRun1 = t0;
            return;
        }
        if (_visRun0 >= 0)
        {
            double start = (_visRun0 + _visRun1) / 2.0;
            int c = _visCode;
            _visRun0 = _visRun1 = -1;
            if (SstvModes.ByVis(c) is { } mode) Begin(mode, start + Ms(300));
        }
    }

    /// <summary>Codice VIS (0…127) se lo start comincia in <paramref name="t0"/>, altrimenti −1.</summary>
    private int VisAt(double t0)
    {
        var lead = Stat(t0 - Ms(260), t0 - Ms(10));
        if (Math.Abs(lead.Mean - 1900) > 60 || lead.Std > 250) return -1;
        bool Tone(double from, double hz)
        {
            var s = Stat(t0 + Ms(from + 4), t0 + Ms(from + 26));
            return Math.Abs(s.Mean - hz) < 70 && s.Std < 300;
        }
        if (!Tone(0, 1200) || !Tone(270, 1200)) return -1;
        int code = 0, ones = 0;
        for (int b = 0; b < 8; b++)
        {
            var s = Stat(t0 + Ms(30 + 30 * b + 4), t0 + Ms(30 + 30 * b + 26));
            bool one;
            if (Math.Abs(s.Mean - 1100) < 70) one = true;
            else if (Math.Abs(s.Mean - 1300) < 70) one = false;
            else return -1;
            if (s.Std > 300) return -1;
            if (one) { ones++; if (b < 7) code |= 1 << b; }
        }
        return ones % 2 == 0 ? code : -1;
    }

    // ---- immagine

    private void Begin(SstvMode mode, double visEnd)
    {
        // rumore di frequenza sul secondo leader (1900 Hz): con un segnale debole i pixel dal discriminatore stretto
        var lead = Stat(visEnd - Ms(300 + 280), visEnd - Ms(300 + 20));
        Start(mode, visEnd, visEnd + Ms(mode.FirstSyncMs), 20 * Math.Log10(800 / Math.Max(lead.Std, 1e-3)));
    }

    /// <summary>
    /// Modo scelto a mano, nessuna immagine in corso: 4 sincronismi consecutivi alla cadenza di riga del modo,
    /// l'ultimo appena finito? Se sì l'immagine parte dal primo dei quattro (le righe prima sono perse).
    /// </summary>
    private void CheckSyncStart(SstvMode m)
    {
        const int K = 4;
        double line = Ms(m.LineMs), len = Ms(m.SyncMs), pre = Math.Min(len, Ms(5));
        double end = N - len - 2;                                   // ultimo fronte con il sincronismo tutto arrivato
        if (end - line - (K - 1) * line - pre < Math.Max(_base, _syncStartAfter)) return;
        double best = double.NegativeInfinity, bp = 0;
        for (double p = end - line; p <= end; p += 2)
        {
            double tot = 0;
            int k = 0;
            for (; k < K; k++)
            {
                double t = p - k * line, inside = Mean(_cs, t, t + len), sc = inside - Mean(_cs, t - pre, t);
                if (inside < 0.6 || sc < 0.35 || !Steady(t, len)) break;
                tot += sc;
            }
            if (k == K && tot > best) { best = tot; bp = p; }
        }
        if (double.IsNegativeInfinity(best)) return;
        // ogni fronte affinato da solo (±2 ms): il clock del trasmettitore li sposta un poco
        var pos = new List<double>();
        double noise = 0;
        for (int k = K - 1; k >= 0; k--)
        {
            double c = bp - k * line, sb = double.NegativeInfinity, sp = c;
            for (double p = c - Ms(2); p <= c + Ms(2); p += 1)
            {
                double sc = Mean(_cs, p, p + len) - Mean(_cs, p - pre, p);
                if (sc > sb) { sb = sc; sp = p; }
            }
            pos.Add(sp);
            var st = Stat(sp + len * 0.2, sp + len * 0.8);
            noise += st.Std * st.Std;
        }
        double sigma = Math.Sqrt(noise / K);
        Start(m, pos[0] - Ms(m.FirstSyncMs), pos[0], 20 * Math.Log10(800 / Math.Max(sigma, 1e-3)));
        for (int k = 0; k < K; k++) _syncs.Add((k, pos[k]));
        _lastFound = K - 1;
        _noiseAcc = noise;
        _noiseN = K;
        Fit();
    }

    /// <summary>Apre un'immagine: <paramref name="firstSync"/> è il fronte del sincronismo della riga 0.</summary>
    private void Start(SstvMode mode, double imgStart, double firstSync, double snrDb)
    {
        if (_img is not null) Finish();                            // un nuovo VIS chiude l'immagine in corso
        _mode = mode;
        _img = new SstvImage(mode, DateTime.UtcNow.AddSeconds(-(N - imgStart) / _fs2));
        _imgStart = imgStart;
        VisSnrDb = snrDb;
        _autoNarrow = VisSnrDb < NarrowBelowDb;
        Image = _img;
        _a = firstSync;
        _b = Ms(mode.LineMs);
        _syncs.Clear();
        _next = 0;
        _lastFound = 0;
        _chroma.Clear();
        _noiseAcc = 0;
        _noiseN = 0;
        _ch = Enumerable.Range(0, 4).Select(_ => new float[mode.Width]).ToArray();
        _img.Touch();
    }

    /// <summary>Disegna le righe trasmesse per cui sono arrivati tutti i campioni.</summary>
    private void Lines()
    {
        var m = _mode!;
        double end = m.Scans.Max(s => s.StartMs + s.Ms);
        while (_img is not null && _next < m.Lines)
        {
            double need = _a + _b * _next + Math.Max(Ms(end), Ms(m.SyncMs) + Ms(20)) * _b / Ms(m.LineMs) + Ms(2);
            if (N < need) return;
            FindSync(_next);
            Draw(_next);
            _next++;
            if (_next - _lastFound > 20 && _next > 20) { Finish(); return; }
        }
        if (_img is not null && _next >= m.Lines) Finish();
    }

    /// <summary>Cerca il fronte del sincronismo della riga <paramref name="k"/> e aggiorna la retta.</summary>
    private void FindSync(int k)
    {
        var m = _mode!;
        double exp = _a + _b * k, len = Ms(m.SyncMs);
        double win = Ms(_syncs.Count >= 6 ? 4 : 15);
        double best = double.NegativeInfinity, bp = 0;
        for (double p = exp - win; p <= exp + win; p += 1)
        {
            double inside = Mean(_cs, p, p + len), before = Mean(_cs, p - Math.Min(len, Ms(5)), p);
            double score = inside - before;
            if (score > best) { best = score; bp = p; }
        }
        double inS = Mean(_cs, bp, bp + len);
        if (inS < 0.6 || best < 0.35 || !Steady(bp, len)) return;
        // con la retta già agganciata, un fronte lontano più di 2 ms dal previsto è rumore
        if (_syncs.Count >= 6 && Math.Abs(bp - exp) > Ms(2)) return;
        // affinamento al campione frazionario: centro del tratto in cui il punteggio resta entro il 5 % del massimo
        double lo = bp, hi = bp;
        while (lo > bp - 3 && Mean(_cs, lo - 1, lo - 1 + len) - Mean(_cs, lo - 1 - Math.Min(len, Ms(5)), lo - 1) > best - 0.05) lo--;
        while (hi < bp + 3 && Mean(_cs, hi + 1, hi + 1 + len) - Mean(_cs, hi + 1 - Math.Min(len, Ms(5)), hi + 1) > best - 0.05) hi++;
        double pos = (lo + hi) / 2;
        _syncs.Add((k, pos));
        _lastFound = k;
        var st = Stat(pos + len * 0.2, pos + len * 0.8);
        _noiseAcc += st.Std * st.Std;
        _noiseN++;
        Fit();
    }

    /// <summary>
    /// Dentro il sincronismo la frequenza è ferma a 1200 Hz (scarto sotto 300 Hz): il rumore senza segnale,
    /// che il discriminatore sparge su tutta la banda, scende sotto 1350 Hz quasi metà del tempo ma non è fermo.
    /// </summary>
    private bool Steady(double p, double len)
    {
        var s = Stat(p + len * 0.15, p + len * 0.85);
        return s.Std < SyncMaxStdHz && Math.Abs(s.Mean - 1200) < 200;
    }

    internal const double SyncMaxStdHz = 300;

    /// <summary>Retta ai minimi quadrati sui fronti trovati; due passate, la seconda senza gli scarti oltre 3 ms.</summary>
    private void Fit()
    {
        var m = _mode!;
        if (_syncs.Count < 2) return;
        double nominal = Ms(m.LineMs);
        IEnumerable<(int K, double Pos)> pts = _syncs;
        for (int pass = 0; pass < 2; pass++)
        {
            var p = pts.ToList();
            if (p.Count < 2) return;
            double mk = p.Average(x => x.K), mp = p.Average(x => x.Pos);
            double sxx = p.Sum(x => (x.K - mk) * (x.K - mk));
            if (sxx < 1e-9) return;
            double b = p.Sum(x => (x.K - mk) * (x.Pos - mp)) / sxx;
            if (Math.Abs(b / nominal - 1) > 0.01 || !AutoSlant) b = nominal;   // più dell'1 %: non è un clock, sono errori
            double a = mp - b * mk;
            if (pass == 0)
            {
                double tol = Ms(3);
                var aa = a; var bb = b;
                pts = p.Where(x => Math.Abs(x.Pos - (aa + bb * x.K)) < tol).ToList();
                if (pts.Count() < 2) { _a = a; _b = b; return; }
            }
            else { _a = a; _b = b; }
        }
    }

    /// <summary>Livello medio di un canale fra t0 e t1 (campioni assoluti).</summary>
    private float Px(double t0, double t1)
    {
        if (t1 - t0 < 1) { double c = (t0 + t1) / 2; t0 = c - 0.5; t1 = c + 0.5; }
        return (float)SstvModes.Level(Mean(Pix, t0, t1));
    }

    /// <summary>Legge i canali della riga trasmessa <paramref name="k"/> e disegna le sue righe d'immagine.</summary>
    private void Draw(int k)
    {
        var m = _mode!;
        var img = _img!;
        double scale = _b / Ms(m.LineMs), s = _a + _b * k;
        foreach (var sc in m.Scans)
        {
            double t0 = s + Ms(sc.StartMs) * scale, px = Ms(sc.Ms) * scale / m.Width;
            var dst = _ch[sc.Channel];
            for (int x = 0; x < m.Width; x++) dst[x] = Px(t0 + x * px, t0 + (x + 1) * px);
        }
        int w = m.Width;
        void Put(int row, int x, (byte R, byte G, byte B) c)
        {
            int i = 3 * (row * w + x);
            img.Rgb[i] = c.R; img.Rgb[i + 1] = c.G; img.Rgb[i + 2] = c.B;
        }
        switch (m.Color)
        {
            case SstvColor.Rgb:
                for (int x = 0; x < w; x++) Put(k, x, (SstvModes.Clamp(_ch[0][x]), SstvModes.Clamp(_ch[1][x]), SstvModes.Clamp(_ch[2][x])));
                img.Rows = k + 1;
                break;
            case SstvColor.Robot72:
                for (int x = 0; x < w; x++) Put(k, x, SstvModes.ToRgb(_ch[0][x], _ch[2][x], _ch[1][x]));
                img.Rows = k + 1;
                break;
            case SstvColor.Pd:
                for (int x = 0; x < w; x++)
                {
                    Put(2 * k, x, SstvModes.ToRgb(_ch[0][x], _ch[2][x], _ch[1][x]));
                    Put(2 * k + 1, x, SstvModes.ToRgb(_ch[3][x], _ch[2][x], _ch[1][x]));
                }
                img.Rows = 2 * k + 2;
                break;
            case SstvColor.Robot36:
                DrawRobot36(k, s, scale);
                break;
        }
        img.Touch();
    }

    /// <summary>
    /// Robot 36: la crominanza di una riga è R−Y o B−Y secondo il separatore (1500 o 2300 Hz); ogni riga usa
    /// la propria e quella della riga vicina dell'altro tipo.
    /// </summary>
    private void DrawRobot36(int k, double s, double scale)
    {
        var m = _mode!;
        int w = m.Width;
        double sep = Mean(_cf, s + Ms(100.5) * scale, s + Ms(104) * scale);
        bool cr = double.IsNaN(sep) ? k % 2 == 0 : sep < 1900;
        var c = (float[])_ch[1].Clone();
        var y = (float[])_ch[0].Clone();
        while (_chroma.Count <= k) _chroma.Add((null, null));
        _chroma[k] = cr ? (c, null) : (null, c);
        _lumas[k] = y;
        for (int row = Math.Max(0, k - 1); row <= k; row++)
        {
            if (!_lumas.TryGetValue(row, out var yy)) continue;
            float[]? rcr = _chroma[row].Cr ?? Neighbour(row, true), rcb = _chroma[row].Cb ?? Neighbour(row, false);
            for (int x = 0; x < w; x++)
            {
                int i = 3 * (row * w + x);
                var (r, g, b) = SstvModes.ToRgb(yy[x], rcb?[x] ?? 128, rcr?[x] ?? 128);
                _img!.Rgb[i] = r; _img.Rgb[i + 1] = g; _img.Rgb[i + 2] = b;
            }
        }
        _img!.Rows = k + 1;
    }

    private readonly Dictionary<int, float[]> _lumas = [];

    private float[]? Neighbour(int row, bool cr)
    {
        foreach (int r in new[] { row - 1, row + 1, row - 2, row + 2 })
            if (r >= 0 && r < _chroma.Count && (cr ? _chroma[r].Cr : _chroma[r].Cb) is { } c) return c;
        return null;
    }

    /// <summary>Chiude l'immagine: la ridisegna con la retta finale e la pubblica (se ha almeno 16 righe).</summary>
    private void Finish()
    {
        var m = _mode!;
        var img = _img!;
        int lines = Math.Min(_next, _lastFound + 1);
        _chroma.Clear();
        _lumas.Clear();
        for (int k = 0; k < lines; k++) Draw(k);
        int rows = m.Color == SstvColor.Pd ? 2 * lines : lines;
        img.Rows = rows;
        // le righe dopo la perdita del segnale restano nere
        Array.Clear(img.Rgb, 3 * m.Width * rows, img.Rgb.Length - 3 * m.Width * rows);
        img.Done = true;
        img.Touch();
        _img = null;
        _lumas.Clear();
        _syncStartAfter = N;
        Stats.Locked = false;
        if (rows < 16) return;
        // SNR video: escursione nero-bianco (800 Hz) sulla deviazione standard della frequenza nei sincronismi
        double sigma = _noiseN > 0 ? Math.Sqrt(_noiseAcc / _noiseN) : double.NaN;
        double snr = sigma > 0 ? 20 * Math.Log10(800 / sigma) : double.NaN;
        var now = DateTime.UtcNow;
        Stats.Good(now);
        string text = $"[{m.Name}] {m.Width}×{m.Height}" + (rows < m.Height ? $" · {rows} righe su {m.Height}" : "")
                      + $" · {(N - _imgStart) / _fs2:0} s";
        Frame?.Invoke(new DecodedFrame(now, true, Name, Png.Encode(img.Rgb, m.Width, m.Height), text, snr));
    }

    /// <summary>Frequenza istantanea dell'ultimo mezzo secondo, (f − 1700 Hz)/1200 Hz: 1100…2300 Hz = −0,5…+0,5.</summary>
    public float[] Scope()
    {
        var r = new float[_scope.Length];
        for (int i = 0; i < r.Length; i++) r[i] = _scope[(_spos + i) & (_scope.Length - 1)];
        return r;
    }
}
