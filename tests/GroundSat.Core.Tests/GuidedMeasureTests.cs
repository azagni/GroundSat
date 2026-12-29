// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Measure;

namespace GroundSat.Core.Tests;

public class GuidedMeasureTests
{
    private static void Feed(GuidedMeasure g, double seconds, Func<double, double> db)
    {
        int n = (int)Math.Round(seconds / 0.1);
        for (int i = 0; i < n; i++) g.Add(new(DateTime.UnixEpoch, db(i * 0.1) + 0.003 * (i % 2 * 2 - 1), 0.1, 0, -30, 0));
    }

    private static void Shot(GuidedMeasure g, double db)
    {
        Feed(g, 5, _ => -10);                                  // si sposta la parabola: non deve contare
        g.Confirm();
        Feed(g, GuidedMeasure.SettleS + g.Seconds + 0.3, _ => db);
    }

    private static MeasureRun Run(GuidedMeasure g, string source = "Sole", double flux = 291) =>
        new() { Source = source, ElDeg = 21, DiameterDeg = 0.54, FluxSfu = flux, Readings = [.. g.Readings] };

    [Fact]
    public void Sequence_WaitsForConfirmationAndReadsColdAroundEverything()
    {
        var g = new GuidedMeasure(2, 10);
        var seen = new List<NoiseTarget>();
        while (g.State != GuideState.Done)
        {
            Assert.Equal(GuideState.Waiting, g.State);
            seen.Add(g.Target);
            Shot(g, g.Target == NoiseTarget.Source ? -34 : -40);
        }
        Assert.Equal([NoiseTarget.Cold, NoiseTarget.Source, NoiseTarget.Cold, NoiseTarget.Source, NoiseTarget.Cold,
                      NoiseTarget.Ground, NoiseTarget.Cold, NoiseTarget.Floor], seen);
        Assert.All(g.Readings, r => Assert.InRange(r.Db, -40.1, -33.9));
    }

    [Fact]
    public void RepeatSkipAndFinish()
    {
        var g = new GuidedMeasure(1, 5);
        Shot(g, -40);
        Shot(g, -34);
        Assert.False(g.CanFinish);                             // manca il cielo dopo la sorgente
        g.Repeat();
        Assert.Equal(NoiseTarget.Source, g.Target);
        Assert.Single(g.Readings);
        Shot(g, -35);
        Shot(g, -40);
        Assert.True(g.CanFinish);
        g.Skip();                                              // niente terra
        Assert.Equal(NoiseTarget.Floor, g.Target);
        g.Skip();
        Assert.Equal(GuideState.Done, g.State);
        g.Repeat();                                            // si torna all'ultimo cielo, non a quello saltato
        Assert.Equal(NoiseTarget.Cold, g.Target);
        Assert.Equal(2, g.Readings.Count);
    }

    [Fact]
    public void MovingDish_IsNoticed()
    {
        var g = new GuidedMeasure(1, 10);
        g.Confirm();
        Feed(g, 13, t => -40 + 0.1 * t);
        Assert.True(g.Unsteady);
    }

    [Fact]
    public void SlowGainDrift_CancelsOut()
    {
        var g = new GuidedMeasure(1, 10);
        double t = 0;
        void Take(double db)
        {
            Feed(g, 5, _ => -10); t += 5;
            g.Confirm();
            double t0 = t;
            Feed(g, 12.1, s => db + 0.004 * (t0 + s)); t += 12.1;    // 0,24 dB al minuto
        }
        Take(-40); Take(-34); Take(-40);
        var r = NoiseMath.Compute(Run(g), new StationData());
        Assert.Equal(6, r.SourceDb, 0.02);
        Assert.InRange(r.DriftDb, 0.1, 0.2);
    }

