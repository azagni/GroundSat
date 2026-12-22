// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using System.Text;
using GroundSat.Core.Sdr;

namespace GroundSat.Core.Decoders;

/// <summary>Decoder che mostra un oscilloscopio (inviluppo nel tempo) invece del diagramma a occhio.</summary>
public interface IScopeSource
{
    /// <summary>Ultimi campioni dell'inviluppo, dal più vecchio, con la soglia a 0 (segno + = tono presente).</summary>
    float[] Scope();
}

/// <summary>
/// Decoder CW per i beacon dei satelliti. Dal canale complesso dell'SDR (in CW ±800 Hz dal cursore; in USB
/// da −300 a +2700 Hz, in LSB il contrario: tutta la banda che si ascolta, vedi <see cref="SetIqMode"/>)
/// oppure dall'audio della radio in CW/USB (nota fra 400 e 1400 Hz).
/// <list type="bullet">
/// <item>Banda base complessa a ~4000 campioni/s; ogni 0,25 s una FFT di 1 s (risoluzione 1 Hz) trova la
/// nota: in tutto il campo finché non c'è, poi entro ±40 Hz da quella seguita (Doppler residuo). Il canale
/// lavora con un secondo di ritardo, così non si perde l'inizio della trasmissione.</item>
/// <item>Oscillatore sulla nota, passa-basso a 40 Hz (banda 80 Hz), inviluppo a 500 campioni/s.</item>
/// <item>Livelli del tono e del rumore seguiti separatamente, soglia a metà con isteresi; le transizioni
/// più corte di un quarto di punto si ignorano.</item>
/// <item>Velocità adattiva: le durate dei segni si dividono in due gruppi (punti e linee, rapporto atteso
/// 3); il punto è la media pesata dei punti e di un terzo delle linee.</item>
/// <item>Spazi: sotto 2 punti dentro la lettera, sotto 5 fra lettere, oltre fra parole; una pausa di
/// 1,5 s (almeno 14 punti, o 60 caratteri) chiude la riga del registro.</item>
/// </list>
/// </summary>
public sealed class CwDecoder : IAudioDecoder, IIqDecoder
{
    private const double Fs2Target = 4000, EnvRate = 500, LpHz = 40;
    private const double AudioCenter = 900, AudioSearch = 500, TrackHz = 40;
    private const int FftN = 4096;

    private readonly double _fs;
    private readonly FrequencyShifter _mix;
    private readonly Decimator _dec;
    private readonly double _fs2;
    private float[] _work = [], _out = [];
    private bool _audio;
    // finestra di ricerca dall'SDR: centro (Hz dal cursore) e semiampiezza
    private readonly FrequencyShifter _iqMix;
    private double _iqCenter, _iqSearch = 800;
    private volatile int _iqModeReq = -1;

    // ricerca della nota
    private readonly Fft _fft = new(FftN);
    private readonly Complex[] _ring = new Complex[FftN];
    private readonly Complex[] _buf = new Complex[FftN];
    private readonly double[] _win = new double[FftN];
    private readonly double[] _avg = new double[FftN];
    private int _rpos, _rfill, _sinceFft;
    private double _toneHz = double.NaN;          // nota seguita, relativa al centro della banda base
    private double _peakDb;

    // filtro di canale sulla nota e inviluppo
    private double _ph;
    private readonly float[] _lp;
    private readonly float[] _hi, _hq;
    private int _lpos, _envDiv, _envCount;
    private double _envAcc;

    // livelli e decisione
    private double _sig = double.NaN, _noise = double.NaN;
    private int _warm;
    private bool _state;
    private int _candRun, _run;                   // campioni d'inviluppo: transizione candidata, stato attuale
    private double _dotMs;
    private readonly List<double> _marks = [], _gaps = [];
    // segni e pause della riga in corso: alla fine la riga si ridecodifica con la velocità stimata
    private readonly List<(bool Mark, double Ms)> _elements = [];
    private readonly StringBuilder _symbol = new(), _line = new();
    private bool _wordPending;
    private readonly FramePublisher _pub;
    private double _lineSnr;
    private int _lineSnrN;

