// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text.Json.Serialization;

namespace GroundSat.Core.Measure;

/// <summary>Dove è puntata la parabola durante una lettura.</summary>
public enum NoiseTarget { Cold, Source, Ground, Floor }

/// <summary>Una lettura della misura guidata: potenza media (dBFS), incertezza statistica e metà del tempo trascorso.</summary>
public sealed record GuideReading(NoiseTarget Target, double TimeS, double Db, double SigmaDb);

/// <summary>Misura completa, salvata così com'è: i risultati si ricalcolano quando cambiano i dati di taratura.</summary>
public sealed class MeasureRun
{
    public DateTime StartUtc { get; set; }
    /// <summary>"Sole" o "Luna".</summary>
    public string Source { get; set; } = "Sole";
    public bool Simulated { get; set; }
    /// <summary>Elevazione della sorgente e suo diametro apparente (gradi) a metà misura.</summary>
    public double ElDeg { get; set; }
    public double DiameterDeg { get; set; } = 0.53;
    public double IfHz { get; set; }
    public double BandHz { get; set; }
    public string Sdr { get; set; } = "";
    public int Gain { get; set; }
    /// <summary>Flusso solare scaricato alla misura (sfu); 0 = non disponibile.</summary>
    public double FluxSfu { get; set; }
    public string FluxFrom { get; set; } = "";
    public List<GuideReading> Readings { get; set; } = [];

    [JsonIgnore] public bool IsMoon => Source == "Luna";
}

/// <summary>Dati della stazione (tasto TARATURA). Quelli a null non sono noti: i risultati che ne dipendono mancano.</summary>
public sealed class StationData
{
    public double RfMhz { get; set; } = 10_368;
    public double DishM { get; set; } = 0.8;
    /// <summary>Efficienza attesa (%), solo per il confronto.</summary>
    public double EfficiencyPct { get; set; } = 60;
    /// <summary>Cifra di rumore del preamplificatore (dB).</summary>
    public double? PreampNfDb { get; set; }
    /// <summary>Guadagno del preamplificatore e cifra di rumore di ciò che lo segue (dB).</summary>
    public double? PreampGainDb { get; set; }
    public double? MixerNfDb { get; set; }
    /// <summary>Perdite fra illuminatore e preamplificatore (dB).</summary>
    public double FeedLossDb { get; set; }
    /// <summary>Rumore di terra raccolto dai lobi quando si guarda il cielo (K).</summary>
    public double SpilloverK { get; set; } = 20;
    public double GroundC { get; set; } = 15;
    /// <summary>Flusso solare scritto a mano (sfu); null = quello scaricato.</summary>
    public double? FluxSfu { get; set; }
    /// <summary>Temperatura di brillanza media della Luna (K).</summary>
    public double MoonK { get; set; } = 213;
}

/// <summary>Risultati di una misura; NaN dove manca un dato.</summary>
public sealed record MeasureResult(
    double SourceDb, double SourceErrDb, double GroundDb, double GroundErrDb, double DriftDb, double FloorMarginDb,
    double ReceiverK, double NoiseFigureDb, double SystemK, double ColdK,
    double GtDb, double GainDbi, double EfficiencyPct, double FluxSfu,
    double ExpectedSourceDb, double ExpectedGroundDb, double ExpectedReceiverK, bool SystemFromData);

/// <summary>Calcolo del metodo Y: cielo freddo, terra, sorgente.</summary>
public static class NoiseMath
{
    private const double K = 1.380649e-23, C = 299_792_458, T0 = 290, Cmb = 2.7, AirK = 270;
    /// <summary>Attenuazione dell'atmosfera allo zenit a 10 GHz (dB), cielo sereno.</summary>
    private const double ZenithDb = 0.05;

    private static double Lin(double db) => Math.Pow(10, db / 10);
    private static double Db(double lin) => lin > 0 ? 10 * Math.Log10(lin) : double.NaN;

    private static double AirLossDb(double elDeg) => ZenithDb / Math.Sin(Math.Clamp(elDeg, 3, 90) * Math.PI / 180);

    /// <summary>Temperatura del cielo a un'elevazione (K).</summary>
    public static double SkyK(double elDeg)
    {
        double through = 1 / Lin(AirLossDb(elDeg));
        return Cmb * through + AirK * (1 - through);
    }

    public static double ReceiverK(double nfDb, double lossDb = 0, double? gainDb = null, double? nextNfDb = null)
    {
        double f = Lin(nfDb);
        if (gainDb is double g && nextNfDb is double n) f += (Lin(n) - 1) / Lin(g);
        return T0 * (Lin(lossDb) * f - 1);
    }

    /// <summary>Larghezza del lobo a −3 dB (gradi), regola dei 70 λ/D.</summary>
    public static double BeamDeg(StationData s) => 70 * C / (s.RfMhz * 1e6) / s.DishM;

    /// <summary>Quanto il lobo sottovaluta un disco: 1 per una sorgente puntiforme, di più se il disco è largo quanto il lobo.</summary>
    public static double BeamCorrection(double diameterDeg, double beamDeg)
    {
        double x = Math.Log(2) * Math.Pow(diameterDeg / beamDeg, 2);
        return x < 1e-9 ? 1 : x / (1 - Math.Exp(-x));
    }

