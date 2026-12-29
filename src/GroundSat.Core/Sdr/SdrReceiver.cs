// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace GroundSat.Core.Sdr;

/// <summary>
/// Catena di ricezione: dalla sorgente escono due spettri.
/// <list type="bullet">
/// <item><b>Largo</b>: tutta la banda della sorgente, centro fisso.</item>
/// <item><b>Zoom</b>: l'NCO porta a zero la frequenza <see cref="ZoomOffsetHz"/> (il downlink corretto
/// per il Doppler, relativo al centro), il decimatore riduce a circa <c>zoomRate</c>; il segnale del
/// satellite resta fermo al centro dello zoom mentre l'offset segue il Doppler.</item>
/// <item><b>Audio</b> (solo con <see cref="Demod"/> impostato): un secondo NCO porta a zero
/// <see cref="DemodOffsetHz"/> (la sintonia, indipendente dal riquadro della cascata), un secondo
/// decimatore riduce alla stessa frequenza dello zoom e il demodulatore ne ricava l'audio.</item>
/// </list>
/// Tutto gira nel thread dei campioni della sorgente.
/// </summary>
/// <summary>Blocco I,Q interlacciato del canale di sintonia (il buffer si riusa: va elaborato subito).</summary>
public delegate void IqTap(ReadOnlySpan<float> iq);

/// <summary>Blocco di un canale con la frequenza assoluta portata a zero.</summary>
public delegate void ChannelBlock(ReadOnlySpan<float> iq, double refHz);

/// <summary>I campioni della sorgente, I e Q separati, con in testa la coda del blocco prima: li leggono tutti i canali.</summary>
internal sealed class SharedIq(int history)
{
    public float[] I = new float[history], Q = new float[history];
    /// <summary>Campioni nuovi, dopo <see cref="History"/> vecchi.</summary>
    public int Length;
    /// <summary>Numero d'ordine del primo campione nuovo.</summary>
    public long First;
    public int History { get; } = history;

    public void Push(ReadOnlySpan<float> iq)
    {
        // in testa vanno gli ultimi campioni di prima
        Array.Copy(I, Length, I, 0, History);
        Array.Copy(Q, Length, Q, 0, History);
        First += Length;
        Length = iq.Length / 2;
        if (I.Length < History + Length)
        {
            Array.Resize(ref I, History + Length);
            Array.Resize(ref Q, History + Length);
        }
        for (int k = 0, n = History; k < Length; k++, n++)
        {
            I[n] = iq[2 * k];
            Q[n] = iq[2 * k + 1];
        }
    }
}

/// <summary>
/// Un canale in più, ricevuto insieme agli altri dalla stessa finestra della sorgente. Invece di spostare in frequenza tutti i
/// campioni e poi decimare, sposta il filtro sulla frequenza voluta e calcola solo i campioni d'uscita: il risultato è lo
/// stesso, e a 10 MS/s ce ne stanno decine.
/// </summary>
public sealed class PassChannel(SdrReceiver rx, ChannelBlock tap)
{
    /// <summary>Il filtro si ricalcola quando il Doppler si è spostato di tanto (la frequenza portata a zero resta esatta).</summary>
    private const double RetapHz = 250;
    private readonly double _fs = rx.Source.SampleRate;
    private readonly int _factor = rx.ChannelFactor;
    private readonly float[] _low = rx.ChannelTaps;
    private readonly float[] _c = new float[rx.ChannelTaps.Length], _s = new float[rx.ChannelTaps.Length];
    private float[] _out = [];
    private double _tapsHz = double.NaN, _phase, _offsetHz;

    /// <summary>Frequenza da portare a zero, relativa al centro della sorgente (Hz).</summary>
    public double OffsetHz { get => Volatile.Read(ref _offsetHz); set => Volatile.Write(ref _offsetHz, value); }

    private void Retap(double hz)
    {
        _tapsHz = hz;
        double w = 2 * Math.PI * hz / _fs;
        int mid = _low.Length / 2;
        // riferito al centro del filtro: ricalcolandolo la fase in uscita non salta
        for (int j = 0; j < _low.Length; j++)
        {
            var (sin, cos) = Math.SinCos(w * (j - mid));
            _c[j] = (float)(_low[j] * cos);
            _s[j] = (float)(_low[j] * sin);
        }
    }