    // per il pannello: inviluppo e spettrogramma sullo stesso segnale ritardato, una colonna ogni ScopePerColumn campioni
    private const int MonitorFft = 256, MonitorKeep = 1024;
    /// <summary>Campioni dell'inviluppo per ogni colonna dello spettrogramma (20 ms).</summary>
    public const int ScopePerColumn = 10;
    private readonly float[] _scope = new float[16384];
    private int _spos;
    private readonly Fft _mfft = new(MonitorFft);
    private readonly Complex[] _mring = new Complex[MonitorFft], _mbuf = new Complex[MonitorFft];
    private readonly float[]?[] _cols = new float[]?[MonitorKeep];
    private readonly Lock _msync = new();
    private int _mpos, _colDiv, _colCount, _colSpos;
    private double _mfloor = double.NaN;

    public string Name { get; }
    public double SampleRate => _fs;
    public DecoderStats Stats { get; } = new();
    /// <summary>Velocità stimata (parole al minuto, PARIS: punto = 1200/wpm ms).</summary>
    public double Wpm => 1200 / _dotMs;
    /// <summary>Nota seguita (Hz: in audio la frequenza del tono, dall'SDR lo scostamento dal centro), NaN se non c'è.</summary>
    public double ToneHz => double.IsNaN(_toneHz) ? double.NaN : _toneHz + (_audio ? AudioCenter : _iqCenter);
    /// <summary>Ultima nota seguita (come <see cref="ToneHz"/>, ma resta dopo la fine della trasmissione).</summary>
    public double LastToneHz { get; private set; } = double.NaN;

    /// <summary>
    /// Dove cercare la nota nel canale dell'SDR, secondo il modo del demodulatore: in USB e LSB il cursore è sulla
    /// portante soppressa e il beacon sta nella banda laterale; negli altri modi sta attorno al cursore. Si può
    /// chiamare da un altro thread; vale dal blocco successivo.
    /// </summary>
    public void SetIqMode(DemodMode mode) => _iqModeReq = (int)mode;

    private void ApplyIqMode()
    {
        int req = _iqModeReq;
        if (req < 0) return;
        _iqModeReq = -1;
        (double center, double search) = (DemodMode)req switch
        {
            DemodMode.Usb => (1200.0, 1500.0),
            DemodMode.Lsb => (-1200.0, 1500.0),
            _ => (0.0, 800.0),
        };
        if (center == _iqCenter && search == _iqSearch) return;
        Lose();                                           // la riga in corso si chiude con la vecchia finestra
        (_iqCenter, _iqSearch) = (center, search);
        _iqMix.OffsetHz = center;
        Array.Clear(_ring);
        Array.Clear(_avg);
        _rfill = 0;
        lock (_msync) Array.Clear(_cols);                 // le colonne vecchie hanno un'altra scala
        _mfloor = double.NaN;
    }
    /// <summary>
    /// Testo della riga in corso, non ancora nel registro, con in coda i punti e le linee della lettera che
    /// sta arrivando («·−»). Vuoto fra una riga e l'altra; si può leggere da un altro thread.
    /// </summary>
    public string Pending => Volatile.Read(ref _pending);
    private string _pending = "";

    private void UpdatePending() =>
        Volatile.Write(ref _pending, _line.Length == 0 && _symbol.Length == 0 ? ""
            : _line + (_symbol.Length > 0 ? (_line.Length > 0 && _line[^1] != ' ' ? " " : "") + _symbol.ToString().Replace('.', '·').Replace('-', '−') : ""));

    public event Action<DecodedFrame>? Frame
    {
        add => _pub.Frame += value;
        remove => _pub.Frame -= value;
    }

