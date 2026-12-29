// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Measure;

/// <summary>Velocità del Noise Meter: tempo di media e durata del grafico (s).</summary>
public sealed record NoiseSpeed(string Name, double TauS, double ChartS)
{
    public static readonly IReadOnlyList<NoiseSpeed> All = [new("Rapida", 0.3, 30), new("Media", 1, 90), new("Lenta", 5, 450)];
}

/// <summary>
/// Letture del <see cref="NoiseMeter"/> nel tempo: media sulle potenze lineari, scarto dallo zero, massimo e tendenza.
/// L'idea della pagina è del Noise Meter per tinySA di Ivan IZ0JNY (DC-Lab); il codice è di GroundSat.
/// </summary>
public sealed class NoiseTrace
{
    private const double KeepS = 460, MinGateDb = 0.03;
    private readonly List<(double T, double Lin, double Dt)> _raw = [];
    private readonly List<(double T, double Db)> _points = [];
    private double _base = double.NaN, _power, _weight, _time;
    private bool _zeroPending = true;
    private NoiseSpeed _speed = NoiseSpeed.All[1];

    public bool HasLevel => _weight > 0;
    /// <summary>Livello mediato (dB rispetto al fondo scala dell'SDR).</summary>
    public double LevelDb => HasLevel ? _base + 10 * Math.Log10(_power) : double.NaN;
    public double ZeroDb { get; private set; } = double.NaN;
    public double MaxDb { get; private set; } = double.NaN;
    /// <summary>Scarto dallo zero: il numero grande.</summary>
    public double DeltaDb => LevelDb - ZeroDb;
    /// <summary>+1 sale, −1 scende, 0 fermo entro il rumore della misura.</summary>
    public int Trend { get; private set; }
    /// <summary>Incertezza statistica della media (1σ, dB); non comprende la deriva del guadagno.</summary>
    public double SigmaDb { get; private set; } = double.NaN;
    /// <summary>Secondi misurati dall'inizio, e livello mediato a ogni lettura.</summary>
    public IReadOnlyList<(double T, double Db)> Points => _points;
    public double TimeS => _time;

    /// <summary>Cambiandola restano zero, massimo e grafico.</summary>
    public NoiseSpeed Speed
    {
        get => _speed;
        set
        {
            _speed = value;
            _weight = Math.Min(_weight, value.TauS);
        }
    }

    public void Reset()
    {
        _raw.Clear();
        _points.Clear();
        _base = ZeroDb = MaxDb = SigmaDb = double.NaN;
        _power = _weight = _time = 0;
        _zeroPending = true;
        Trend = 0;
    }

    public void Zero()
    {
        if (!HasLevel) return;
        ZeroDb = MaxDb = LevelDb;
        _zeroPending = false;
    }

    public void ResetMax() => MaxDb = LevelDb;

    public void Add(NoiseReading r)
    {
        if (!double.IsFinite(r.Db) || r.Seconds <= 0) return;
        if (double.IsNaN(_base)) _base = r.Db;
        double lin = Math.Pow(10, (r.Db - _base) / 10), dt = r.Seconds;
        _time += dt;
        _raw.Add((_time, lin, dt));
        // all'inizio media semplice, poi esponenziale con la costante di tempo scelta
        _weight = Math.Min(_weight + dt, _speed.TauS);
        _power = _weight <= dt ? lin : _power + (lin - _power) * Math.Min(1, dt / _weight);
        _points.Add((_time, LevelDb));
        _raw.RemoveAll(p => p.T < _time - KeepS);
        _points.RemoveAll(p => p.T < _time - KeepS);

        Statistics(dt);
        if (_zeroPending)
        {
            ZeroDb = MaxDb = LevelDb;
            if (_time >= _speed.TauS) _zeroPending = false;
        }
        else if (LevelDb > MaxDb) MaxDb = LevelDb;
    }

    private void Statistics(double dt)
    {
        // dispersione dalle differenze fra letture vicine: una deriva lenta non conta, e la mediana ignora i salti
        int n = Math.Min(60, _raw.Count - 1);
        if (n < 5) return;
        var diff = new double[n];
        for (int i = 0; i < n; i++)
        {
            var (a, b) = (_raw[^(i + 1)], _raw[^(i + 2)]);
            diff[i] = Math.Abs(10 * Math.Log10(a.Lin / b.Lin));
        }
        Array.Sort(diff);
        double one = diff[n / 2] / (0.6745 * Math.Sqrt(2));
        SigmaDb = one * Math.Sqrt(dt / (2 * _speed.TauS));

        // tendenza: media dell'ultimo tratto contro quella del tratto precedente, se la differenza supera il caso
        double span = Math.Max(0.5, _speed.TauS);
        if (_time < 2 * span) return;
        double now = Mean(_time - span, _time), before = Mean(_time - 2 * span, _time - span);
        if (double.IsNaN(now) || double.IsNaN(before)) return;
        double d = 10 * Math.Log10(now / before), gate = Math.Max(MinGateDb, 3 * one * Math.Sqrt(2 * dt / span));
        Trend = Trend != 0 && d * Trend > gate / 2 ? Trend : d > gate ? 1 : d < -gate ? -1 : 0;
    }

    private double Mean(double from, double to)
    {
        double s = 0, w = 0;
        for (int i = _raw.Count - 1; i >= 0 && _raw[i].T > from; i--)
            if (_raw[i].T <= to) { s += _raw[i].Lin * _raw[i].Dt; w += _raw[i].Dt; }
        return w > 0 ? s / w : double.NaN;
    }
}
