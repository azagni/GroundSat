// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Sdr;

/// <summary>
/// Banda utile di un SDR, misurata sul posto. Verso i bordi il filtro del tuner attenua insieme il satellite e il rumore
/// dell'antenna, e non si perde niente finché quel rumore resta sopra il fondo aggiunto dopo il filtro (amplificatore finale e ADC).
/// Il fondo si legge a guadagno minimo; la banda finisce dove costa più di <see cref="MaxLossDb"/> di rapporto segnale/rumore.
/// </summary>
public sealed class UsableBand
{
    public const double MaxLossDb = 1;
    /// <summary>Oltre, il filtro digitale lascia entrare i segnali dell'altro bordo: il rumore da solo non lo direbbe.</summary>
    public const double Limit = 0.42;
    private const int Buckets = 100;                         // pari: il centro cade fra due

    private readonly object _lock = new();
    private double[] _sum = [];
    private int _rows;

    /// <summary>Una riga di spettro in dB, da −fs/2 a +fs/2 (thread dei campioni).</summary>
    public void Add(float[] row)
    {
        lock (_lock)
        {
            if (_sum.Length != row.Length) (_sum, _rows) = (new double[row.Length], 0);
            for (int i = 0; i < row.Length; i++) _sum[i] += row[i];
            _rows++;
        }
    }

    public int Rows { get { lock (_lock) return _rows; } }

    /// <summary>Livello per tratto di banda (dB): la mediana, così i segnali stretti non contano.</summary>
    public double[] Profile()
    {
        lock (_lock)
        {
            if (_rows == 0) return [];
            int n = _sum.Length;
            return Enumerable.Range(0, Buckets).Select(b =>
            {
                var part = _sum[(b * n / Buckets)..((b + 1) * n / Buckets)];
                Array.Sort(part);
                return part[part.Length / 2] / _rows;
            }).ToArray();
        }
    }

    /// <summary>
    /// Banda utile sotto e sopra il centro, in frazione della velocità; null se il rumore dell'antenna esce troppo poco dal fondo
    /// per giudicare (guadagno basso).
    /// </summary>
    /// <param name="noise">Profilo al guadagno di lavoro, antenna collegata.</param>
    /// <param name="floor">Profilo a guadagno minimo.</param>
    public static (double Below, double Above)? Evaluate(double[] noise, double[] floor)
    {
        if (noise.Length != Buckets || floor.Length != Buckets) return null;
        static double Lin(double db) => Math.Pow(10, db / 10);
        // il fondo vero è piatto: dove a guadagno minimo si vede ancora la forma del filtro è più alto, e non conta
        double q = Lin(floor.Order().ElementAt(Buckets / 5));
        double Loss(int b) => Lin(noise[b]) is var n && n > 1.02 * q ? 10 * Math.Log10(n / (n - q)) : 17;
        var loss = Enumerable.Range(0, Buckets).Select(Loss).ToArray();
        int mid = Buckets / 2;
        var inner = loss[(mid - 15)..(mid + 15)];
        Array.Sort(inner);
        double best = inner[inner.Length / 2];
        if (best > 2) return null;

        double below = Edge(k => mid - 1 - k), above = Edge(k => mid + k);
        return below < 0.1 || above < 0.1 ? null : (below, above);

        double Edge(Func<int, int> at)
        {
            int max = (int)(Limit * Buckets), k = 3;         // i primi tratti hanno la riga in continua
            for (; k < max; k++)
                if (loss[at(k)] - best > MaxLossDb && loss[at(k + 1)] - best > MaxLossDb) break;      // uno solo può essere un disturbo
            return (double)k / Buckets;
        }
    }
}