    public CwDecoder(double sampleRate, double wpmHint = 20, string name = DecoderCatalog.Cw)
    {
        _fs = sampleRate;
        Name = name;
        _pub = new FramePublisher(name, Stats);
        _dotMs = 1200 / Math.Clamp(wpmHint, 5, 50);
        int factor = Math.Max(1, (int)Math.Round(sampleRate / Fs2Target));
        _fs2 = sampleRate / factor;
        _dec = new Decimator(factor);
        _mix = new FrequencyShifter(sampleRate) { OffsetHz = AudioCenter };
        _iqMix = new FrequencyShifter(sampleRate);
        int n = ((int)(_fs2 / LpHz * 2)) | 1;
        _lp = Decimator.LowPass(n, LpHz / _fs2);
        _hi = new float[2 * n];
        _hq = new float[2 * n];
        _envDiv = Math.Max(1, (int)Math.Round(_fs2 / EnvRate));
        for (int i = 0; i < FftN; i++) _win[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftN - 1));
    }

    private double EnvHz => _fs2 / _envDiv;

    /// <summary>Audio della radio (CW o USB): la nota si cerca fra 400 e 1400 Hz.</summary>
    public void Process(ReadOnlySpan<float> audio)
    {
        _audio = true;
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
        _mix.Process(w);                                  // la nota di 900 Hz va a 0
        Baseband(w);
    }

    /// <summary>Canale complesso dell'SDR, I,Q interlacciati, centrato sul cursore.</summary>
    public void ProcessIq(ReadOnlySpan<float> iq)
    {
        _audio = false;
        ApplyIqMode();
        if (_work.Length < iq.Length) _work = new float[iq.Length];
        var w = _work.AsSpan(0, iq.Length);
        iq.CopyTo(w);
        float acc = 0;
        for (int k = 0; k < iq.Length; k++) acc += iq[k] * iq[k];
        if (iq.Length > 0) Stats.Level = MathF.Sqrt(acc / (iq.Length / 2));
        if (_iqCenter != 0) _iqMix.Process(w);
        Baseband(w);
    }

    private void Baseband(Span<float> w)
    {
        int need = w.Length / 2 / _dec.Factor + 2;
        if (_out.Length < 2 * need) _out = new float[2 * need];
        int m = _dec.Process(w, _out);
        int n = _lp.Length;
        var taps = new ReadOnlySpan<float>(_lp);
        for (int k = 0; k < m; k++)
        {
            // il canale lavora sul campione di un secondo prima (il più vecchio della memoria della FFT):
            // quando la nota si aggancia, anche il primo secondo di manipolazione è ancora da decodificare
            var old = _ring[_rpos];
            float zi = (float)old.Real, zq = (float)old.Imaginary;
            _ring[_rpos] = new Complex(_out[2 * k], _out[2 * k + 1]);
            _rpos = (_rpos + 1) & (FftN - 1);
            if (_rfill < FftN) _rfill++;
            if (++_sinceFft >= FftN / 4 && _rfill == FftN)
            {
                _sinceFft = 0;
                FindTone();
            }
            bool full = _rfill >= FftN, tone = full && !double.IsNaN(_toneHz);
            _mring[_mpos] = old;
            _mpos = (_mpos + 1) & (MonitorFft - 1);
            if (tone)
            {
                _ph -= 2 * Math.PI * _toneHz / _fs2;
                if (_ph < -Math.PI) _ph += 2 * Math.PI;
                float c = (float)Math.Cos(_ph), s = (float)Math.Sin(_ph);
                _hi[_lpos] = _hi[_lpos + n] = zi * c - zq * s;
                _hq[_lpos] = _hq[_lpos + n] = zi * s + zq * c;
                if (++_lpos == n) _lpos = 0;
            }
            if (++_envCount < _envDiv) continue;
            _envCount = 0;
            if (full && ++_colDiv >= ScopePerColumn)
            {
                _colDiv = 0;
                Column();
            }
            if (!tone) { Trace(-0.5); continue; }           // il tempo scorre anche senza nota
            float i = System.Numerics.Tensors.TensorPrimitives.Dot(taps, new ReadOnlySpan<float>(_hi, _lpos, n));
            float q = System.Numerics.Tensors.TensorPrimitives.Dot(taps, new ReadOnlySpan<float>(_hq, _lpos, n));
            Envelope(Math.Sqrt(i * i + q * q));
        }
        Stats.Locked = !double.IsNaN(_toneHz) && Spread() > 2.5;
    }

    /// <summary>Rapporto fra livello del tono e del rumore nell'inviluppo.</summary>
    private double Spread() => double.IsNaN(_sig) ? 0 : _sig / Math.Max(_noise, 1e-12);

    /// <summary>Spettro di potenza dell'ultimo secondo, mediato; la riga più alta nel campo ammesso.</summary>
    private void FindTone()
    {
        for (int k = 0; k < FftN; k++) _buf[k] = _ring[(_rpos + k) & (FftN - 1)] * _win[k];
        _fft.Transform(_buf);
        for (int k = 0; k < FftN; k++) _avg[k] = 0.6 * _avg[k] + 0.4 * _buf[k].Magnitude * _buf[k].Magnitude;
        double binHz = _fs2 / FftN;
        double lo, hi;
        if (double.IsNaN(_toneHz)) { lo = -(_audio ? AudioSearch : _iqSearch); hi = -lo; }
        else { lo = _toneHz - TrackHz; hi = _toneHz + TrackHz; }
        int a = (int)Math.Ceiling(lo / binHz), b = (int)Math.Floor(hi / binHz);
        double best = 0;
        int bi = 0;
        var vals = new List<double>(b - a + 1);
        for (int k = a; k <= b; k++)
        {
            double v = _avg[(k + FftN) & (FftN - 1)];
            vals.Add(v);
            if (v > best) { best = v; bi = k; }
        }
        // rumore: mediana dello spettro in tutto il campo di ricerca
        var all = new List<double>();
        double span = _audio ? AudioSearch : _iqSearch;
        for (int k = (int)(-span / binHz); k <= (int)(span / binHz); k++) all.Add(_avg[(k + FftN) & (FftN - 1)]);
        all.Sort();
        double med = Math.Max(all[all.Count / 2], 1e-30);
        _peakDb = 10 * Math.Log10(best / med);
        if (_peakDb < 13)
        {
            // niente nota (o persa): si torna a cercare in tutto il campo
            if (!double.IsNaN(_toneHz) && _peakDb < 8) Lose();
            return;
        }
        double y0 = _avg[(bi - 1 + FftN) & (FftN - 1)], y1 = best, y2 = _avg[(bi + 1 + FftN) & (FftN - 1)];
        double den = y0 - 2 * y1 + y2;
        double frac = Math.Abs(den) > 1e-30 ? Math.Clamp(0.5 * (y0 - y2) / den, -0.5, 0.5) : 0;
        double f = (bi + frac) * binHz;
        _toneHz = double.IsNaN(_toneHz) ? f : 0.5 * _toneHz + 0.5 * f;
        LastToneHz = ToneHz;
    }

    private void Lose()
    {
        _toneHz = double.NaN;
        _sig = _noise = double.NaN;
        _warm = 0;
        EndLine(force: true);
    }

    private void Envelope(double e)
    {
        // livelli: il tono sale subito e scende in ~3 s, il rumore scende subito e sale in ~3 s;
        // ognuno si aggiorna solo dal proprio lato della soglia
        double kSlow = 1 / (EnvHz * 3), kFast = 1 / (EnvHz * 0.02);
        // assestamento (0,2 s, il filtro parte da zero): il rumore è la media dell'inviluppo
        if (_warm < EnvHz * 0.2)
        {
            _warm++;
            _noise = double.IsNaN(_noise) || _warm < EnvHz * 0.05 ? e : _noise + (e - _noise) / _warm;
            Trace(-0.5);
            return;
        }
        if (double.IsNaN(_sig))
        {
            // in attesa del primo segno: solo il rumore, finché l'inviluppo non lo supera di 12 dB
            _noise += (e - _noise) * (e < _noise ? kFast * 0.2 : kSlow);
            if (e < 4 * _noise)
            {
                Trace(e / Math.Max(_noise, 1e-12) / 4 - 0.5);
                return;
            }
            _sig = e;
        }
        double thr = _noise + 0.5 * (_sig - _noise), hyst = 0.1 * (_sig - _noise);
        if (e > thr)
        {
            _sig += (e - _sig) * (e > _sig ? kFast : kSlow * 0.3);
            _noise += (e - _noise) * kSlow * 0.05;
        }
        else
        {
            _noise += (e - _noise) * (e < _noise ? kFast * 0.2 : kSlow);
            _sig += (e - _sig) * kSlow * 0.1;
        }
        Trace((e - thr) / Math.Max(_sig - _noise, 1e-12));

        bool raw = _state ? e > thr - hyst : e > thr + hyst;
        if (Spread() < 2.5) raw = false;                          // tono troppo debole: si tace
        // una transizione vale se dura almeno un quarto di punto (minimo 6 ms)
        _run++;
        _candRun = raw != _state ? _candRun + 1 : 0;
        if (_candRun * 1000 / EnvHz >= Math.Max(6, _dotMs / 4))
        {
            double ms = (_run - _candRun) * 1000 / EnvHz;
            if (_state) Mark(ms);
            else if (_elements.Count > 0)
            {
                _elements.Add((false, ms));
                if (ms < 2 * _dotMs) { _gaps.Add(ms); if (_gaps.Count > 40) _gaps.RemoveAt(0); }
            }
            _state = raw;
            _run = _candRun;
            _candRun = 0;
            if (_state) { _lineSnr += 20 * Math.Log10(Spread()); _lineSnrN++; }
        }
        if (!_state) Silence(_run - _candRun);
    }

    private void Mark(double ms)
    {
        bool dash = ms > 2 * _dotMs;
        _symbol.Append(dash ? '-' : '.');
        UpdatePending();
        _elements.Add((true, ms));
        _marks.Add(ms);
        if (_marks.Count > 40) _marks.RemoveAt(0);
        Retime();
    }

    /// <summary>Stima del punto dai segni recenti (due gruppi: punti e linee).</summary>
    private void Retime()
    {
        if (_marks.Count < 6) return;
        var m = _marks.OrderBy(x => x).ToArray();
        double c1 = m[0], c2 = m[^1];
        for (int it = 0; it < 8; it++)
        {
            double s1 = 0, s2 = 0;
            int n1 = 0, n2 = 0;
            foreach (double x in m)
                if (Math.Abs(x - c1) <= Math.Abs(x - c2)) { s1 += x; n1++; } else { s2 += x; n2++; }
            if (n1 > 0) c1 = s1 / n1;
            if (n2 > 0) c2 = s2 / n2;
            if (n1 == 0 || n2 == 0) break;
        }
        double dot;
        if (c2 / c1 > 2 && c2 / c1 < 4.5)
        {
            int n1 = m.Count(x => Math.Abs(x - c1) <= Math.Abs(x - c2)), n2 = m.Length - n1;
            dot = (n1 * c1 + n2 * c2 / 3) / (n1 + n2);
        }
        else
        {
            // un solo gruppo: punti o linee, secondo la stima precedente
            double mean = m.Average();
            dot = Math.Abs(mean - _dotMs) < Math.Abs(mean / 3 - _dotMs) ? mean : mean / 3;
        }
        // il filtro accorcia i segni e allunga le pause della stessa quantità: con almeno 4 pause dentro le
        // lettere si fa la media fra il punto dei segni e quello delle pause
        if (_gaps.Count >= 4)
        {
            double g = _gaps.Where(x => x < 2 * dot).DefaultIfEmpty(dot).Average();
            dot = 0.5 * (dot + g);
        }
        _dotMs = Math.Clamp(0.7 * _dotMs + 0.3 * dot, 24, 240);           // 50…5 wpm
    }

    /// <summary>Pausa in corso di <paramref name="run"/> campioni: chiude lettera, parola, riga.</summary>
    private void Silence(int run)
    {
        double ms = run * 1000 / EnvHz;
        if (_symbol.Length > 0 && ms > 2 * _dotMs)
        {
            _line.Append(Morse.Decode(_symbol.ToString()));
            _symbol.Clear();
            _wordPending = true;
            UpdatePending();
        }
        if (_wordPending && ms > 5 * _dotMs)
        {
            if (_line.Length > 0 && _line[^1] != ' ') _line.Append(' ');
            _wordPending = false;
            if (_line.Length >= 60) EndLine(force: false);
        }
        if (ms > Math.Max(1500, 14 * _dotMs) && _line.Length > 0) EndLine(force: false);
    }

    /// <summary>Scarto massimo dei tempi (vedi <see cref="Regularity"/>) per pubblicare una riga.</summary>
    internal const double MaxSpread = 0.22;

    private void EndLine(bool force)
    {
        if (force && _symbol.Length > 0)
        {
            _line.Append(Morse.Decode(_symbol.ToString()));
            _symbol.Clear();
        }
        var (spread, _, nEl) = Regularity(_elements, _dotMs);
        string text = (_elements.Count > 0 ? Decode(_elements, _dotMs) : _line.ToString()).Trim();
        _elements.Clear();
        _line.Clear();
        _wordPending = false;
        UpdatePending();
        if (text.Length == 0) return;
        // non è CW: tempi sparsi (portante che sfarfalla, disturbi) o quasi tutti caratteri non riconosciuti.
        // Il CW vero, anche battuto a mano con il ±20 %, sta sotto 0,10; lo sfarfallio sopra 0,28
        int unknown = text.Count(c => c == '*'), letters = text.Count(c => c != ' ');
        if ((nEl >= 6 && spread > MaxSpread) || 2 * unknown > letters)
        {
            _lineSnr = 0;
            _lineSnrN = 0;
            return;
        }
        double snr = _lineSnrN > 0 ? _lineSnr / _lineSnrN : double.NaN;
        _lineSnr = 0;
        _lineSnrN = 0;
        _pub.Publish(Encoding.ASCII.GetBytes(text), true, false, snr, $"[{Wpm:0} wpm] {text}");
    }

    /// <summary>
    /// Regolarità dei tempi di una riga: scarto medio |ln(durata / media del suo gruppo)| di segni (punti,
    /// linee) e pause dentro le lettere, e rapporto linea/punto. Il CW vero sta attorno a 1 e 3 punti; uno
    /// sfarfallio della portante (QSB rapido, disturbi) ha durate sparse.
    /// </summary>
    internal static (double Spread, double Ratio, int N) Regularity(IReadOnlyList<(bool Mark, double Ms)> el, double dotMs)
    {
        var dots = new List<double>(); var dashes = new List<double>(); var gaps = new List<double>();
        foreach (var (mark, ms) in el)
        {
            if (mark) (ms > 2 * dotMs ? dashes : dots).Add(ms);
            else if (ms < 2 * dotMs) gaps.Add(ms);
        }
        double sum = 0; int n = 0;
        foreach (var g in new[] { dots, dashes, gaps })
        {
            if (g.Count == 0) continue;
            double m = Math.Exp(g.Average(x => Math.Log(x)));
            foreach (var x in g) { sum += Math.Abs(Math.Log(x / m)); n++; }
        }
        double ratio = dots.Count > 0 && dashes.Count > 0 ? dashes.Average() / dots.Average() : double.NaN;
        return (n > 0 ? sum / n : double.NaN, ratio, n);
    }

    /// <summary>Testo da una sequenza di segni e pause con il punto di <paramref name="dotMs"/>.</summary>
    internal static string Decode(IReadOnlyList<(bool Mark, double Ms)> el, double dotMs)
    {
        var sb = new StringBuilder();
        var sym = new StringBuilder();
        foreach (var (mark, ms) in el)
        {
            if (mark) { sym.Append(ms > 2 * dotMs ? '-' : '.'); continue; }
            if (ms < 2 * dotMs || sym.Length == 0) continue;
            sb.Append(Morse.Decode(sym.ToString()));
            sym.Clear();
            if (ms > 5 * dotMs) sb.Append(' ');
        }
        if (sym.Length > 0) sb.Append(Morse.Decode(sym.ToString()));
        return sb.ToString();
    }

    // ---- pannello: inviluppo e spettrogramma

    private void Trace(double v)
    {
        _scope[_spos] = (float)v;
        _spos = (_spos + 1) & (_scope.Length - 1);
    }

    /// <summary>
    /// Una colonna: FFT degli ultimi 64 ms del segnale ritardato (righe di 15,6 Hz) nel campo di ricerca, in dB sopra
    /// il rumore (mediana, seguita lentamente).
    /// </summary>
    private void Column()
    {
        for (int k = 0; k < MonitorFft; k++)
            _mbuf[k] = _mring[(_mpos + k) & (MonitorFft - 1)] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * (k + 0.5) / MonitorFft));
        _mfft.Transform(_mbuf);
        int half = (int)Math.Round((_audio ? AudioSearch : _iqSearch) / (_fs2 / MonitorFft));
        var col = new float[2 * half + 1];
        for (int k = -half; k <= half; k++)
        {
            var z = _mbuf[(k + MonitorFft) & (MonitorFft - 1)];
            col[k + half] = (float)(10 * Math.Log10(z.Real * z.Real + z.Imaginary * z.Imaginary + 1e-20));
        }
        var sorted = (float[])col.Clone();
        Array.Sort(sorted);
        double med = sorted[half];
        _mfloor = double.IsNaN(_mfloor) || Math.Abs(med - _mfloor) > 15 ? med : _mfloor + 0.04 * (med - _mfloor);
        for (int k = 0; k < col.Length; k++) col[k] -= (float)_mfloor;
        lock (_msync)
        {
            _cols[_colCount++ & (MonitorKeep - 1)] = col;
            _colSpos = _spos;
        }
    }

    /// <summary>Colonne prodotte finora: cambia quando c'è da ridisegnare.</summary>
    public int MonitorCount => Volatile.Read(ref _colCount);

    /// <summary>Campo di ricerca della nota (Hz), con lo stesso zero di <see cref="ToneHz"/>.</summary>
    public (double Lo, double Hi) SearchRange => _audio ? (AudioCenter - AudioSearch, AudioCenter + AudioSearch)
                                                        : (_iqCenter - _iqSearch, _iqCenter + _iqSearch);
    /// <summary>
    /// Nota che si sente per una frequenza di <see cref="ToneHz"/> o <see cref="SearchRange"/>: in CW lo scostamento dal
    /// cursore più i 700 Hz del BFO, in USB lo scostamento, in LSB il suo opposto; dall'audio è già la nota.
    /// </summary>
    public double HeardHz(double hz) => _audio || _iqCenter > 0 ? hz : _iqCenter < 0 ? -hz : hz + Demodulator.CwPitchHz;

    /// <summary>Ingresso audio (nota assoluta) invece dell'SDR (nota rispetto al cursore).</summary>
    public bool AudioInput => _audio;

    /// <summary>Tono sul rumore nel filtro del decoder, in questo momento (dB); NaN senza nota.</summary>
    public double SnrDb => double.IsNaN(_toneHz) || double.IsNaN(_sig) ? double.NaN : 20 * Math.Log10(Math.Max(Spread(), 1e-3));

    /// <summary>
    /// Ultime <paramref name="n"/> colonne (dB sul rumore, dalla frequenza più bassa del campo alla più alta; null dove
    /// non ce n'è) e i campioni dell'inviluppo negli stessi istanti, <see cref="ScopePerColumn"/> per colonna.
    /// </summary>
    public (float[]?[] Columns, float[] Scope) Monitor(int n)
    {
        n = Math.Clamp(n, 1, MonitorKeep);
        var cols = new float[]?[n];
        var sc = new float[n * ScopePerColumn];
        lock (_msync)
        {
            for (int i = 0; i < n; i++) cols[i] = _colCount - n + i is >= 0 and var c ? _cols[c & (MonitorKeep - 1)] : null;
            for (int i = 0; i < sc.Length; i++) sc[i] = _scope[(_colSpos - sc.Length + i) & (_scope.Length - 1)];
        }
        return (cols, sc);
    }
}

