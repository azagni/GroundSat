// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Cat;

namespace GroundSat.Core.Decoders;

/// <summary>
/// Trasmette una trama AX.25 in AFSK 1200 alla volta: aspetta che il canale sia libero, mette la radio in trasmissione, suona la
/// trama e torna in ricezione. Parte solo a comando: niente ripetizioni né risposte automatiche.
/// </summary>
public sealed class PacketTransmitter : IDisposable
{
    public const double Fs = 48000, MaxBusyS = 3, MaxKeyS = 5;
    private enum State { Idle, Waiting, Keyed, Playing }

    private readonly IPtt _ptt;
    private readonly ITxAudio _audio;
    private readonly Func<bool> _busy;
    private readonly Func<DateTime> _clock;
    private readonly object _l = new();
    private readonly Timer? _timer;
    private State _state;
    private byte[] _frame = [];
    private double _since, _end;
    private bool _disposed;

    /// <summary>Flag mandati prima della trama, per dare tempo alla radio e al satellite (ms).</summary>
    public int TxDelayMs { get; set; } = 350;
    public double Level { set => _audio.Level = Math.Clamp(value, 0, 1); }
    /// <summary>C'è una trama in attesa o in aria.</summary>
    public bool Active { get { lock (_l) return _state != State.Idle; } }
    public bool OnAir { get { lock (_l) return _state is State.Keyed or State.Playing; } }

    /// <summary>Trama partita.</summary>
    public event Action<byte[], DateTime>? Started;
    /// <summary>Trama finita, con l'ora della fine.</summary>
    public event Action<byte[], DateTime>? Completed;
    public event Action<string>? Failed;

    public PacketTransmitter(IPtt ptt, ITxAudio audio, Func<bool> busy, Func<DateTime>? clock = null)
    {
        (_ptt, _audio, _busy) = (ptt, audio, busy);
        _clock = clock ?? (() => DateTime.UtcNow);
        if (clock is null) _timer = new Timer(_ => { if (Monitor.TryEnter(_l)) try { Step(); } finally { Monitor.Exit(_l); } }, null, 20, 20);
    }

    private double Now => (_clock() - DateTime.UnixEpoch).TotalSeconds;

    /// <summary>Accoda la trama; false se ce n'è già una.</summary>
    public bool Send(byte[] frame)
    {
        lock (_l)
        {
            if (_disposed || _state != State.Idle) return false;
            (_frame, _state, _since) = (frame, State.Waiting, Now);
            return true;
        }
    }

    /// <summary>Audio della trama a 48 kHz: flag, trama, flag.</summary>
    public static float[] Samples(byte[] frame, int txDelayMs) =>
        new Afsk1200Modulator(Fs).Modulate(HdlcEncoder.Tones(frame, Math.Max(8, (int)Math.Ceiling(txDelayMs * 1.2 / 8)), 4), 1);

    public void Step()
    {
        List<Action> after = [];
        lock (_l)
        {
            if (_disposed || _state == State.Idle) return;
            double now = Now;
            try
            {
                if (now < _since) { Fail("orologio spostato", after); }
                else switch (_state)
                {
                    case State.Waiting:
                        if (_busy() && now - _since < MaxBusyS) return;
                        _ptt.Set(true);
                        (_state, _since) = (State.Keyed, now);
                        break;
                    case State.Keyed:
                        if (!_ptt.IsOn) { if (now - _since > 1.2) Fail("il PTT non risponde", after); break; }
                        var y = Samples(_frame, TxDelayMs);
                        _audio.Play(y, 0.03);
                        _end = now + 0.03 + y.Length / Fs + 0.08;
                        _state = State.Playing;
                        var (f, utc) = (_frame, _clock());
                        after.Add(() => Started?.Invoke(f, utc));
                        break;
                    case State.Playing:
                        if (now - _since > MaxKeyS) { Fail("limite di tempo in trasmissione", after); break; }
                        if (now < _end) break;
                        var (g, at) = (_frame, _clock());
                        Release();
                        after.Add(() => Completed?.Invoke(g, at));
                        break;
                }
            }
            catch (Exception ex) { Fail(ex.Message, after); }
        }
        foreach (var a in after) a();
    }

    /// <summary>Ferma tutto subito: audio muto, PTT rilasciato, trama in attesa buttata.</summary>
    public void Halt()
    {
        lock (_l) if (_state != State.Idle) Release();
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
        try { Release(); } catch (Exception) { }
        after.Add(() => Failed?.Invoke(why));
    }

    public void Dispose()
    {
        _timer?.Dispose();
        lock (_l)
        {
            if (_disposed) return;
            try { Release(); } catch (Exception) { }
            _disposed = true;
        }
        _audio.Dispose();
        _ptt.Dispose();
    }
}
