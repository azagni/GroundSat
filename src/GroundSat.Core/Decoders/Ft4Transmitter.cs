// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Cat;

namespace GroundSat.Core.Decoders;

/// <summary>Uscita audio verso la radio.</summary>
public interface ITxAudio : IDisposable
{
    /// <summary>Suona i campioni (48 kHz) dopo <paramref name="delayS"/> secondi; torna subito.</summary>
    void Play(float[] samples, double delayS);
    /// <summary>Livello, 0…1; vale anche mentre suona.</summary>
    double Level { set; }
    /// <summary>Tace subito.</summary>
    void Stop();
}

/// <summary>
/// Trasmettitore FT4: nei periodi pari o dispari mette la radio in trasmissione, suona il messaggio a 0,5 s dall'inizio e
/// torna in ricezione. Ha un filo di temporizzazione proprio, indipendente dall'interfaccia, e un limite di
/// <see cref="MaxKeyS"/> secondi oltre il quale il PTT cade comunque.
/// </summary>
public sealed class Ft4Transmitter : IDisposable
{
    public const double Fs = 48000, MaxKeyS = 7, MaxTuneS = 8;
    private enum State { Idle, Keyed, Playing, Tuning }

    private readonly IPtt _ptt;
    private readonly ITxAudio _audio;
    private readonly Func<string?> _message;
    private readonly Func<DateTime> _clock;
    private readonly object _l = new();
    private readonly Timer? _timer;
    private State _state;
    private double _keyed, _end;
    private string _text = "";
    private DateTime _slotUtc;
    private bool _enabled, _disposed;

    /// <summary>Trasmette nei periodi pari (secondi 0, 15, 30, 45 del minuto) o dispari.</summary>
    public bool Even { get; set; } = true;
    public double FreqHz { get; set; } = 1500;
    /// <summary>Livello audio, 0…1.</summary>
    public double Level { set => _audio.Level = Math.Clamp(value, 0, 1); }
    public bool Enabled { get { lock (_l) return _enabled; } set { lock (_l) _enabled = value && !_disposed; } }
    public bool Transmitting { get { lock (_l) return _state != State.Idle; } }
    public bool Tuning { get { lock (_l) return _state == State.Tuning; } }
    /// <summary>Messaggio in aria ("" se non trasmette un messaggio).</summary>
    public string OnAir { get { lock (_l) return _state == State.Playing ? _text : ""; } }

    /// <summary>Messaggio partito: testo, inizio del periodo, frequenza audio.</summary>
    public event Action<string, DateTime, double>? Started;
    /// <summary>Messaggio trasmesso fino in fondo.</summary>
    public event Action<string>? Completed;
    /// <summary>Trasmissione impossibile o interrotta: motivo. Il trasmettitore si è disabilitato.</summary>
    public event Action<string>? Failed;

    /// <param name="ptt">Comando di trasmissione.</param>
    /// <param name="audio">Uscita audio.</param>
    /// <param name="message">Che cosa trasmettere adesso (null: niente); chiamata dal filo di temporizzazione.</param>
    /// <param name="clock">Orologio per le prove; null: quello del PC, con il temporizzatore interno.</param>
    public Ft4Transmitter(IPtt ptt, ITxAudio audio, Func<string?> message, Func<DateTime>? clock = null)
    {
        (_ptt, _audio, _message) = (ptt, audio, message);
        _clock = clock ?? (() => DateTime.UtcNow);
        if (clock is null) _timer = new Timer(_ => { if (Monitor.TryEnter(_l)) try { Step(); } finally { Monitor.Exit(_l); } }, null, 20, 20);
    }

