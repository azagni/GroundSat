// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later
// Termini aggiuntivi, sezione 7(b) e 7(c) della licenza: vedi NOTICE.md / Additional terms: see NOTICE.md

namespace GroundSat.Core.Sdr;

/// <summary>
/// Toglie da uno spettro (dB) i segnali che non cambiano frequenza. Per ogni riga della FFT si tiene il livello degli ultimi
/// <see cref="MemoryS"/> secondi, a blocchi; il primo quartile dice quanto c'è <i>sempre</i> in quel punto. Dove supera il rumore
/// vicino c'è una portante fissa, che viene riportata al rumore; un segnale con Doppler non resta abbastanza a lungo nello
/// stesso punto. Un segnale più forte sopra una portante fissa si vede ancora.
/// Si usa da un solo thread; il costo è distribuito: a ogni riga si aggiorna un trentaduesimo dello sfondo.
/// </summary>
public sealed class FixedSignalFilter(double rowsPerSecond = 25)
{
    public const double BlockS = 1.5, MemoryS = 60, WarmupS = 15;
    private const int Blocks = (int)(MemoryS / BlockS), Warm = (int)(WarmupS / BlockS), Slices = 32;
    private const float Excess = 2, Above = 6;               // dB: portante fissa sopra il rumore, segnale sopra la portante
    private readonly int _perBlock = Math.Max(1, (int)Math.Round(rowsPerSecond * BlockS));

    private float[][] _block = [];
    private float[] _sum = [], _always = [], _noise = [];
    private readonly float[] _sort = new float[Blocks], _quiet = new float[61];
    private float[] _part = [];
    private int _n, _chunk, _at, _filled, _rows, _slice;
    private double _centre, _binHz;

    /// <summary>Sfondo pronto: prima le righe passano senza modifiche.</summary>
    public bool Ready => _filled >= Warm;

    public void Reset() => _n = 0;

    /// <param name="row">Spettro in dB, da sinistra a destra.</param>
    /// <param name="centreHz">Frequenza assoluta al centro della riga: se cambia, lo sfondo la segue.</param>
    /// <param name="binHz">Larghezza di una riga della FFT.</param>
    public float[] Process(float[] row, double centreHz, double binHz)
    {
        if (row.Length != _n || binHz != _binHz) Init(row.Length, centreHz, binHz);
        int shift = (int)Math.Round((centreHz - _centre) / binHz);
        if (shift != 0) Shift(shift);
        for (int i = 0; i < _n; i++) _sum[i] += row[i];
        if (++_rows == _perBlock) CloseBlock();
        if (!Ready) return row;
        UpdateSlice();

        var res = new float[_n];
        int q = 0;
        // dilatata di una riga ai lati: una portante ferma oscilla comunque di qualche decina di hertz
        for (int i = 0; i < _n; i++)
        {
            float x = row[i], noise = _noise[i / _chunk];
            float b = Math.Max(_always[i], Math.Max(_always[Math.Max(0, i - 1)], _always[Math.Min(_n - 1, i + 1)]));
            if (!(b - noise > Excess))
            {
                res[i] = x;
                if (x - noise < 8) _quiet[q++ % _quiet.Length] = x;
            }
            else if (x - b > Above) res[i] = noise + (x - b);
            else res[i] = q == 0 ? noise : _quiet[i % Math.Min(q, _quiet.Length)];      // rumore vero preso lì accanto
        }
        return res;
    }

    private void Init(int n, double centre, double binHz)
    {
        (_n, _centre, _binHz) = (n, centre, binHz);
        _chunk = Math.Clamp(n / 4, 1, 1024);
        _block = new float[Blocks][];
        for (int b = 0; b < Blocks; b++) Array.Fill(_block[b] = new float[n], float.NaN);
        _sum = new float[n];
        Array.Fill(_always = new float[n], float.NaN);
        Array.Fill(_noise = new float[(n + _chunk - 1) / _chunk], float.NaN);
        _part = new float[_chunk];
        _at = _filled = _rows = _slice = 0;
    }

    /// <summary>La sorgente si è risintonizzata: ogni frequenza ritrova il suo sfondo, quelle nuove partono da zero.</summary>
    private void Shift(int bins)
    {
        _centre += bins * _binHz;
        if (Math.Abs((long)bins) >= _n) { Init(_n, _centre, _binHz); return; }
        foreach (var b in _block) Move(b, bins);
        Move(_always, bins);
        Array.Clear(_sum);
        _rows = 0;
        for (int c = 0; c < _noise.Length; c++) Noise(c);
    }

    private static void Move(float[] a, int bins)
    {
        int n = a.Length - Math.Abs(bins);
        Array.Copy(a, Math.Max(0, bins), a, Math.Max(0, -bins), n);
        if (bins > 0) Array.Fill(a, float.NaN, n, bins);
        else Array.Fill(a, float.NaN, 0, -bins);
    }

    private void CloseBlock()
    {
        var b = _block[_at];
        for (int i = 0; i < _n; i++) b[i] = _sum[i] / _rows;
        Array.Clear(_sum);
        _rows = 0;
        _at = (_at + 1) % Blocks;
        if (_filled < Blocks) _filled++;
        if (_filled == Warm) for (int s = 0; s < Slices; s++) UpdateSlice();
    }

    private void UpdateSlice()
    {
        int chunks = _noise.Length;
        int a = (int)((long)_slice * chunks / Slices), z = (int)((long)(_slice + 1) * chunks / Slices);
        _slice = (_slice + 1) % Slices;
        for (int c = a; c < z; c++)
        {
            int end = Math.Min(_n, (c + 1) * _chunk);
            for (int i = c * _chunk; i < end; i++)
            {
                int k = 0;
                for (int b = 0; b < Blocks; b++)
                {
                    float v = _block[b][i];
                    if (!float.IsNaN(v)) _sort[k++] = v;
                }
                if (k < Warm) { _always[i] = float.NaN; continue; }
                Array.Sort(_sort, 0, k);
                _always[i] = _sort[k / 4];
            }
            Noise(c);
        }
    }

    /// <summary>Rumore di un tratto: 30° percentile dello sfondo, così le portanti non lo alzano.</summary>
    private void Noise(int c)
    {
        int k = 0, end = Math.Min(_n, (c + 1) * _chunk);
        for (int i = c * _chunk; i < end; i++) if (!float.IsNaN(_always[i])) _part[k++] = _always[i];
        if (k == 0) { _noise[c] = float.NaN; return; }
        Array.Sort(_part, 0, k);
        _noise[c] = _part[k * 3 / 10];
    }
}

/// <summary>Riunisce più righe di spettro (dB) in una, media delle potenze: cascata più lenta, senza perdere i segnali brevi.</summary>
public sealed class RowAverager(int rows)
{
    private double[] _sum = [];
    private int _k;
    private double _centre = double.NaN;

    /// <summary>La riga media quando è completa, altrimenti null. Se cambia il centro o la larghezza si ricomincia.</summary>
    public float[]? Add(float[] row, double centreHz)
    {
        if (row.Length != _sum.Length || centreHz != _centre) (_sum, _k, _centre) = (new double[row.Length], 0, centreHz);
        for (int i = 0; i < row.Length; i++) _sum[i] += Math.Pow(10, row[i] / 10);
        if (++_k < rows) return null;
        var res = new float[row.Length];
        for (int i = 0; i < res.Length; i++) res[i] = (float)(10 * Math.Log10(_sum[i] / _k));
        Array.Clear(_sum);
        _k = 0;
        return res;
    }
}