/// <summary>Codice Morse internazionale (ITU-R M.1677): lettere, cifre, punteggiatura, alcuni segnali di servizio.</summary>
public static class Morse
{
    private static readonly Dictionary<char, string> Codes = new()
    {
        ['A'] = ".-", ['B'] = "-...", ['C'] = "-.-.", ['D'] = "-..", ['E'] = ".", ['F'] = "..-.", ['G'] = "--.",
        ['H'] = "....", ['I'] = "..", ['J'] = ".---", ['K'] = "-.-", ['L'] = ".-..", ['M'] = "--", ['N'] = "-.",
        ['O'] = "---", ['P'] = ".--.", ['Q'] = "--.-", ['R'] = ".-.", ['S'] = "...", ['T'] = "-", ['U'] = "..-",
        ['V'] = "...-", ['W'] = ".--", ['X'] = "-..-", ['Y'] = "-.--", ['Z'] = "--..",
        ['0'] = "-----", ['1'] = ".----", ['2'] = "..---", ['3'] = "...--", ['4'] = "....-", ['5'] = ".....",
        ['6'] = "-....", ['7'] = "--...", ['8'] = "---..", ['9'] = "----.",
        ['.'] = ".-.-.-", [','] = "--..--", ['?'] = "..--..", ['\''] = ".----.", ['/'] = "-..-.", ['('] = "-.--.",
        [')'] = "-.--.-", [':'] = "---...", ['='] = "-...-", ['+'] = ".-.-.", ['-'] = "-....-", ['"'] = ".-..-.",
        ['@'] = ".--.-.", ['&'] = ".-...",
    };

