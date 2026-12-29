// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Measure;

public enum GuideState { Waiting, Measuring, Done }

/// <summary>
/// Misura guidata con la parabola mossa a mano: dice dove puntare, aspetta la conferma, media per il tempo scelto e passa al
/// bersaglio dopo. Il cielo freddo si rilegge prima e dopo ogni altra lettura, per togliere la deriva del guadagno.
/// </summary>
public sealed class GuidedMeasure
{
    /// <summary>Dopo la conferma: il tempo di togliere le mani dalla parabola.</summary>
    public const double SettleS = 2;

    private readonly List<NoiseTarget> _steps = [];
    private readonly List<double> _block = [];
    private readonly List<GuideReading> _readings = [];
    private double _time, _wait, _measured, _started;

    /// <param name="cycles">Quante volte si legge la sorgente.</param>
    /// <param name="seconds">Durata di ogni lettura.</param>
    public GuidedMeasure(int cycles, double seconds)
    {
        Seconds = seconds;
        _steps.Add(NoiseTarget.Cold);
        for (int i = 0; i < Math.Max(1, cycles); i++) _steps.AddRange([NoiseTarget.Source, NoiseTarget.Cold]);
        _steps.AddRange([NoiseTarget.Ground, NoiseTarget.Cold, NoiseTarget.Floor]);
    }

    public double Seconds { get; }
    public GuideState State { get; private set; } = GuideState.Waiting;
    public int Step { get; private set; }
    public int Steps => _steps.Count;
    public NoiseTarget Target => _steps[Math.Min(Step, _steps.Count - 1)];
    public IReadOnlyList<GuideReading> Readings => _readings;
    /// <summary>L'ultima lettura si è mossa mentre si misurava: forse la parabola non era ferma.</summary>
    public bool Unsteady { get; private set; }
    public double LeftS => State != GuideState.Measuring ? 0 : _wait + Math.Max(0, Seconds - _measured);
    /// <summary>Il fondo dell'SDR è facoltativo, e con una sorgente letta si può già finire.</summary>
    public bool CanFinish => State != GuideState.Done && _readings.Any(r => r.Target == NoiseTarget.Source) && _readings[^1].Target == NoiseTarget.Cold;
    public bool CanSkip => State == GuideState.Waiting && Target is NoiseTarget.Ground or NoiseTarget.Floor;
    public bool CanRepeat => State != GuideState.Measuring && _readings.Count > 0;

    /// <summary>La parabola è a posto: si comincia a misurare.</summary>
    public void Confirm()
    {
        if (State != GuideState.Waiting) return;
        State = GuideState.Measuring;
        Unsteady = false;
        _wait = SettleS;
        _measured = 0;
        _block.Clear();
    }

    /// <summary>Si torna all'ultima lettura fatta, che si butta.</summary>
    public void Repeat()
    {
        if (!CanRepeat) return;
        var last = _readings[^1].Target;
        _readings.RemoveAt(_readings.Count - 1);
        do Step--; while (_steps[Step] != last);
        State = GuideState.Waiting;
        Unsteady = false;
    }

    /// <summary>Salta la terra (con il cielo che la segue, inutile) o il fondo dell'SDR.</summary>
    public void Skip()
    {
        if (!CanSkip) return;
        Next(Target == NoiseTarget.Ground ? 2 : 1);
    }

    public void Finish()
    {
        if (CanFinish || State == GuideState.Waiting && _readings.Any(r => r.Target == NoiseTarget.Source)) State = GuideState.Done;
    }

    private void Next(int by)
    {
        Step += by;
        State = Step >= _steps.Count ? GuideState.Done : GuideState.Waiting;
    }

    /// <summary>Ogni lettura del misuratore, anche mentre si sposta la parabola: il tempo serve a correggere la deriva.</summary>
    public void Add(NoiseReading r)
    {
        _time += r.Seconds;
        if (State != GuideState.Measuring) return;
        if (_wait > 0)
        {
            _wait -= r.Seconds;
            if (_wait <= 0) { _wait = 0; _started = _time; }
            return;
        }
        if (!double.IsFinite(r.Db)) return;
        _block.Add(r.Db);
        _measured += r.Seconds;
        if (_measured < Seconds - 1e-6) return;

        double[] lin = [.. _block.Select(d => Math.Pow(10, d / 10))];
        double mean = lin.Average();
        double sd = Math.Sqrt(lin.Sum(v => (v - mean) * (v - mean)) / Math.Max(1, lin.Length - 1)) / mean;
        double sigma = sd / Math.Sqrt(lin.Length) * 10 / Math.Log(10);
        int half = lin.Length / 2;
        if (half > 0)
        {
            double change = Math.Abs(10 * Math.Log10(lin[half..].Average() / lin[..half].Average()));
            Unsteady = change > Math.Max(0.1, 6 * sigma);
        }
        _readings.Add(new(Target, (_started + _time) / 2, 10 * Math.Log10(mean), sigma));
        Next(1);
    }
}
