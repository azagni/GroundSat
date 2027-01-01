// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Decoders;

/// <summary>
/// Decisore con recupero del clock per segnali in banda base NRZ (G3RUH, BPSK dopo il Costas), a pochi
/// campioni per bit. Fase da 0 a 1 per bit, il bit si legge a 1; a ogni passaggio per la soglia la fase si
/// tira verso 0,5. L'istante del passaggio e il valore all'istante di lettura si interpolano linearmente fra
/// due campioni, invece di prendere il campione più vicino.
/// </summary>
internal sealed class ClockSlicer(double step, float threshold = 0, double lockedGain = 0.1, double unlockedGain = 0.5)
{
    private float _prev;
    private int _transitions, _goodTransitions;
    // medie di v e v² negli istanti di lettura, separate per i livelli + e −
    private double _mp = 1, _mp2 = 1, _mn = -1, _mn2 = 1;

    public double Phase { get; private set; }
    /// <summary>Almeno 24 passaggi su 32 entro ±0,2 bit dal punto atteso: c'è un segnale dati.</summary>
    public bool Locked { get; private set; }
    /// <summary>Livello deciso (0/1) a ogni istante di lettura.</summary>
    public event Action<int>? Bit;
    /// <summary>Valore all'istante di lettura (per le decisioni soffici), insieme a <see cref="Bit"/>.</summary>
    public event Action<float>? Soft;

    /// <summary>
    /// SNR dell'occhio (dB) negli ultimi ~50 bit: (semidistanza fra i livelli medi + e −)² sulla varianza
    /// media dei due livelli.
    /// </summary>
    public double SnrDb()
    {
        double v = 0.5 * (Math.Max(0, _mp2 - _mp * _mp) + Math.Max(0, _mn2 - _mn * _mn));
        double half = 0.5 * (_mp - _mn);
        return Math.Min(40, 10 * Math.Log10(half * half / Math.Max(v, 1e-12)));
    }

    public void Sample(float d)
    {
        float a = _prev - threshold, b = d - threshold;
        double p0 = Phase;
        if ((a > 0) != (b > 0))
        {
            double u = a / (a - b);
            double pc = p0 + u * step;
            if (pc >= 1) pc -= 1;
            double err = pc - 0.5;
            _transitions++;
            if (Math.Abs(err) < 0.2) _goodTransitions++;
            Phase -= err * (Locked ? lockedGain : unlockedGain);
            if (_transitions >= 32)
            {
                Locked = _goodTransitions >= 24;
                _transitions = _goodTransitions = 0;
            }
            p0 = Phase;
        }
        Phase = p0 + step;
        if (Phase >= 1)
        {
            Phase -= 1;
            double t = Math.Clamp((1 - p0) / step, 0, 1);
            float v = (float)(_prev + t * (d - _prev)) - threshold;
            const double k = 0.04;
            if (v > 0) { _mp += (v - _mp) * k; _mp2 += (v * v - _mp2) * k; }
            else { _mn += (v - _mn) * k; _mn2 += (v * v - _mn2) * k; }
            Bit?.Invoke(v > 0 ? 1 : 0);
            Soft?.Invoke(v);
        }
        _prev = d;
    }
}

/// <summary>Livelli di linea → (descrambler G3RUH) → NRZI → HDLC.</summary>
internal sealed class Ax25BitChain
{
    private readonly G3ruhScrambler? _scr;
    private readonly HdlcDeframer _hdlc;
    private int _last;

    public event Action<byte[], bool>? Frame;

    public Ax25BitChain(bool g3ruh, bool raw = false)
    {
        _hdlc = new HdlcDeframer(raw);
        _scr = g3ruh ? new G3ruhScrambler() : null;
        _hdlc.Frame += (f, ok) => Frame?.Invoke(f, ok);
    }

    public void Level(int level)
    {
        int l = _scr?.Descramble(level) ?? level;
        _hdlc.Bit(l == _last ? 1 : 0);              // NRZI: nessun cambio = 1
        _last = l;
    }
}

/// <summary>
/// Pubblicazione delle trame comune ai decoder a più decisori: la stessa trama trovata da più catene esce una
/// volta sola (2 s); le trame sbagliate contano solo dalla catena di riferimento con il clock agganciato.
/// </summary>
internal sealed class FramePublisher(string decoder, DecoderStats stats)
{
    private readonly Dictionary<string, DateTime> _recent = new();

    public event Action<DecodedFrame>? Frame;

    public void Publish(byte[] frame, bool ok, bool countBad, double snrDb, string? text = null)
    {
        var now = DateTime.UtcNow;
        if (!ok)
        {
            if (countBad) stats.PendingBad(now);
            return;
        }
        string key = Convert.ToHexString(frame);
        foreach (var old in _recent.Where(kv => (now - kv.Value).TotalSeconds > 2).Select(kv => kv.Key).ToList())
            _recent.Remove(old);
        if (_recent.ContainsKey(key)) return;
        _recent[key] = now;
        stats.Good(now);
        Frame?.Invoke(new DecodedFrame(now, true, decoder, frame, text ?? Ax25.ToText(frame), snrDb));
    }
}
