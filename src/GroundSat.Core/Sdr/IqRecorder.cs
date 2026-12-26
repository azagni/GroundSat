// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace GroundSat.Core.Sdr;

/// <summary>
/// Dati di una registrazione, nel file .json accanto al .wav. La traccia di sintonia dice, campione per campione, quale
/// frequenza assoluta era portata a zero: con questa il riascolto rimette il segnale dove era, Doppler compreso.
/// </summary>
public sealed class IqRecording
{
    public string Satellite { get; set; } = "";
    /// <summary>Numero NORAD; 0 per l'ascolto terrestre.</summary>
    public int NoradId { get; set; }
    public string TleLine1 { get; set; } = "";
    public string TleLine2 { get; set; } = "";
    public string TransmitterUuid { get; set; } = "";
    public string Transmitter { get; set; } = "";
    public double NominalHz { get; set; }
    public string Mode { get; set; } = "";
    public DateTime StartUtc { get; set; }
    public double SampleRate { get; set; }
    public long Samples { get; set; }
    /// <summary>Per quanto sono stati moltiplicati i campioni prima di scriverli a 16 bit.</summary>
    public double Gain { get; set; } = 1;
    public string Source { get; set; } = "";
    /// <summary>Traccia di sintonia: primo campione e frequenza assoluta (Hz).</summary>
    public List<long> TuneAt { get; set; } = [];
    public List<double> TuneHz { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore] public string WavPath { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public TimeSpan Duration => TimeSpan.FromSeconds(SampleRate > 0 ? Samples / SampleRate : 0);

    public static string JsonPath(string wav) => Path.ChangeExtension(wav, ".json");

    public void Save() => File.WriteAllText(JsonPath(WavPath), JsonSerializer.Serialize(this));

    /// <summary>
    /// Legge i dati di una registrazione; null se mancano o non si leggono. La lunghezza è quella vera del file:
    /// una registrazione interrotta (PC spento) si riascolta fino a dove era arrivata.
    /// </summary>
    public static IqRecording? Load(string wav)
    {
        try
        {
            var r = JsonSerializer.Deserialize<IqRecording>(File.ReadAllText(JsonPath(wav)));
            if (r is null || !(r.SampleRate > 0) || r.TuneAt.Count == 0 || r.TuneAt.Count != r.TuneHz.Count) return null;
            r.WavPath = wav;
            r.Samples = Math.Max(0, (new FileInfo(wav).Length - IqRecorder.HeaderBytes) / 4);
            return r;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Registrazioni di una cartella, dalla più recente.</summary>
    public static List<IqRecording> List(string folder) =>
        !Directory.Exists(folder) ? [] :
        Directory.EnumerateFiles(folder, "*.wav").Select(Load).OfType<IqRecording>().OrderByDescending(r => r.StartUtc).ToList();
}

/// <summary>
/// Registra il canale di sintonia: WAV stereo a 16 bit (I a sinistra, Q a destra), leggibile da altri programmi SDR.
/// La scrittura su disco è in un suo thread, così un disco lento non fa perdere campioni alla sorgente.
/// </summary>
public sealed class IqRecorder : IDisposable
{
    public const int HeaderBytes = 44;
    private const long MaxBytes = 4_000_000_000;       // limite del formato WAV

    private readonly BlockingCollection<byte[]> _queue = new(400);
    private readonly Thread _writer;
    private readonly FileStream _file;
    private readonly object _lock = new();
    private bool _started, _closed;
    private double _lastRef = double.NaN;
    private volatile string? _error;

    public IqRecording Info { get; }
    public string? Error => _error;
    public long Samples { get { lock (_lock) return Info.Samples; } }

    public IqRecorder(IqRecording info)
    {
        Info = info;
        Directory.CreateDirectory(Path.GetDirectoryName(info.WavPath)!);
        _file = new FileStream(info.WavPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 18);
        _file.Write(Header(info.SampleRate, 0));
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "IqRecorder" };
        _writer.Start();
    }

    /// <summary>Un blocco del canale, dal thread dei campioni; <paramref name="refHz"/>: frequenza assoluta portata a zero.</summary>
    public void Process(ReadOnlySpan<float> iq, double refHz)
    {
        lock (_lock)
        {
            if (_closed || _error is not null || iq.Length < 2) return;
            if (!_started)
            {
                // guadagno fisso per tutto il file: il rumore a −50 dB del fondo scala, molto sopra il passo dei 16 bit
                double p = 0;
                foreach (float v in iq) p += v * v;
                double rms = Math.Sqrt(p / iq.Length);
                if (rms <= 0) return;                            // filtri ancora vuoti
                Info.Gain = Math.Clamp(Math.Pow(2, Math.Floor(Math.Log2(0.003 / rms))), 1, 256);
                _started = true;
            }
            if (Info.Samples * 4 > MaxBytes) { _error = "file di 4 GB: registrazione chiusa"; return; }
            if (!(Math.Abs(refHz - _lastRef) < 0.05))
            {
                Info.TuneAt.Add(Info.Samples);
                Info.TuneHz.Add(Math.Round(refHz, 2));
                _lastRef = refHz;
            }
            var b = new byte[iq.Length / 2 * 4];
            for (int k = 0; k < b.Length / 2; k++)
            {
                short s = (short)Math.Clamp(Math.Round(iq[k] * Info.Gain * 32767), -32768, 32767);
                b[2 * k] = (byte)s;
                b[2 * k + 1] = (byte)(s >> 8);
            }
            if (_queue.TryAdd(b)) Info.Samples += iq.Length / 2;
            else _error = "il disco non sta al passo";
        }
    }

    private static readonly byte[] Zeros = new byte[4 * 480_000];

    /// <summary>Silenzio fino al campione indicato: nelle pause fra un turno e l'altro la durata resta quella vera.</summary>
    public void FillTo(long samples)
    {
        lock (_lock)
        {
            if (_closed || !_started || _error is not null) return;
            while (samples > Info.Samples && Info.Samples * 4 <= MaxBytes)
            {
                int n = (int)Math.Min(samples - Info.Samples, Zeros.Length / 4);
                if (!_queue.TryAdd(n == Zeros.Length / 4 ? Zeros : new byte[4 * n])) { _error = "il disco non sta al passo"; return; }
                Info.Samples += n;
            }
        }
    }

    private void WriteLoop()
    {
        try
        {
            var saved = System.Diagnostics.Stopwatch.StartNew();
            SaveInfo();
            foreach (var b in _queue.GetConsumingEnumerable())
            {
                _file.Write(b);
                if (saved.Elapsed.TotalSeconds < 20) continue;     // se il PC si spegne si perdono al più 20 s
                _file.Flush();
                SaveInfo();
                saved.Restart();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _error ??= ex.Message; }
    }

    private void SaveInfo()
    {
        lock (_lock) if (Info.TuneAt.Count > 0) Info.Save();
    }

    private static byte[] Header(double rate, long dataBytes)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        uint n = (uint)Math.Min(dataBytes, uint.MaxValue - 36), fs = (uint)Math.Round(rate);
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(fs); w.Write(fs * 4); w.Write((short)4); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n);
        return ms.ToArray();
    }

    /// <summary>Chiude il file e scrive lunghezza e dati definitivi.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_closed) return;
            _closed = true;
        }
        _queue.CompleteAdding();
        _writer.Join(5000);
        try
        {
            _file.Position = 0;
            _file.Write(Header(Info.SampleRate, Info.Samples * 4));
            _file.Dispose();
            if (Info.TuneAt.Count > 0) Info.Save();
            else File.Delete(Info.WavPath);                      // nemmeno un campione: niente file vuoti
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException) { _error ??= ex.Message; }
    }
}