    internal void Process(SharedIq x, long centreHz)
    {
        double offset = OffsetHz;
        if (!(Math.Abs(offset - _tapsHz) <= RetapHz)) Retap(offset);
        double step = 2 * Math.PI * offset / _fs * _factor;
        int taps = _low.Length, n = 0;
        if (_out.Length < 2 * (x.Length / _factor + 2)) _out = new float[2 * (x.Length / _factor + 2)];
        for (int k = (int)((_factor - x.First % _factor) % _factor); k < x.Length; k += _factor)
        {
            var i = new ReadOnlySpan<float>(x.I, x.History + k - taps + 1, taps);
            var q = new ReadOnlySpan<float>(x.Q, x.History + k - taps + 1, taps);
            var (re, im) = Mix(i, q, _c, _s);
            var (sin, cos) = Math.SinCos(_phase);
            _out[2 * n] = (float)(re * cos + im * sin);
            _out[2 * n + 1] = (float)(im * cos - re * sin);
            n++;
            _phase = Math.IEEERemainder(_phase + step, 2 * Math.PI);
        }
        tap(_out.AsSpan(0, 2 * n), centreHz + offset);
    }

    /// <summary>
    /// Somma di (i + jq)·(c − js). I quattro prodotti in un solo passaggio e due vettori per volta: circa sei volte più svelto
    /// di quattro prodotti scalari separati.
    /// </summary>
    private static (double Re, double Im) Mix(ReadOnlySpan<float> i, ReadOnlySpan<float> q, ReadOnlySpan<float> c, ReadOnlySpan<float> s)
    {
        int n = c.Length, k = 0;
        if (i.Length != n || q.Length != n || s.Length != n) throw new ArgumentException("lunghezze diverse");
        ref float ri = ref MemoryMarshal.GetReference(i), rq = ref MemoryMarshal.GetReference(q);
        ref float rc = ref MemoryMarshal.GetReference(c), rs = ref MemoryMarshal.GetReference(s);
        Vector256<float> re0 = default, re1 = default, im0 = default, im1 = default, rf0 = default, rf1 = default, ig0 = default, ig1 = default;
        for (; k + 16 <= n; k += 16)
        {
            nuint a = (nuint)k, b = a + 8;
            var i0 = Vector256.LoadUnsafe(ref ri, a); var q0 = Vector256.LoadUnsafe(ref rq, a);
            var c0 = Vector256.LoadUnsafe(ref rc, a); var s0 = Vector256.LoadUnsafe(ref rs, a);
            re0 = Vector256.MultiplyAddEstimate(i0, c0, re0);
            rf0 = Vector256.MultiplyAddEstimate(q0, s0, rf0);
            im0 = Vector256.MultiplyAddEstimate(q0, c0, im0);
            ig0 = Vector256.MultiplyAddEstimate(i0, s0, ig0);
            var i1 = Vector256.LoadUnsafe(ref ri, b); var q1 = Vector256.LoadUnsafe(ref rq, b);
            var c1 = Vector256.LoadUnsafe(ref rc, b); var s1 = Vector256.LoadUnsafe(ref rs, b);
            re1 = Vector256.MultiplyAddEstimate(i1, c1, re1);
            rf1 = Vector256.MultiplyAddEstimate(q1, s1, rf1);
            im1 = Vector256.MultiplyAddEstimate(q1, c1, im1);
            ig1 = Vector256.MultiplyAddEstimate(i1, s1, ig1);
        }
        double re = Vector256.Sum(re0 + re1 + rf0 + rf1), im = Vector256.Sum(im0 + im1 - ig0 - ig1);
        for (; k < n; k++)
        {
            re += i[k] * c[k] + q[k] * s[k];
            im += q[k] * c[k] - i[k] * s[k];
        }
        return (re, im);
    }
}

public sealed class SdrReceiver : IDisposable
{
    private readonly FrequencyShifter _nco;
    private readonly Decimator _dec;
    private readonly FrequencyShifter _ncoA;
    private readonly Decimator _decA;
    private float[] _work = [];
    private float[] _out = [];
    private float[] _workA = [], _outA = [];
    private volatile Demodulator? _demod;
    private volatile IqTap? _tap;
    private volatile CarrierMeter? _meter;
    private volatile IqRecorder? _recorder;
    private long _meterCentre;
    private long _dropped;

    public ISdrSource Source { get; }
    public SpectrumAnalyzer Wide { get; }
    public SpectrumAnalyzer Zoom { get; }
    public double ZoomRate { get; }
    public long DroppedSamples => Interlocked.Read(ref _dropped);

    /// <summary>Demodulatore del canale audio (null = canale spento, nessun costo).</summary>
    public Demodulator? Demod
    {
        get => _demod;
        set => _demod = value;
    }