    /// <summary>Flusso (sfu) di un disco di data temperatura di brillanza.</summary>
    public static double DiscFluxSfu(double kelvin, double diameterDeg, double mhz)
    {
        double r = diameterDeg / 2 * Math.PI / 180, lambda = C / (mhz * 1e6);
        return 2 * K * kelvin * Math.PI * r * r / (lambda * lambda) * 1e22;
    }

    /// <summary>Media lineare delle letture di un bersaglio; null se non ce ne sono.</summary>
    private static double? Level(MeasureRun run, NoiseTarget t)
    {
        var l = run.Readings.Where(r => r.Target == t).Select(r => Lin(r.Db)).ToList();
        return l.Count > 0 ? l.Average() : null;
    }

    /// <summary>
    /// Rapporto (lineare) con il cielo freddo e la sua incertezza relativa. Il cielo si interpola fra la lettura prima e quella
    /// dopo, così una deriva lenta del guadagno si cancella.
    /// </summary>
    private static (double Y, double Err) Ratio(MeasureRun run, NoiseTarget t, double floor)
    {
        var cold = run.Readings.Where(r => r.Target == NoiseTarget.Cold).OrderBy(r => r.TimeS).ToList();
        var y = new List<double>();
        double var = 0;
        foreach (var r in run.Readings.Where(r => r.Target == t))
        {
            var before = cold.LastOrDefault(c => c.TimeS <= r.TimeS);
            var after = cold.FirstOrDefault(c => c.TimeS > r.TimeS);
            if ((before ?? after) is not { } any) continue;
            double level = before is not null && after is not null
                ? before.Db + (after.Db - before.Db) * (r.TimeS - before.TimeS) / (after.TimeS - before.TimeS) : any.Db;
            y.Add((Lin(r.Db) - floor) / (Lin(level) - floor));
            double s = r.SigmaDb * Math.Log(10) / 10, sc = any.SigmaDb * Math.Log(10) / 10;
            var += s * s + sc * sc;
        }
        if (y.Count == 0) return (double.NaN, double.NaN);
        double mean = y.Average(), stat = Math.Sqrt(var) / y.Count;
        double spread = y.Count > 1 ? Math.Sqrt(y.Sum(v => (v - mean) * (v - mean)) / (y.Count - 1) / y.Count) / mean : 0;
        return (mean, Math.Max(stat, spread));
    }

    public static MeasureResult Compute(MeasureRun run, StationData s)
    {
        double nan = double.NaN;
        double? cold = Level(run, NoiseTarget.Cold);
        double floor = Level(run, NoiseTarget.Floor) ?? 0;
        double margin = cold is double c0 && floor > 0 ? Db(c0 / floor) : nan;
        if (cold is null || floor >= cold) floor = 0;                    // lettura del fondo sbagliata: non si usa
        var (ys, es) = Ratio(run, NoiseTarget.Source, floor);
        var (yg, eg) = Ratio(run, NoiseTarget.Ground, floor);
        var colds = run.Readings.Where(r => r.Target == NoiseTarget.Cold).Select(r => r.Db).ToList();
        double drift = colds.Count > 1 ? colds.Max() - colds.Min() : nan;

        double coldK = SkyK(run.ElDeg) + s.SpilloverK, hotK = s.GroundC + 273.15;
        double expectedRx = s.PreampNfDb is double nf ? ReceiverK(nf, s.FeedLossDb, s.PreampGainDb, s.MixerNfDb) : nan;
        // la terra dà la temperatura del ricevitore; senza, vale quella dei dati di taratura
        double rx = yg > 1 ? (hotK - yg * coldK) / (yg - 1) : nan;
        bool fromData = !(rx > 0) && double.IsFinite(expectedRx);
        double used = rx > 0 ? rx : expectedRx;
        double system = used + coldK;

        double flux = run.IsMoon ? DiscFluxSfu(s.MoonK, run.DiameterDeg, s.RfMhz) : s.FluxSfu ?? (run.FluxSfu > 0 ? run.FluxSfu : nan);
        double lambda = C / (s.RfMhz * 1e6), beam = BeamCorrection(run.DiameterDeg, BeamDeg(s));
        double arriving = flux * 1e-22 / Lin(AirLossDb(run.ElDeg));      // ciò che resta dopo l'atmosfera
        double gt = ys > 1 ? 8 * Math.PI * K * (ys - 1) * beam / (arriving * lambda * lambda) : nan;
        double gain = gt * system, full = Math.Pow(Math.PI * s.DishM / lambda, 2);

        double expSystem = (double.IsFinite(expectedRx) ? expectedRx : used) + coldK;
        double expRise = arriving * full * s.EfficiencyPct / 100 * lambda * lambda / (8 * Math.PI * K * beam);
        return new(Db(ys), es * 10 / Math.Log(10), Db(yg), eg * 10 / Math.Log(10), drift, margin,
                   rx > 0 ? rx : nan, rx > 0 ? Db(1 + rx / T0) : nan, system, coldK,
                   Db(gt), Db(gain), gain / full * 100, flux,
                   Db(1 + expRise / expSystem), Db((hotK + expSystem - coldK) / expSystem), expectedRx, fromData);
    }
}
