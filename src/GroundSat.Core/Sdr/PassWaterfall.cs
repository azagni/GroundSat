// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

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
    public static (double Db, double OffsetHz) CentreTrace(float[]?[] rows, double binHz, double searchHz = 3000)
    {
        double[]? sum = null;
        int n = 0;
        foreach (var r in rows)
        {
            if (r is null) continue;
            sum ??= new double[r.Length];
            var s = (float[])r.Clone();
            Array.Sort(s);
            double noise = s[s.Length / 2];
            for (int c = 0; c < r.Length; c++) sum[c] += Math.Clamp(r[c] - noise, -10, 10);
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
        return (sum[best] / n - floor, ((a + b) / 2.0 - mid) * binHz);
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