    /// <summary>
    /// Presa del canale di sintonia per i decoder: lo stesso flusso complesso del demodulatore (portato a
    /// zero su <see cref="DemodOffsetHz"/>, cioè sul downlink corretto per il Doppler) a <see cref="ZoomRate"/>.
    /// Si chiama nel thread dei campioni.
    /// </summary>
    public IqTap? ChannelTap
    {
        get => _tap;
        set => _tap = value;
    }

    /// <summary>Canali dell'ascolto automatico (la lista si sostituisce, non si modifica).</summary>
    public IReadOnlyList<PassChannel> Channels { get => _channels; set => _channels = value; }
    private volatile IReadOnlyList<PassChannel> _channels = [];
    private readonly SharedIq _shared;
    /// <summary>Filtro e decimazione dei canali: gli stessi dello zoom.</summary>
    internal float[] ChannelTaps { get; }
    internal int ChannelFactor { get; }
    /// <summary>Un core resta a chi legge la sorgente e all'interfaccia.</summary>
    private static readonly ParallelOptions Cores = new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };

    /// <summary>Il decoder resta in attesa: quello che si sente non è del suo satellite.</summary>
    public bool HoldDecoder { get => _hold; set => _hold = value; }
    private volatile bool _hold;

    /// <summary>Misura della portante sul canale di sintonia (null = spenta).</summary>
    public CarrierMeter? Meter { get => _meter; set => _meter = value; }

    /// <summary>Misura del rumore su tutta la banda, prima di ogni filtro (null = spenta).</summary>
    public GroundSat.Core.Measure.NoiseMeter? Noise { get => _noise; set => _noise = value; }
    private volatile GroundSat.Core.Measure.NoiseMeter? _noise;

    /// <summary>Registrazione del canale di sintonia (null = spenta).</summary>
    public IqRecorder? Recorder { get => _recorder; set => _recorder = value; }

    /// <summary>Frequenza da demodulare, relativa al centro della sorgente (Hz).</summary>
    public double DemodOffsetHz
    {
        get => _ncoA.OffsetHz;
        set => _ncoA.OffsetHz = value;
    }

    /// <summary>Frequenza da tenere al centro dello zoom, relativa al centro della sorgente (Hz).</summary>
    public double ZoomOffsetHz
    {
        get => _nco.OffsetHz;
        set => _nco.OffsetHz = value;
    }

    /// <param name="source">Sorgente dei campioni I/Q (ne diventa proprietario: la chiude con Dispose).</param>
    /// <param name="zoomRate">Frequenza di campionamento voluta per lo zoom (si arrotonda al decimatore intero).</param>
    /// <param name="zoomFft">Righe dello spettro dello zoom (potenza di 2).</param>
    /// <param name="wideBinHz">Risoluzione voluta dello spettro largo (la FFT è la potenza di 2 più vicina).</param>
    public SdrReceiver(ISdrSource source, double zoomRate = 48000, int zoomFft = 2048, double wideBinHz = 300)
    {
        Source = source;
        double fs = source.SampleRate;
        int factor = Math.Max(1, (int)Math.Round(fs / zoomRate));
        ZoomRate = fs / factor;
        _nco = new FrequencyShifter(fs);
        _dec = new Decimator(factor);
        ChannelFactor = factor;
        ChannelTaps = factor == 1 ? [1f] : Decimator.LowPass(_dec.TapCount, 0.5 / factor * 0.9);
        _shared = new SharedIq(ChannelTaps.Length);
        _ncoA = new FrequencyShifter(fs);
        _decA = new Decimator(factor);
        int wide = 1 << (int)Math.Round(Math.Log2(Math.Max(256, fs / wideBinHz)));
        Wide = new SpectrumAnalyzer(Math.Min(wide, 65536), fs, 25);
        Zoom = new SpectrumAnalyzer(zoomFft, ZoomRate, 25) { Smoothing = 0.3f };
    }

    public void Start() => Source.Start(OnIq);
    public void Stop() => Source.Stop();

    /// <summary>Elabora un blocco (lo chiama la sorgente; pubblico per i test).</summary>
    public void OnIq(ReadOnlySpan<float> iq, long dropped)
    {
        if (dropped > 0) Interlocked.Add(ref _dropped, dropped);
        Wide.Process(iq);
        _noise?.Process(iq, Source.CenterHz);
        if (_work.Length < iq.Length) _work = new float[iq.Length];
        var w = _work.AsSpan(0, iq.Length);
        iq.CopyTo(w);
        _nco.Process(w);
        int need = iq.Length / _dec.Factor + 2;
        if (_out.Length < need) _out = new float[need];
        int n = _dec.Process(w, _out);
        Zoom.Process(_out.AsSpan(0, 2 * n));

        var extra = _channels;
        if (extra.Count > 0)
        {
            _shared.Push(iq);
            long at = Source.CenterHz;
            if (extra.Count == 1) extra[0].Process(_shared, at);
            else Parallel.For(0, extra.Count, Cores, k => extra[k].Process(_shared, at));
        }

        var dm = _demod;
        var tap = _hold ? null : _tap;
        var meter = _meter;
        var rec = _recorder;
        if (dm is not null || tap is not null || meter is not null || rec is not null)
        {
            if (_workA.Length < iq.Length) _workA = new float[iq.Length];
            var wa = _workA.AsSpan(0, iq.Length);
            iq.CopyTo(wa);
            double offset = _ncoA.OffsetHz;
            _ncoA.Process(wa);
            if (_outA.Length < need) _outA = new float[need];
            int na = _decA.Process(wa, _outA);
            var ch = _outA.AsSpan(0, 2 * na);
            dm?.Process(ch);
            tap?.Invoke(ch);
            long centre = Source.CenterHz;
            rec?.Process(ch, centre + offset);
            // il primo blocco dopo una risintonia può contenere campioni del centro precedente
            if (centre == _meterCentre) meter?.Process(ch, centre + offset, DateTime.UtcNow);
            _meterCentre = centre;
        }
    }

    public void Dispose()
    {
        Source.Stop();
        Source.Dispose();
    }
}