    private static readonly Dictionary<string, string> Table = BuildTable();

    private static Dictionary<string, string> BuildTable()
    {
        var t = Codes.ToDictionary(kv => kv.Value, kv => kv.Key.ToString());
        t["...-.-"] = "<SK>";
        t["........"] = "<HH>";
        t["...-."] = "<SN>";
        return t;
    }

    /// <summary>Carattere per una sequenza di punti e linee; «*» se sconosciuta.</summary>
    public static string Decode(string code) => Table.TryGetValue(code, out var c) ? c : "*";

    /// <summary>Punti e linee di un carattere (maiuscolo), null se non c'è.</summary>
    public static string? Encode(char c) => Codes.TryGetValue(char.ToUpperInvariant(c), out var s) ? s : null;

    /// <summary>
    /// Inviluppo di prova (0…1) per un testo a <paramref name="wpm"/>, fronti a coseno rialzato di 5 ms:
    /// punto 1, linea 3, spazio interno 1, fra lettere 3, fra parole 7 (PARIS).
    /// </summary>
    public static float[] Keying(string text, double wpm, double rate, double leadSec = 0.5, double tailSec = 0.5, double jitter = 0, int seed = 1)
    {
        double dot = 1.2 / wpm;
        var rnd = new Random(seed);
        var seg = new List<(bool On, double Sec)> { (false, leadSec) };
        double J() => 1 + jitter * (2 * rnd.NextDouble() - 1);
        foreach (string word in text.ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg.Count > 1) seg.Add((false, 7 * dot * J()));
            bool firstChar = true;
            foreach (char ch in word)
            {
                var code = Encode(ch);
                if (code is null) continue;
                if (!firstChar) seg.Add((false, 3 * dot * J()));
                firstChar = false;
                for (int i = 0; i < code.Length; i++)
                {
                    if (i > 0) seg.Add((false, dot * J()));
                    seg.Add((true, (code[i] == '-' ? 3 : 1) * dot * J()));
                }
            }
        }
        seg.Add((false, tailSec));
        double total = seg.Sum(s => s.Sec);
        var y = new float[(int)(total * rate) + 1];
        double t0 = 0;
        int rise = Math.Max(1, (int)(0.005 * rate));
        foreach (var (on, sec) in seg)
        {
            int a = (int)(t0 * rate), b = (int)((t0 + sec) * rate);
            if (on)
                for (int k = a; k < b && k < y.Length; k++)
                {
                    int d = Math.Min(k - a, b - 1 - k);
                    y[k] = d >= rise ? 1f : (float)(0.5 - 0.5 * Math.Cos(Math.PI * d / rise));
                }
            t0 += sec;
        }
        return y;
    }
}
