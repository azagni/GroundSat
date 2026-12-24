// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Tracking;

namespace GroundSat.Core.Tests;

public class TransmitterTests
{
    // estratto nel formato reale di db.satnogs.org (campi in più ignorati)
    private const string Sample = """
        [
          {"uuid":"a1","description":"Mode V/V FM (crew R1)","alive":true,"type":"Transceiver",
           "uplink_low":145200000,"uplink_high":null,"downlink_low":145800000,"downlink_high":null,
           "mode":"FM","invert":false,"baud":null,"norad_cat_id":25544,"status":"active","service":"Amateur"},
          {"uuid":"a2","description":"Old SSTV","alive":false,"type":"Transmitter",
           "uplink_low":null,"downlink_low":145480000,"mode":"SSTV","norad_cat_id":25544,"status":"inactive"},
          {"uuid":"a3","description":"Beacon","alive":true,"type":"Transmitter",
           "downlink_low":437800000,"mode":"FSK","baud":9600,"norad_cat_id":25544,"status":"active"},
          {"uuid":"b1","description":"Mode B","alive":true,"type":"Transponder",
           "uplink_low":432125000,"uplink_high":432175000,"downlink_low":145925000,"downlink_high":145975000,
           "mode":"SSB","invert":true,"norad_cat_id":7530,"status":"active"},
          {"uuid":"x","description":"senza NORAD","downlink_low":1,"norad_cat_id":null}
        ]
        """;

    [Fact]
    public void Parse_SatnogsFormat()
    {
        var list = TransmitterDb.Parse(Sample);
        Assert.Equal(4, list.Count); // quello senza NORAD scartato
        var b = list.Single(t => t.Uuid == "b1");
        Assert.True(b.IsTransponder);
        Assert.True(b.Invert);
        Assert.Equal(145950000, b.DownlinkHz);
        Assert.Equal(432150000, b.UplinkHz);
        Assert.Contains("145,925–145,975", b.Label);
        Assert.Contains("inv.", b.Label);
    }

    [Fact]
    public void Build_UserOverridesAndOrder()
    {
        var db = new TransmitterDb("x", "y");
        var user = TransmitterDb.Parse("""
            [ {"uuid":"a3","description":"Beacon corretto","alive":true,"downlink_low":437825000,"norad_cat_id":25544,"status":"active"},
              {"uuid":"nuovo","description":"Aggiunto","alive":true,"downlink_low":145825000,"norad_cat_id":25544,"status":"active"} ]
            """);
        db.Build(TransmitterDb.Parse(Sample), user);
        var iss = db.ForSatellite(25544);
        Assert.Equal(4, iss.Count);
        Assert.Equal(437825000, iss.Single(t => t.Uuid == "a3").DownlinkLow);
        // attivi prima, transceiver prima dei beacon, inattivi in fondo
        Assert.Equal("a1", iss[0].Uuid);
        Assert.Equal("a2", iss[^1].Uuid);
        Assert.Empty(db.ForSatellite(99999));
        Assert.Equal(2, db.UserCount);
    }

    [Fact]
    public void UserTemplate_IsValidEmptyList() => Assert.Empty(TransmitterDb.Parse(TransmitterDb.UserTemplate));

    [Fact]
    public void Doppler_Signs()
    {
        // satellite in avvicinamento (ṙ < 0): si riceve più alto, si trasmette più basso
        double rx = Doppler.Downlink(435e6, -7.0);
        double tx = Doppler.Uplink(145.9e6, -7.0);
        Assert.InRange(rx - 435e6, 10150, 10160);   // 435 MHz · 7/299792 ≈ 10,157 kHz
        Assert.True(tx < 145.9e6);
        // il satellite riceve tx·(1 − ṙ/c): deve essere esattamente la frequenza voluta
        Assert.Equal(145.9e6, tx * (1 - (-7.0) / Doppler.C), 6);
    }