/// <summary>
/// Sorgente simulata, per provare tutto senza hardware: rumore e portanti a frequenze assolute
/// impostabili (per esempio il downlink con il suo Doppler vero, e un disturbo fisso), al ritmo reale.
/// </summary>
public sealed class SimSource(double sampleRate = 2_500_000) : ISdrSource
{
    private readonly object _lock = new();
    private readonly Dictionary<string, (double Hz, double Amp)> _signals = new();
    private readonly Dictionary<string, double> _phase = new();
    private readonly Dictionary<string, (float[] Audio, double Rate, double DevHz)> _fm = new();
    private readonly Dictionary<string, double> _fmPos = new();
    private Thread? _thread;
    private volatile bool _run;

    public string Name => "Simulazione";
    public double SampleRate { get; } = sampleRate;
    public long CenterHz { get; private set; }
    public bool Running => _run;
    /// <summary>Rumore: deviazione per componente.</summary>
    public double NoiseLevel { get; set; } = 0.003;

    public void SetCenter(long hz) => CenterHz = hz;
    public void SetGain(int step) { }
    public double PpmCorrection { get; set; }
    /// <summary>Errore simulato del clock (ppm): l'oscillatore reale sta a
    /// <c>HardwareHz(CenterHz, PpmCorrection)·(1+ClockErrorPpm·1e-6)</c>.</summary>
    public double ClockErrorPpm { get; set; }
    private double LoHz => ClockCorrection.HardwareHz(CenterHz, PpmCorrection) * (1 + ClockErrorPpm * 1e-6);

    /// <summary>Aggiunge o sposta una portante; ampiezza 0 la toglie.</summary>
    public void SetSignal(string name, double absHz, double amplitude)
    {
        lock (_lock)
        {
            if (amplitude <= 0) _signals.Remove(name);
            else _signals[name] = (absHz, amplitude);
        }
    }

    /// <summary>
    /// Moltiplica la portante <paramref name="name"/> per un inviluppo reale ripetuto ciclicamente (null lo
    /// toglie): con un inviluppo ±1 è una BPSK a portante soppressa. Sostituisce l'eventuale audio FM.
    /// </summary>
    public void SetBaseband(string name, float[]? envelope, double rate = 48000) =>
        SetFmAudio(name, envelope, rate, double.NaN);

    /// <summary>
    /// Banda base complessa (I,Q interlacciati) attorno a <paramref name="name"/>, ripetuta ciclicamente e allineata
    /// all'ora UTC: il primo campione cade sui multipli della durata (FT4: periodi giusti). Null la toglie.
    /// </summary>
    public void SetBasebandIq(string name, float[]? iq, double rate = 48000)
    {
        lock (_lock)
        {
            if (iq is null) { _cplx.Remove(name); return; }
            _cplx[name] = (iq, rate);
        }
    }

    private readonly Dictionary<string, (float[] Iq, double Rate)> _cplx = [];