    /// <summary>Un passo di temporizzazione (ogni ~20 ms).</summary>
    public void Step()
    {
        List<Action> after = [];
        lock (_l)
        {
            if (_disposed) return;
            double now = (_clock() - DateTime.UnixEpoch).TotalSeconds;
            long slot = (long)Math.Floor(now / Ft4Codec.SlotS);
            double t = now - slot * Ft4Codec.SlotS;
            try
            {
                switch (_state)
                {
                    case State.Idle:
                        if (!_enabled || (slot % 2 == 0) != Even || t > 0.3 || _message() is null) return;
                        _ptt.Set(true);
                        (_state, _keyed, _slotUtc) = (State.Keyed, now, DateTime.UnixEpoch.AddSeconds(slot * Ft4Codec.SlotS));
                        break;
                    case State.Keyed:
                        if (now < _keyed || now - _keyed > 1.2) { Fail("il PTT non risponde", after); break; }
                        if (t < 0.33) return;
                        // il messaggio si sceglie adesso: la decodifica del periodo appena finito può averlo cambiato
                        if (!_enabled || _message() is not { } text || FtxMessage.Encode(text) is not { } bits) { Release(); break; }
                        if (!_ptt.IsOn) return;
                        _audio.Play(Samples(bits, FreqHz), Math.Max(0, 0.5 - t));
                        _text = text;
                        _end = Math.Max(now, now + 0.5 - t) + Ft4Codec.DurationS + 0.08;
                        _state = State.Playing;
                        double f = FreqHz;
                        var utc = _slotUtc;
                        after.Add(() => Started?.Invoke(text, utc, f));
                        break;
                    case State.Playing:
                        if (now - _keyed > MaxKeyS || now < _keyed) { Fail("limite di tempo in trasmissione", after); break; }
                        if (now < _end) return;
                        string sent = _text;
                        Release();
                        after.Add(() => Completed?.Invoke(sent));
                        break;
                    case State.Tuning:
                        if (now - _keyed >= MaxTuneS || now < _keyed) Release();
                        break;
                }
            }
            catch (Exception ex) { Fail(ex.Message, after); }
        }
        foreach (var a in after) a();
    }

    /// <summary>Audio di un messaggio a 48 kHz, a fondo scala.</summary>
    public static float[] Samples(byte[] bits, double freqHz)
    {
        var (ph, am) = Ft4Codec.Waveform(Ft4Codec.Tones(bits), freqHz, Fs);
        var y = new float[ph.Length];
        for (int i = 0; i < y.Length; i++) y[i] = (float)(am[i] * Math.Sin(ph[i]));
        return y;
    }

    /// <summary>Portante per accordare: al più <see cref="MaxTuneS"/> secondi.</summary>
    public void Tune()
    {
        List<Action> after = [];
        lock (_l)
        {
            if (_disposed || _state != State.Idle) return;
            try
            {
                _ptt.Set(true);
                _keyed = (_clock() - DateTime.UnixEpoch).TotalSeconds;
                _state = State.Tuning;
                var y = new float[(int)(MaxTuneS * Fs)];
                for (int i = 0; i < y.Length; i++)
                    y[i] = (float)(Math.Min(1, i / 480.0) * Math.Sin(2 * Math.PI * FreqHz * i / Fs));
                _audio.Play(y, 0.2);
            }
            catch (Exception ex) { Fail(ex.Message, after); }
        }
        foreach (var a in after) a();
    }

    /// <summary>Ferma tutto subito e disabilita: audio muto, PTT rilasciato.</summary>
    public void Halt()
    {
        lock (_l)
        {
            _enabled = false;
            Release();
        }
    }

    private void Release()
    {
        try { _audio.Stop(); } catch (Exception) { }
        finally
        {
            _state = State.Idle;
            _ptt.Set(false);
        }
    }

    private void Fail(string why, List<Action> after)
    {
        _enabled = false;
        try { Release(); } catch (Exception) { }
        after.Add(() => Failed?.Invoke(why));
    }

    public void Dispose()
    {
        _timer?.Dispose();
        lock (_l)
        {
            if (_disposed) return;
            _enabled = false;
            try { Release(); } catch (Exception) { }
            _disposed = true;
        }
        _audio.Dispose();
        _ptt.Dispose();
    }
}
