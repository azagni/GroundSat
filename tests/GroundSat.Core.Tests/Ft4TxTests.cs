// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Cat;
using GroundSat.Core.Decoders;
using GroundSat.Core.Log;
using Xunit;

namespace GroundSat.Core.Tests;

public class Ft4TxTests
{
    private static readonly DateTime T0 = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Due stazioni complete si parlano: chi chiama CQ e chi risponde arrivano in fondo con gli stessi rapporti.</summary>
    [Fact]
    public void Qso_BothSides()
    {
        var a = new Ft4Sequencer("I2KBD", "JN45ol");
        var b = new Ft4Sequencer("K1ABC", "FN42");
        string? endA = null, endB = null;
        a.Stopped += s => endA = s;
        b.Stopped += s => endB = s;
        var air = new List<string>();
        string cq = a.Current!;
        air.Add(cq);
        a.Sent(cq);
        Assert.True(b.Answer(cq, -7, T0));
        for (int i = 0; i < 10 && (endA is null || endB is null); i++)
        {
            var (tx, rx) = i % 2 == 0 ? (b, a) : (a, b);
            if (tx.Current is { } m)
            {
                Assert.NotNull(FtxMessage.Encode(m));
                air.Add(m);
                tx.Sent(m);
                rx.Received(m, i % 2 == 0 ? -12 : -7, T0);
            }
            rx.ListenDone();
        }
        Assert.Equal(["CQ I2KBD JN45", "I2KBD K1ABC FN42", "K1ABC I2KBD -12", "I2KBD K1ABC R-07", "K1ABC I2KBD RR73", "I2KBD K1ABC 73"], air);
        Assert.Equal("QSO con K1ABC completato", endA);
        Assert.Equal("QSO con I2KBD completato", endB);
        Assert.True(a.CanLog && b.CanLog);
        Assert.Equal(("K1ABC", "FN42", "-12", "-07"), (a.DxCall, a.DxGrid, a.ReportSent, a.ReportReceived));
        Assert.Equal(("I2KBD", "JN45", "-07", "-12"), (b.DxCall, b.DxGrid, b.ReportSent, b.ReportReceived));
    }

    /// <summary>Il nostro RR73 si perde: il corrispondente ripete R-07 e lo rimandiamo; niente trasmissioni a vuoto nel frattempo.</summary>
    [Fact]
    public void Rr73_Lost_IsRepeated()
    {
        var a = new Ft4Sequencer("I2KBD", "JN45");
        a.Received("I2KBD K1ABC FN42", -12, T0);
        a.Sent(a.Current!);
        a.Received("I2KBD K1ABC R-07", -12, T0);
        Assert.Equal("K1ABC I2KBD RR73", a.Current);
        a.Sent(a.Current!);
        Assert.Null(a.Current);
        a.Received("I2KBD K1ABC R-07", -12, T0);
        a.ListenDone();
        Assert.Equal("K1ABC I2KBD RR73", a.Current);
    }

    [Fact]
    public void Ignores_Others_And_Stops()
    {
        var a = new Ft4Sequencer("I2KBD", "JN45");
        string? stop = null;
        a.Stopped += s => stop = s;
        a.Received("K1ABC W9XYZ -10", 0, T0);                 // non ci riguarda
        a.Received("I2KBD K1ABC 73", 0, T0);                  // coda di un QSO precedente
        Assert.Equal("CQ I2KBD JN45", a.Current);
        Assert.False(a.Answer("GROUNDSAT 73", 0, T0));
        Assert.True(a.Answer("CQ DX K1ABC FN42", -3, T0));
        Assert.Equal("K1ABC I2KBD JN45", a.Current);
        a.Received("W9XYZ K1ABC -10", 0, T0);                 // risponde a un altro: ci si ferma
        Assert.Null(a.Current);
        Assert.Contains("W9XYZ", stop);
        stop = null;
        a.Rearm();
        for (int i = 0; i < Ft4Sequencer.MaxCq; i++) { Assert.Null(stop); a.Sent(a.Current!); }
        Assert.NotNull(stop);
        Assert.Null(a.Current);
    }

    [Fact]
    public void CompoundCall_And_Validation()
    {
        var a = new Ft4Sequencer("I2KBD", "JN45");
        Assert.True(a.Answer("CQ PJ4/K1ABC", -3, T0));
        Assert.Equal("<PJ4/K1ABC> I2KBD JN45", a.Current);
        Assert.NotNull(FtxMessage.Encode(a.Current!));
        Assert.True(Ft4Sequencer.ValidStation("I2KBD", "JN45"));
        Assert.False(Ft4Sequencer.ValidStation("", "JN45"));
        Assert.False(Ft4Sequencer.ValidStation("PJ4/K1ABC", "FK52"));
    }

    // ---- trasmettitore

    private sealed class FakePtt : IPtt
    {
        public List<bool> Log = [];
        public bool Dead;
        public bool IsOn { get; private set; }
        public void Set(bool on) { if (IsOn != on || Log.Count == 0) Log.Add(on); IsOn = on && !Dead; }
        public void Dispose() => Set(false);
    }