    /// <summary>
    /// Modula in FM la portante <paramref name="name"/> con un audio ripetuto ciclicamente (null lo toglie).
    /// Dove l'audio è NaN il trasmettitore è spento. Deviazione NaN: l'audio diventa un inviluppo d'ampiezza (vedi <see cref="SetBaseband"/>).
    /// </summary>
    public void SetFmAudio(string name, float[]? audio, double audioRate = 48000, double deviationHz = 3000)
    {
        lock (_lock)
        {
            if (audio is null || audio.Length == 0) { _fm.Remove(name); _fmPos.Remove(name); }
            else if (!_fm.TryGetValue(name, out var old) || old.Audio != audio || double.IsNaN(old.DevHz) != double.IsNaN(deviationHz))
            {
                _fm[name] = (audio, audioRate, deviationHz);
                _fmPos[name] = 0;
            }
        }
    }

    public void Start(IqHandler handler)
    {
        if (_run) return;
        _run = true;
        _thread = new Thread(() => Loop(handler)) { IsBackground = true, Name = "SimSource" };
        _thread.Start();
    }

    private void Loop(IqHandler handler)
    {
        const int block = 16384;
        var buf = new float[2 * block];
        var rnd = new Random(1);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double begin = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
        long produced = 0;
        while (_run)
        {
            float nl = (float)(NoiseLevel * 1.732);     // uniforme con la stessa deviazione
            for (int k = 0; k < buf.Length; k++) buf[k] = nl * (2 * rnd.NextSingle() - 1);
            (string Name, double Hz, double Amp)[] sig;
            Dictionary<string, (float[] Audio, double Rate, double DevHz)> fm;
            Dictionary<string, (float[] Iq, double Rate)> cplx;
            lock (_lock)
            {
                sig = _signals.Select(kv => (kv.Key, kv.Value.Hz, kv.Value.Amp)).ToArray();
                fm = new(_fm);
                cplx = new(_cplx);
            }
            foreach (var (name, hz, amp) in sig)
            {
                double step = 2 * Math.PI * (hz - LoHz) / SampleRate;
                double ph = _phase.GetValueOrDefault(name);
                if (cplx.TryGetValue(name, out var z))
                {
                    // l'ora del flusso, non quella del PC: se il calcolo resta indietro e poi recupera, resta allineato
                    double adv = z.Rate / SampleRate;
                    int len = z.Iq.Length / 2;
                    double pos = (begin + produced / SampleRate) % (len / z.Rate) * z.Rate;
                    if (pos >= len) pos = 0;
                    for (int k = 0; k < block; k++)
                    {
                        int p = 2 * (int)pos;
                        double c = amp * Math.Cos(ph), s = amp * Math.Sin(ph);
                        buf[2 * k] += (float)(z.Iq[p] * c - z.Iq[p + 1] * s);
                        buf[2 * k + 1] += (float)(z.Iq[p] * s + z.Iq[p + 1] * c);
                        ph += step;
                        pos += adv;
                        if (pos >= len) pos -= len;
                    }
                }
                else if (fm.TryGetValue(name, out var m))
                {
                    // FM: la fase avanza anche della deviazione istantanea (audio ±1 = ±DevHz)
                    double pos = _fmPos.GetValueOrDefault(name), adv = m.Rate / SampleRate;
                    bool env = double.IsNaN(m.DevHz);
                    double kdev = env ? 0 : 2 * Math.PI * m.DevHz / SampleRate;
                    int len = m.Audio.Length;
                    for (int k = 0; k < block; k++)
                    {
                        double v = m.Audio[(int)pos];
                        bool off = double.IsNaN(v);               // trasmettitore spento fra un pacchetto e l'altro
                        double a = off ? 0 : env ? amp * v : amp;
                        buf[2 * k] += (float)(a * Math.Cos(ph));
                        buf[2 * k + 1] += (float)(a * Math.Sin(ph));
                        ph += off ? step : step + kdev * v;
                        pos += adv;
                        if (pos >= len) pos -= len;
                    }
                    _fmPos[name] = pos;
                }
                else
                    for (int k = 0; k < block; k++)
                    {
                        buf[2 * k] += (float)(amp * Math.Cos(ph));
                        buf[2 * k + 1] += (float)(amp * Math.Sin(ph));
                        ph += step;
                    }
                _phase[name] = Math.IEEERemainder(ph, 2 * Math.PI);
            }
            handler(buf, 0);
            produced += block;
            double ahead = produced / SampleRate - clock.Elapsed.TotalSeconds;
            if (ahead > 0.005) Thread.Sleep(TimeSpan.FromSeconds(ahead));
        }
    }

    public void Stop()
    {
        _run = false;
        if (_thread is { } t && t != Thread.CurrentThread) t.Join(1000);
        _thread = null;
    }

    public void Dispose() => Stop();
}
