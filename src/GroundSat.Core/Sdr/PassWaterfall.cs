// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later
// Termini aggiuntivi, sezione 7(b) e 7(c) della licenza: vedi NOTICE.md / Additional terms: see NOTICE.md

using System.Numerics;
using System.Text.Json;

namespace GroundSat.Core.Sdr;

/// <summary>
/// Waterfall di un passaggio, dal canale già corretto per il Doppler: il satellite resta fermo al centro e i segnali
/// terrestri descrivono una S. Ogni riga è la potenza media di un intervallo di tempo; i campioni arrivano dal thread della
/// sorgente, il risultato si legge da un altro.
/// </summary>
public sealed class PassWaterfall
{
    public const int FftSize = 1024;
    /// <summary>Metà della banda mostrata, in frazione della velocità del canale (oltre taglia il decimatore).</summary>
    public const double HalfBand = 0.4;
    private const int MaxRows = 1200;
    private const double MinRowS = 0.25;

    private readonly object _lock = new();
    private readonly Fft _fft = new(FftSize);
    private readonly float[] _window = new float[FftSize];
    private readonly Complex[] _buf = new Complex[FftSize];
    private readonly double[] _sum;
    private readonly float[]?[] _rows;
    private readonly double _power;
    private int _fill, _n, _row = -1, _last = -1;

    public DateTime StartUtc { get; }
    public double RowS { get; }
    public double BinHz { get; }
    /// <summary>Colonne; la centrale (<see cref="Columns"/>/2) è la frequenza del satellite.</summary>
    public int Columns { get; }
    /// <summary>Righe fino all'ultima ricevuta.</summary>
    public int Rows { get { lock (_lock) return _last + 1; } }
    public double HalfSpanHz => Columns / 2 * BinHz;