    [Fact]
    public void Load_FallbackAndUserFileCreated()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gs-tx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string fallback = Path.Combine(dir, "skyroof.json");
            File.WriteAllText(fallback, Sample);
            var db = new TransmitterDb(Path.Combine(dir, "transmitters.json"), Path.Combine(dir, "transmitters-user.json"));
            db.Load(fallback);
            Assert.Equal(4, db.Count);
            Assert.True(File.Exists(db.UserFile));
            Assert.Empty(TransmitterDb.Parse(File.ReadAllText(db.UserFile)));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class DopplerPlanTests
{
    private static Transmitter Linear(bool invert) => new()
    {
        Uuid = "lin", Type = "Transponder", Mode = "SSB", Invert = invert, NoradId = 7530,
        UplinkLow = 432_125_000, UplinkHigh = 432_175_000, DownlinkLow = 145_925_000, DownlinkHigh = 145_975_000,
    };

    private static Transmitter Fm() => new()
    {
        Uuid = "fm", Type = "Transceiver", Mode = "FM", NoradId = 27607,
        UplinkLow = 145_850_000, DownlinkLow = 436_795_000,
    };

    [Fact]
    public void Passband_NorAndRev()
    {
        Assert.Equal(432_135_000, DopplerPlan.UplinkForDownlink(Linear(false), 145_935_000));
        Assert.Equal(432_165_000, DopplerPlan.UplinkForDownlink(Linear(true), 145_935_000));
        Assert.Equal(145_850_000, DopplerPlan.UplinkForDownlink(Fm(), 436_795_000));
    }

    [Fact]
    public void Modes_CorrectOnlyWhatTheySay()
    {
        var tx = Linear(true);
        const double rr = -6.0; // in avvicinamento
        var full = DopplerPlan.Compute(tx, rr, DopplerMode.Full);
        var rxf = DopplerPlan.Compute(tx, rr, DopplerMode.RxFixed);
        var txf = DopplerPlan.Compute(tx, rr, DopplerMode.TxFixed);
        Assert.Equal(145_950_000, rxf.RxHz);
        Assert.True(full.RxHz > 145_950_000 && full.TxHz < 432_150_000);
        Assert.Equal(full.TxHz, rxf.TxHz);
        Assert.Equal(432_150_000, txf.TxHz);
        Assert.Equal(full.RxHz, txf.RxHz);
    }

    [Fact]
    public void Iso_KeepsRxAndHearsItself()
    {
        var tx = Linear(true);
        const double rxGround = 145_953_000;
        foreach (double rr in new[] { -7.0, -2.0, 0.0, 3.5, 7.0 })
        {
            var r = DopplerPlan.Compute(tx, rr, DopplerMode.Iso, isoRxHz: rxGround);
            Assert.Equal(DopplerMode.Iso, r.Mode);
            Assert.Equal(rxGround, r.RxHz);
            // giro completo: il satellite riceve il TX col Doppler, il transponder REV lo converte,
            // la discesa torna a terra col Doppler: deve cadere esattamente sull'RX fermo
            double satUp = Doppler.Downlink(r.TxHz!.Value, rr);
            double satDown = 145_925_000 + (432_175_000 - satUp);
            double heard = Doppler.Downlink(satDown, rr);
            Assert.InRange(heard - rxGround, -0.01, 0.01);
        }
    }

    [Fact]
    public void Beacon_AlwaysFollowsDoppler()
    {
        // senza uplink la radio insegue sempre il beacon, qualunque strategia sia rimasta salvata
        var beacon = new Transmitter { Uuid = "bcn", Type = "Transmitter", Mode = "CW", NoradId = 24278, DownlinkLow = 435_795_000 };
        foreach (var m in Enum.GetValues<DopplerMode>())
        {
            var r = DopplerPlan.Compute(beacon, -6.0, m, isoRxHz: 435_790_000);
            Assert.Equal(DopplerMode.Full, r.Mode);
            Assert.True(r.RxCorrected);
            Assert.True(r.RxHz > 435_795_000);
            Assert.Null(r.TxHz);
        }
    }

    [Fact]
    public void Iso_NotForFm()
    {
        Assert.False(DopplerPlan.SupportsIso(Fm()));
        Assert.True(DopplerPlan.SupportsIso(Linear(false)));
        Assert.Equal(DopplerMode.RxFixed, DopplerPlan.Effective(Fm(), DopplerMode.Iso));
    }

    [Fact]
    public void TuningOffset_OnlyForASingleFrequencyMovedByHand()
    {
        var fm = Fm();
        Assert.Null(DopplerPlan.TuningOffset(fm, DopplerPlan.Compute(fm, 4.8, DopplerMode.Full).SatDownHz));
        Assert.Equal(1780, DopplerPlan.TuningOffset(fm, DopplerPlan.Compute(fm, 4.8, DopplerMode.Full, 436_796_780).SatDownHz)!.Value, 3);
        Assert.Null(DopplerPlan.TuningOffset(fm, 436_795_003));
        Assert.Null(DopplerPlan.TuningOffset(Linear(true), 145_935_000));
    }
}