/// <summary>
/// Sorgente che riascolta una registrazione al ritmo reale: ricampiona il canale per <see cref="Up"/> e lo riporta alla
/// frequenza assoluta che aveva, così cascata, demodulatore e decoder lavorano come durante il passaggio.
/// </summary>
public sealed class FileSource : ISdrSource
{
    public const int Up = 4;
    private readonly IqRecording _rec;
    private readonly float[] _taps;
    private Thread? _thread;
    private volatile bool _run;
    private long _center, _played;

    public string Name => "Registrazione";
    public double SampleRate { get; }
    public long CenterHz => Interlocked.Read(ref _center);
    public bool Running => _run;
    public double PpmCorrection { get; set; }              // già applicata quando si è registrato
    /// <summary>Campioni riprodotti (al ritmo del file).</summary>
    public long Played => Interlocked.Read(ref _played);
    /// <summary>Fine del file; chiamato dal thread della sorgente.</summary>
    public event Action? Ended;

    public FileSource(IqRecording rec)
    {
        _rec = rec;
        SampleRate = rec.SampleRate * Up;
        _taps = Decimator.LowPass(Up * 24, 0.5 / Up * 0.92);
    }

    public void SetCenter(long hz) => Interlocked.Exchange(ref _center, hz);
    public void SetGain(int step) { }