    private sealed class FakeAudio : ITxAudio
    {
        public float[]? Y;
        public double Delay;
        public int Stops;
        public double Level { get; set; }
        public void Play(float[] s, double d) => (Y, Delay) = (s, d);
        public void Stop() => Stops++;
        public void Dispose() { }
    }

    private sealed class Rig
    {
        public double Now;
        public FakePtt Ptt = new();
        public FakeAudio Audio = new();
        public string? Msg = "CQ I2KBD JN45";
        public Ft4Transmitter Tx;
        public List<string> Ev = [];
        public Rig()
        {
            Tx = new Ft4Transmitter(Ptt, Audio, () => Msg, () => T0.AddSeconds(Now));
            Tx.Started += (m, u, f) => Ev.Add($"via {m} {(u - T0).TotalSeconds:0.0} {f:0}");
            Tx.Completed += m => Ev.Add("fine " + m);
            Tx.Failed += w => Ev.Add("errore " + w);
        }
        /// <summary>Avanza a passi di 20 ms; restituisce i secondi in trasmissione.</summary>
        public double Run(double until) { double on = 0; for (; Now < until; Now += 0.02) { Tx.Step(); if (Ptt.IsOn) on += 0.02; } return on; }
    }

    [Fact]
    public void Transmits_OnlyItsSlots_And_DecodesBack()
    {
        var r = new Rig();
        r.Tx.Enabled = true;
        double on = r.Run(7.4);
        Assert.Equal(["via CQ I2KBD JN45 0.0 1500", "fine CQ I2KBD JN45"], r.Ev);
        Assert.InRange(on, 5.4, 5.9);
        Assert.InRange(r.Audio.Delay, 0.1, 0.2);
        Assert.False(r.Ptt.IsOn);
        Assert.Equal(0, r.Run(14.9));                           // periodo dispari: si ascolta
        // l'audio generato si decodifica
        var y = new float[(int)(7.5 * 48000)];
        r.Audio.Y!.CopyTo(y, 24000);
        var g = Assert.Single(Ft4Tests.Run(new Ft4Decoder(48000), y));
        Assert.Equal("CQ I2KBD JN45", g.Text);
    }

    /// <summary>La risposta decodificata a periodo già iniziato (0,2 s) entra ancora nella trasmissione.</summary>
    [Fact]
    public void LateDecode_ChangesMessage()
    {
        var r = new Rig();
        r.Tx.Enabled = true;
        r.Run(0.2);
        Assert.True(r.Ptt.IsOn);
        r.Msg = "K1ABC I2KBD -05";
        r.Run(1);
        Assert.StartsWith("via K1ABC I2KBD -05", r.Ev[0]);
    }

    [Fact]
    public void Halt_DeadPtt_Tune_Dispose()
    {
        var r = new Rig();
        r.Tx.Enabled = true;
        r.Run(2);
        r.Tx.Halt();
        Assert.False(r.Ptt.IsOn);
        Assert.False(r.Tx.Enabled);
        Assert.Equal(0, r.Run(20));
        Assert.DoesNotContain(r.Ev, e => e.StartsWith("fine"));

        r.Tx.Tune();
        Assert.InRange(r.Run(40), 7.9, 8.1);                    // la portante si spegne da sola

        var d = new Rig { Ptt = { Dead = true } };
        d.Tx.Enabled = true;
        d.Run(5);
        Assert.Contains(d.Ev, e => e.Contains("PTT"));
        Assert.Null(d.Audio.Y);
        Assert.False(d.Tx.Enabled);

        var x = new Rig();
        x.Tx.Enabled = true;
        x.Run(2);
        x.Tx.Dispose();
        Assert.False(x.Ptt.IsOn);
    }

    /// <summary>Con la decodifica anticipata il messaggio esce prima della fine del periodo, una volta sola.</summary>
    [Fact]
    public void EarlyDecode_BeforeNextSlot()
    {
        var y = Ft4Tests.Slot([("I2KBD K1ABC R-07", 1200, -5, 0.2)], 5);
        var dec = new Ft4Decoder(48000) { EarlyDecode = true };
        Assert.Single(Ft4Tests.Run(dec, y[..(int)(6.2 * 48000)]));
        Assert.Single(Ft4Tests.Run(new Ft4Decoder(48000) { EarlyDecode = true }, y));
    }

    [Fact]
    public void Adif_Record()
    {
        string s = Adif.Record(new QsoRecord("K1ABC", "FN42", "-12", "-07", T0, T0.AddMinutes(1), "I2KBD", "JN45", 145_930_000, 435_640_000, Adif.SatName("RS-44 (RS-44)")));
        Assert.Contains("<CALL:5>K1ABC ", s);
        Assert.Contains("<MODE:4>MFSK <SUBMODE:3>FT4 ", s);
        Assert.Contains("<BAND:2>2m <FREQ:10>145.930000 <BAND_RX:4>70cm ", s);
        Assert.Contains("<PROP_MODE:3>SAT <SAT_NAME:5>RS-44 ", s);
        Assert.EndsWith("<EOR>", s);
        Assert.Equal("AO-7", Adif.SatName("OSCAR 7 (AO-7)"));
    }
}