    /// <summary>Stazione inventata: dalle potenze che produrrebbe si devono ritrovare ricevitore, guadagno ed efficienza.</summary>
    [Fact]
    public void KnownStation_IsRecovered()
    {
        var s = new StationData { PreampNfDb = 1, FeedLossDb = 0.2 };
        double rx = NoiseMath.ReceiverK(1, 0.2), cold = NoiseMath.SkyK(21) + s.SpilloverK, sys = rx + cold;
        // salto del Sole con efficienza 55%
        double lambda = 299_792_458 / 10_368e6, ae = Math.PI * 0.16 * 0.55;
        double air = Math.Pow(10, -0.05 / Math.Sin(21 * Math.PI / 180) / 10);
        double rise = 291e-22 * air * ae / (2 * 1.380649e-23) / NoiseMath.BeamCorrection(0.54, NoiseMath.BeamDeg(s));
        double floor = sys * 0.02;                             // l'SDR aggiunge il 2%
        double Db(double k) => -40 + 10 * Math.Log10((k + floor) / sys);
        var g = new GuidedMeasure(1, 10);
        foreach (double k in new[] { sys, sys + rise, sys, rx + 288.15, sys, 0 }) Shot(g, Db(k));
        Assert.Equal(GuideState.Done, g.State);
        var r = NoiseMath.Compute(Run(g), s);
        Assert.Equal(rx, r.ReceiverK, 1.0);
        Assert.Equal(1.2, r.NoiseFigureDb, 0.02);
        Assert.Equal(55, r.EfficiencyPct, 0.7);
        Assert.Equal(10 * Math.Log10(4 * Math.PI * ae / (lambda * lambda)), r.GainDbi, 0.06);
        Assert.Equal(17, r.FloorMarginDb, 0.2);
        Assert.Equal(r.GroundDb, r.ExpectedGroundDb, 0.03);
    }

    [Fact]
    public void WithoutStationData_RatiosAreThereAndTheRestIsMissing()
    {
        var g = new GuidedMeasure(1, 10);
        Shot(g, -40); Shot(g, -34); Shot(g, -40);
        g.Finish();
        var r = NoiseMath.Compute(Run(g, flux: 0), new StationData());
        Assert.Equal(6, r.SourceDb, 0.01);
        Assert.True(double.IsNaN(r.GroundDb) && double.IsNaN(r.SystemK) && double.IsNaN(r.GtDb) && double.IsNaN(r.ExpectedSourceDb));
        // inseriti in un secondo tempo, i risultati arrivano dalla stessa misura
        var later = NoiseMath.Compute(Run(g, flux: 0), new StationData { PreampNfDb = 1, FluxSfu = 291 });
        Assert.True(later.SystemFromData);
        Assert.True(later.SystemK > 80 && later.GtDb > 10 && later.ExpectedSourceDb > 4);
    }

    [Fact]
    public void Moon_IsAFewTenthsOfADecibelWith80cm()
    {
        var g = new GuidedMeasure(1, 10);
        Shot(g, -40); Shot(g, -39.8); Shot(g, -40);
        var r = NoiseMath.Compute(Run(g, "Luna"), new StationData { PreampNfDb = 1 });
        Assert.InRange(r.ExpectedSourceDb, 0.1, 0.35);
    }

    private const string Swpc = """
        [{"time_tag":"2026-12-16T10:48:00","common_name":"San Vito","details":[
           {"frequency":4995,"flux":120,"observed_quality":"Good quality"},{"frequency":8800,"flux":228,"observed_quality":"Good quality"},
           {"frequency":15400,"flux":526,"observed_quality":"Good quality"}]},
         {"time_tag":"2026-12-16T14:00:00","common_name":"Sagamore Hill","details":[
           {"frequency":8800,"flux":900,"observed_quality":"Uncertain - burst progress"},{"frequency":15400,"flux":950,"observed_quality":"Good quality"}]},
         {"time_tag":"2026-12-17T04:23:00","common_name":"Learmonth","details":[
           {"frequency":4995,"flux":137,"observed_quality":"Good quality"},{"frequency":15400,"flux":544,"observed_quality":"Good quality"}]}]
        """;

    [Fact]
    public void SolarFlux_IsInterpolatedFromGoodObservations()
    {
        var v = SolarFlux.Parse(Swpc, 10_368);
        Assert.NotNull(v);
        Assert.Equal("San Vito", v.Station);                   // non quella durante un burst, né quella senza gli 8800 MHz
        Assert.Equal(291, v.Sfu, 1.0);
        Assert.Equal(DateTimeKind.Utc, v.Utc.Kind);
        Assert.Null(SolarFlux.Parse("[]", 10_368));
    }
}