    public void Start(IqHandler handler)
    {
        if (_run) return;
        _run = true;
        _thread = new Thread(() => Loop(handler, true)) { IsBackground = true, Name = "FileSource" };
        _thread.Start();
    }

    /// <summary>Riproduce tutto il file alla massima velocità nel thread chiamante (per i test).</summary>
    public void RunAll(IqHandler handler)
    {
        _run = true;
        Loop(handler, false);
    }

    private void Loop(IqHandler handler, bool paced)
    {
        const int block = 1024;
        int phases = _taps.Length / Up;
        var bytes = new byte[4 * block];
        var hist = new float[2 * phases];                  // I e Q degli ultimi campioni, dal più recente
        var buf = new float[2 * block * Up];
        double phase = 0, scale = Up / (_rec.Gain * 32767);
        long pos = 0;
        int tune = 0;
        bool ended = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var f = new FileStream(_rec.WavPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 18);
            f.Position = IqRecorder.HeaderBytes;
            while (_run)
            {
                int n = f.ReadAtLeast(bytes, bytes.Length, false) / 4;
                if (n == 0) { ended = true; break; }
                int o = 0;
                long center = CenterHz;
                for (int k = 0; k < n; k++)
                {
                    while (tune + 1 < _rec.TuneAt.Count && _rec.TuneAt[tune + 1] <= pos + k) tune++;
                    Array.Copy(hist, 0, hist, 2, hist.Length - 2);
                    hist[0] = BitConverter.ToInt16(bytes, 4 * k);
                    hist[1] = BitConverter.ToInt16(bytes, 4 * k + 2);
                    double step = 2 * Math.PI * (_rec.TuneHz[tune] - center) / SampleRate;
                    for (int u = 0; u < Up; u++)
                    {
                        double i = 0, q = 0;
                        for (int t = 0, h = u; t < phases; t++, h += Up) { i += _taps[h] * hist[2 * t]; q += _taps[h] * hist[2 * t + 1]; }
                        double c = Math.Cos(phase) * scale, s = Math.Sin(phase) * scale;
                        buf[o++] = (float)(i * c - q * s);
                        buf[o++] = (float)(i * s + q * c);
                        phase += step;
                    }
                }
                phase = Math.IEEERemainder(phase, 2 * Math.PI);
                pos += n;
                Interlocked.Exchange(ref _played, pos);
                handler(buf.AsSpan(0, o), 0);
                double ahead = pos / _rec.SampleRate - clock.Elapsed.TotalSeconds;
                if (paced && ahead > 0.005) Thread.Sleep(TimeSpan.FromSeconds(ahead));
            }
        }
        catch (IOException) { ended = true; }
        _run = false;
        if (ended) Ended?.Invoke();
    }

    public void Stop()
    {
        _run = false;
        if (_thread is { } t && t != Thread.CurrentThread) t.Join(1000);
        _thread = null;
    }

    public void Dispose() => Stop();
}