    public PassWaterfall(double sampleRate, DateTime startUtc, DateTime endUtc)
    {
        StartUtc = startUtc;
        double s = Math.Max(1, (endUtc - startUtc).TotalSeconds);
        RowS = Math.Max(MinRowS, s / MaxRows);
        BinHz = sampleRate / FftSize;
        Columns = 2 * (int)(HalfBand * FftSize) + 1;
        _sum = new double[Columns];
        _rows = new float[]?[(int)Math.Ceiling(s / RowS) + 1];
        double w = 0;
        for (int i = 0; i < FftSize; i++)
        {
            _window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / FftSize));
            w += _window[i];
        }
        _power = w * w;
    }

    /// <summary>Un blocco del canale (I,Q interlacciati); <paramref name="utc"/>: ora del blocco.</summary>
    public void Process(ReadOnlySpan<float> iq, DateTime utc)
    {
        lock (_lock)
        {
            int row = (int)Math.Floor((utc - StartUtc).TotalSeconds / RowS);
            if (row != _row)
            {
                Close();
                _row = row;
            }
            if (row < 0 || row >= _rows.Length) return;
            for (int k = 0; k + 1 < iq.Length; k += 2)
            {
                _buf[_fill] = new Complex(iq[k] * _window[_fill], iq[k + 1] * _window[_fill]);
                if (++_fill < FftSize) continue;
                _fill = 0;
                _fft.Transform(_buf);
                for (int c = 0; c < Columns; c++)
                {
                    var z = _buf[(c - Columns / 2 + FftSize) % FftSize];
                    _sum[c] += (z.Real * z.Real + z.Imaginary * z.Imaginary) / _power;
                }
                _n++;
            }
        }
    }

    /// <summary>Il canale riprende dopo una pausa o una risintonia: una FFT non deve unire campioni di prima e di dopo.</summary>
    public void Resume()
    {
        lock (_lock) _fill = 0;
    }

    private void Close()
    {
        if (_n > 0 && _row >= 0 && _row < _rows.Length)
        {
            var r = new float[Columns];
            for (int c = 0; c < Columns; c++) r[c] = (float)(10 * Math.Log10(_sum[c] / _n + 1e-20));
            _rows[_row] = r;
            _last = Math.Max(_last, _row);
        }
        Array.Clear(_sum);
        _n = _fill = 0;
    }

    /// <summary>Righe in dB, dalla prima ricevuta in ordine di tempo; null dove l'SDR non dava campioni.</summary>
    public float[]?[] Snapshot()
    {
        lock (_lock)
        {
            Close();
            return _rows[..(_last + 1)];
        }
    }

    /// <summary>Livello del rumore: mediana di un campione regolare dei punti (dB).</summary>
    public static double NoiseDb(float[]?[] rows)
    {
        var v = new List<float>();
        foreach (var r in rows)
            if (r is not null) for (int c = v.Count % 7; c < r.Length; c += 7) v.Add(r[c]);
        if (v.Count == 0) return double.NaN;
        v.Sort();
        return v[v.Count / 2];
    }

    /// <summary>
    /// C'è una traccia ferma al centro? Media nel tempo dell'eccesso sul rumore, riga per riga (al più 10 dB, così un forte
    /// segnale terrestre che attraversa il centro non conta), e il massimo entro <paramref name="searchHz"/> dal centro.
    /// </summary>
    /// <param name="dopplerHz">Doppler del satellite a ogni riga: se la traccia segue meglio una frequenza ferma a terra è una portante
    /// terrestre, e non conta. In un passaggio basso il Doppler cambia poco e la media da sola non basta.</param>
    public static (double Db, double OffsetHz) CentreTrace(float[]?[] rows, double binHz, double searchHz = 3000, Func<int, double>? dopplerHz = null)
    {
        double[]? sum = null;
        int n = 0;
        var excess = new List<(int Row, float[] Db)>();
        for (int t = 0; t < rows.Length; t++)
        {
            if (rows[t] is not { } r) continue;
            sum ??= new double[r.Length];
            var s = (float[])r.Clone();
            Array.Sort(s);
            double noise = s[s.Length / 2];
            for (int c = 0; c < r.Length; c++) sum[c] += s[c] = (float)Math.Clamp(r[c] - noise, -10, 10);
            if (dopplerHz is not null) excess.Add((t, s));
            n++;
        }
        if (sum is null) return (0, 0);
        var all = (double[])sum.Clone();
        Array.Sort(all);
        double floor = all[all.Length / 2] / n;
        int mid = sum.Length / 2, half = Math.Min(mid, (int)Math.Round(searchHz / binHz)), best = mid;
        for (int c = mid - half; c <= mid + half; c++) if (sum[c] > sum[best]) best = c;
        // un segnale forte satura a 10 dB su più colonne: la sua frequenza è a metà del tratto, non sul bordo
        int a = best, b = best;
        while (a > mid - half && sum[a - 1] >= sum[best] - 0.5 * n) a--;
        while (b < mid + half && sum[b + 1] >= sum[best] - 0.5 * n) b++;
        double db = sum[best] / n - floor;
        if (dopplerHz is not null && db >= 1)
        {
            // la stessa media lungo le frequenze ferme a terra che passano vicino alla traccia
            var shift = excess.Select(e => dopplerHz(e.Row) / binHz).ToArray();
            double middle = shift.Order().ElementAt(n / 2), ground = 0;
            int near = (int)Math.Round(3000 / binHz);
            for (int g = best - near; g <= best + near; g++)
            {
                double v = 0;
                for (int k = 0; k < n; k++)
                {
                    int c = (int)Math.Round(g + middle - shift[k]);
                    if (c >= 0 && c < sum.Length) v += excess[k].Db[c];
                }
                ground = Math.Max(ground, v / n - floor);
            }
            if (ground > 1.3 * db) return (0, 0);
        }
        return (db, ((a + b) / 2.0 - mid) * binHz);
    }

    /// <summary>Pacchetti alla stessa frequenza perché contino come un segnale.</summary>
    public const int MinPackets = 4;

    /// <summary>
    /// Pacchetti del satellite, che una traccia media non vede perché durano poco: la banda al centro (±5 kHz) sale di almeno 1 dB
    /// e quelle accanto molto meno. Nella banda reale ci sono anche tanti impulsi larghi, che però cadono a caso; quelli di un
    /// satellite, tolto il Doppler, sono tutti alla stessa frequenza. Contano quelli entro ±300 Hz, se sono almeno
    /// <see cref="MinPackets"/>, la metà di tutti e con lo spettro simile fra loro (correlazione mediana: 0,73-0,81 in quelli veri,
    /// 0,34 e 0,54 in due gruppi di impulsi capitati insieme per caso); altrimenti zero. Regolato su 22 passaggi veri del 26/12/2026 a Milano: tre
    /// satelliti ricevuti (AISTECHSAT-2 ogni 30 s, SATURN ogni 60, GRBBETA ogni 15) e gli altri muti.
    /// </summary>
    /// <param name="dopplerHz">Doppler del satellite a ogni riga: se i pacchetti stanno insieme meglio su una frequenza ferma a
    /// terra, sono terrestri.</param>
    public static int CentrePackets(float[]?[] rows, double binHz, Func<int, double>? dopplerHz = null)
    {
        const double overDb = 1, sideDb = 1, sameHz = 300;
        int[] at = [.. Enumerable.Range(0, rows.Length).Where(t => rows[t] is not null)];
        if (at.Length < 10) return 0;
        int cols = rows[at[0]]!.Length, mid = cols / 2;
        int a = (int)(5000 / binHz), b = (int)(7000 / binHz), c = Math.Min(mid, (int)(9500 / binHz)), width = 2 * a + 1;
        var band = new float[at.Length][];                     // potenza al centro, rumore = 1
        double[] centre = new double[at.Length], side = new double[at.Length];
        var sorted = new float[cols];
        for (int n = 0; n < at.Length; n++)
        {
            var r = rows[at[n]]!;
            r.CopyTo(sorted, 0);
            Array.Sort(sorted);
            float noise = sorted[cols / 2];
            double Mean(int from, int to)
            {
                double sum = 0;
                for (int k = from; k <= to; k++) sum += Math.Pow(10, (r[k] - noise) / 10);
                return sum / (to - from + 1);
            }
            var p = band[n] = new float[width];
            double all = 0;
            for (int k = 0; k < width; k++) all += p[k] = (float)Math.Pow(10, (r[mid - a + k] - noise) / 10);
            centre[n] = 10 * Math.Log10(all / width);
            side[n] = 10 * Math.Log10(Math.Max(Mean(mid - c, mid - b), Mean(mid + b, mid + c)));
        }
        static double Median(IEnumerable<double> v) { var x = v.Order().ToArray(); return x[x.Length / 2]; }
        // quello che c'è sempre, come una portante, non è un pacchetto
        double c0 = Median(centre), s0 = Median(side);
        var rest = Enumerable.Range(0, width).Select(k => Median(band.Select(p => (double)p[k]))).ToArray();
        // spettro di un pacchetto, liscio su circa 300 Hz, a media zero e norma uno: il prodotto di due è la loro correlazione
        double[] Smooth(List<int> own)
        {
            const int h = 3;
            var e = Enumerable.Range(0, width).Select(k => own.Average(q => band[q][k]) - rest[k]).ToArray();
            var s = Enumerable.Range(0, width).Select(k => e[Math.Max(0, k - h)..Math.Min(width, k + h + 1)].Average()).ToArray();
            double m = s.Average(), norm = Math.Sqrt(s.Sum(x => (x - m) * (x - m)));
            return [.. s.Select(x => norm > 0 ? (x - m) / norm : 0)];
        }
        bool Packet(int n) => centre[n] - c0 > overDb && side[n] - s0 < sideDb && centre[n] - c0 > side[n] - s0 + 0.7 * overDb;

        var found = new List<(double Sat, double Ground, double[] Shape)>();
        for (int n = 0; n < at.Length; n++)
        {
            if (!Packet(n)) continue;
            int first = n, last = n;                           // righe vicine: lo stesso pacchetto
            for (int k = n + 1; k < at.Length && at[k] - at[last] <= 2; k++) if (Packet(k)) last = k;
            var own = Enumerable.Range(first, last - first + 1).Where(Packet).ToList();
            double w = 0, m = 0;
            for (int k = 0; k < width; k++)
            {
                double e = own.Average(q => band[q][k]) - rest[k];
                if (e <= 0.5) continue;
                w += e;
                m += e * (k - a) * binHz;
            }
            if (w > 0) found.Add((m / w, m / w + (dopplerHz?.Invoke(at[(first + last) / 2]) ?? 0), Smooth(own)));
            n = last;
        }
        static int Same(List<double> f) => f.Count == 0 ? 0 : f.Max(x => f.Count(y => Math.Abs(y - x) <= sameHz));
        int same = Same([.. found.Select(f => f.Sat)]);
        if (same < MinPackets || 2 * same < found.Count) return 0;
        double sat = found.MaxBy(f => found.Count(g => Math.Abs(g.Sat - f.Sat) <= sameHz)).Sat;
        var shapes = found.Where(f => Math.Abs(f.Sat - sat) <= sameHz).Select(f => f.Shape).ToArray();
        var alike = new List<double>();
        for (int i = 0; i < shapes.Length; i++)
            for (int j = 0; j < i; j++) alike.Add(shapes[i].Zip(shapes[j], (x, y) => x * y).Sum());
        if (Median(alike) < 0.65) return 0;
        return dopplerHz is not null && Same([.. found.Select(f => f.Ground)]) > same ? 0 : same;
    }
}

/// <summary>Dati di un passaggio ascoltato da soli: un file .json accanto al .png del waterfall.</summary>
public sealed class PassRecord
{
    public string Satellite { get; set; } = "";
    public int NoradId { get; set; }
    public string Transmitter { get; set; } = "";
    public double NominalHz { get; set; }
    public string Mode { get; set; } = "";
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public DateTime AosUtc { get; set; }
    public DateTime TcaUtc { get; set; }
    public DateTime LosUtc { get; set; }
    public double MaxElDeg { get; set; }
    /// <summary>Traccia ferma al centro: dB medi sul rumore e scostamento dalla frequenza calcolata.</summary>
    public double TraceDb { get; set; }
    public double TraceHz { get; set; }
    /// <summary>Pacchetti al centro (vedi <see cref="PassWaterfall.CentrePackets"/>).</summary>
    public int Packets { get; set; }
    /// <summary>Si è visto un segnale: una traccia ferma al centro, o dei pacchetti. In meno di due minuti il Doppler non distingue un segnale terrestre.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Heard => (HeardS is 0 or >= 120) && (TraceDb >= 1 || Packets > 0);
    /// <summary>Secondi ascoltati davvero: meno della durata se il passaggio è stato ricevuto a turno.</summary>
    public double HeardS { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public string PngPath { get; set; } = "";

    public static string JsonPath(string png) => Path.ChangeExtension(png, ".json");
    public void Save() => File.WriteAllText(JsonPath(PngPath), JsonSerializer.Serialize(this));

    public static PassRecord? Load(string png)
    {
        try
        {
            var r = JsonSerializer.Deserialize<PassRecord>(File.ReadAllText(JsonPath(png)));
            if (r is not null) r.PngPath = png;
            return r;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Passaggi salvati in una cartella, dal più recente.</summary>
    public static List<PassRecord> List(string folder) => !Directory.Exists(folder) ? [] :
        Directory.EnumerateFiles(folder, "*.png").Select(Load).OfType<PassRecord>().OrderByDescending(r => r.StartUtc).ToList();
}

/// <summary>WAV mono a 16 bit, scritto man mano (audio demodulato di un passaggio).</summary>
public sealed class MonoWavWriter : IDisposable
{
    private readonly FileStream _file;
    private readonly int _rate;
    private readonly object _lock = new();
    private long _bytes;
    private bool _closed;

    public string? Error { get; private set; }

    public MonoWavWriter(string path, int rate)
    {
        _rate = rate;
        _file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 17);
        Header();
    }

    private void Header()
    {
        using var w = new BinaryWriter(_file, System.Text.Encoding.ASCII, leaveOpen: true);
        w.Write("RIFF"u8); w.Write((uint)(36 + _bytes)); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(_rate); w.Write(_rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write((uint)_bytes);
    }

    /// <summary>Silenzio fino al campione indicato.</summary>
    public void FillTo(long samples)
    {
        lock (_lock)
        {
            if (_closed || Error is not null || samples * 2 <= _bytes) return;
            var zeros = new byte[1 << 17];
            try
            {
                while (_bytes < samples * 2)
                {
                    int n = (int)Math.Min(zeros.Length, samples * 2 - _bytes);
                    _file.Write(zeros, 0, n);
                    _bytes += n;
                }
            }
            catch (IOException ex) { Error = ex.Message; }
        }
    }

    public void Write(ReadOnlySpan<float> audio)
    {
        lock (_lock)
        {
            if (_closed || Error is not null) return;
            var b = new byte[audio.Length * 2];
            for (int i = 0; i < audio.Length; i++)
                System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(2 * i), (short)(Math.Clamp(audio[i], -1, 1) * 32767));
            try { _file.Write(b); _bytes += b.Length; }
            catch (IOException ex) { Error = ex.Message; }          // disco pieno: il thread dei campioni non si ferma
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_closed) return;
            _closed = true;
            try { _file.Position = 0; Header(); }
            catch (IOException ex) { Error ??= ex.Message; }
            try { _file.Dispose(); }
            catch (IOException ex) { Error ??= ex.Message; }
        }
    }
}
