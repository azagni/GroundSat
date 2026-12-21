// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text;
using GroundSat.Core.Cat;
using GroundSat.Core.Tracking;
using Xunit;

namespace GroundSat.Core.Tests;

public class CatTests
{
    // ---------------------------------------------------------------------------------------
    //  radio Icom finta: eco della trama (bus CI-V a un filo) poi la risposta
    // ---------------------------------------------------------------------------------------
    private sealed class FakeIcom(byte addr) : ICatPort
    {
        private readonly object _l = new();
        private readonly Queue<byte> _in = new();
        private readonly List<string> _cmds = [];
        private bool _txSide;                     // VFO B (IC-7000) o banda MAIN (IC-9700) selezionati
        private long _rx = 145_800_000, _tx;
        private volatile bool _transmitting;
        public long Freq { get { lock (_l) return _rx; } set { lock (_l) _rx = value; } }
        public long TxFreq { get { lock (_l) return _tx; } }
        public bool Tx { get => _transmitting; set => _transmitting = value; }
        public List<string> Cmds { get { lock (_l) return [.. _cmds]; } }
        public void Clear() { lock (_l) _cmds.Clear(); }
        public bool IsOpen => true;
        public void DiscardInput() { lock (_l) _in.Clear(); }
        public void Dispose() { }

        public void Write(byte[] f)
        {
            lock (_l)
            {
                foreach (var b in f) _in.Enqueue(b);                // eco
                var body = f[4..^1];
                _cmds.Add(Convert.ToHexString(body));
                if (body[0] == 0x07 && body.Length > 1)
                {
                    if (body[1] is 0x00 or 0xD1) _txSide = false;
                    else if (body[1] is 0x01 or 0xD0) _txSide = true;
                }
                byte[] reply = body[0] switch
                {
                    0x03 => [0x03, .. IcomCiv.Bcd(_txSide ? _tx : _rx)],
                    0x1C when body.Length > 2 => Key(body[2] != 0),
                    0x1C => [0x1C, 0x00, (byte)(_transmitting ? 1 : 0)],
                    0x05 => Set(body),
                    _ => [IcomCiv.Ok],
                };
                if (reply.Length == 0) return;                      // conferma persa
                byte[] frame = [0xFE, 0xFE, 0xE0, addr, .. reply, 0xFD];
                foreach (var b in frame) _in.Enqueue(b);
            }
        }

        public int LoseAcks;
        private byte[] Key(bool on)
        {
            _transmitting = on;
            return LoseAcks-- > 0 ? [] : [IcomCiv.Ok];
        }

        private byte[] Set(byte[] body)
        {
            long hz = IcomCiv.FromBcd(body.AsSpan(1, 5))!.Value;
            if (_txSide) _tx = hz; else _rx = hz;
            return [IcomCiv.Ok];
        }

        public byte[] ReadUntil(byte t)
        {
            lock (_l)
            {
                var l = new List<byte>();
                while (_in.Count > 0) { var b = _in.Dequeue(); l.Add(b); if (b == t) return l.ToArray(); }
            }
            throw new TimeoutException();
        }
    }

    private sealed class FakeKenwood : ICatPort
    {
        private readonly Queue<byte> _in = new();
        public readonly List<string> Cmds = [];
        public string Sa = "SA0000000        ;";
        public long Fa = 435_900_000;
        public bool IsOpen => true;
        public void DiscardInput() => _in.Clear();
        public void Dispose() { }
        public void Write(byte[] d)
        {
            string c = Encoding.ASCII.GetString(d);
            Cmds.Add(c);
            string? r = c switch
            {
                "SA;" => Sa,
                "FA;" => KenwoodCat.Freq("FA", Fa),
                _ => null,
            };
            if (c.StartsWith("FA", StringComparison.Ordinal) && c.Length > 4) Fa = KenwoodCat.ParseFreq(c, "FA")!.Value;
            if (r is not null) foreach (var b in Encoding.ASCII.GetBytes(r)) _in.Enqueue(b);
        }
        public byte[] ReadUntil(byte t)
        {
            var l = new List<byte>();
            while (_in.Count > 0) { var b = _in.Dequeue(); l.Add(b); if (b == t) return l.ToArray(); }
            throw new TimeoutException();
        }
    }

    // ---------------------------------------------------------------------------------------

    private static void Until(Func<bool> ok, int ms = 5000)
    {
        for (var sw = System.Diagnostics.Stopwatch.StartNew(); !ok() && sw.ElapsedMilliseconds < ms;) Thread.Sleep(5);
        Assert.True(ok());
    }

    /// <summary>PTT: acceso e spento a comando; se la conferma si perde si torna comunque in ricezione, anche chiudendo.</summary>
    [Fact]
    public void Ptt_keys_and_always_releases()
    {
        var p = new FakeIcom(0x70);
        var s = new CatService(() => p, RadioDrivers.Create(RadioModel.Ic7000));
        Until(() => s.Connected);
        s.SetPtt(true);
        Until(() => p.Tx && s.PttOn);
        s.SetPtt(false);
        Until(() => !p.Tx && !s.PttOn);

        p.LoseAcks = 1;                       // la radio trasmette ma la conferma si perde
        p.Clear();
        s.SetPtt(true);
        Until(() => p.Cmds.Contains("1C0001"));
        Until(() => !p.Tx, 1500);
        Assert.False(s.PttOn);

        Until(() => s.Connected);
        s.SetPtt(true);
        Until(() => p.Tx && s.PttOn);
        p.LoseAcks = 1;                       // si perde anche la conferma del rilascio, alla chiusura
        s.Dispose();
        Assert.False(p.Tx);
        Assert.Equal("1C0000", p.Cmds[^1]);
    }

    [Fact]
    public void Ptt_kenwood()
    {
        var p = new FakeKenwood();
        var d = RadioDrivers.Create(RadioModel.Ts2000);
        d.SetPtt(p, true);
        d.SetPtt(p, false);
        Assert.Equal(new[] { "TX;", "RX;" }, p.Cmds);
    }

    [Fact]
    public void Bcd_is_little_endian_two_digits_per_byte()
    {
        Assert.Equal("0000804501", Convert.ToHexString(IcomCiv.Bcd(145_800_000)));
        Assert.Equal("0000558944", Convert.ToHexString(IcomCiv.Bcd(4_489_550_000)));
        Assert.Equal(435_795_120, IcomCiv.FromBcd(IcomCiv.Bcd(435_795_120)));
        Assert.Null(IcomCiv.FromBcd(new byte[] { 0xAA, 0, 0, 0, 0 }));
    }

    [Fact]
    public void Frame_has_preamble_addresses_and_end()
    {
        Assert.Equal("FEFEA2E0165A01FD", Convert.ToHexString(IcomCiv.Frame(0xA2, 0x16, 0x5A, 0x01)));
    }

    [Theory]
    [InlineData("FM", CatMode.Fm)]
    [InlineData("USB", CatMode.Usb)]
    [InlineData("SSB", CatMode.Usb)]
    [InlineData("LSB", CatMode.Lsb)]
    [InlineData("CW", CatMode.Cw)]
    [InlineData("AFSK", CatMode.Fm)]
    [InlineData("GMSK", CatMode.Fm)]
    [InlineData("BPSK", CatMode.Usb)]
    public void Satnogs_modes_map_to_radio_modes(string m, CatMode expected) =>
        Assert.Equal(expected, CatModes.FromSatnogs(m));

    [Fact]
    public void Inverting_ssb_transponder_uplinks_on_lsb()
    {
        var tx = new Transmitter
        {
            Mode = "USB", UplinkMode = null, Invert = true,
            DownlinkLow = 145_925_000, DownlinkHigh = 145_975_000, UplinkLow = 432_125_000, UplinkHigh = 432_175_000,
        };
        Assert.Equal((CatMode.Usb, CatMode.Lsb), CatModes.For(tx));
        var fm = new Transmitter { Mode = "FM", UplinkMode = "FM", DownlinkLow = 436_795_000, UplinkLow = 145_850_000 };
        Assert.Equal((CatMode.Fm, CatMode.Fm), CatModes.For(fm));
        var beacon = new Transmitter { Mode = "CW", DownlinkLow = 145_970_000 };
        Assert.Equal((CatMode.Cw, (CatMode?)null), CatModes.For(beacon));
    }

    [Fact]
    public void Kenwood_frequency_and_satellite_commands()
    {
        Assert.Equal("FA00435900000;", KenwoodCat.Freq("FA", 435_900_000));
        Assert.Equal(145_900_000, KenwoodCat.ParseFreq("FB00145900000;", "FB"));
        Assert.Null(KenwoodCat.ParseFreq("?;", "FA"));
        // spento → acceso, TRACE spento, il resto invariato
        Assert.Equal("SA1310000;", KenwoodCat.SatelliteOnCommand("SA0310100AO-7    ;"));
        Assert.Equal("SA1000000;", KenwoodCat.SatelliteOnCommand("SA1000100        ;"));
        Assert.Null(KenwoodCat.SatelliteOnCommand("SA1000000        ;"));
        Assert.Null(KenwoodCat.SatelliteOnCommand("?;"));
    }

    [Fact]
    public void Ic9700_uses_satellite_mode_main_for_uplink_sub_for_downlink()
    {
        var p = new FakeIcom(0xA2);
        var d = RadioDrivers.Create(RadioModel.Ic9700);
        d.Init(p);
        p.Clear();
        d.SetTx(p, 145_850_000, CatMode.Fm);
        d.SetRx(p, 436_795_000, null);
        Assert.Equal(new[] { "07D0", "05" + Convert.ToHexString(IcomCiv.Bcd(145_850_000)), "0605", "07D1",
                             "07D1", "05" + Convert.ToHexString(IcomCiv.Bcd(436_795_000)) }, p.Cmds);
        Assert.Equal(436_795_000, d.ReadRx(p));
    }

    [Fact]
    public void Ic9700_init_turns_on_satellite_mode()
    {
        var p = new FakeIcom(0xA2);
        RadioDrivers.Create(RadioModel.Ic9700).Init(p);
        Assert.Equal("165A01", p.Cmds[0]);
    }

    [Fact]
    public void Ic7000_puts_tx_on_vfo_b_with_split_and_returns_to_a()
    {
        var p = new FakeIcom(0x70);
        var d = RadioDrivers.Create(RadioModel.Ic7000);
        d.Init(p);
        p.Clear();
        d.SetTx(p, 145_850_000, null);
        Assert.Equal(new[] { "0701", "05" + Convert.ToHexString(IcomCiv.Bcd(145_850_000)), "0700", "0F01" }, p.Cmds);
        p.Clear();
        d.SetTx(p, 145_851_000, null);
        Assert.DoesNotContain("0F01", p.Cmds);   // split già acceso
        p.Tx = true;
        Assert.True(d.Transmitting(p));
    }

    [Fact]
    public void Ts2000_enters_satellite_mode_and_uses_fa_down_fb_up()
    {
        var p = new FakeKenwood();
        var d = RadioDrivers.Create(RadioModel.Ts2000);
        d.Init(p);
        Assert.Equal(new[] { "SA;", "SA1000000;" }, p.Cmds);
        d.SetRx(p, 435_901_230, CatMode.Usb);
        d.SetTx(p, 145_898_770, CatMode.Lsb);
        Assert.Equal("FA00435901230;", p.Cmds[2]);
        Assert.Equal("FB00145898770;", p.Cmds[3]);
        Assert.Equal(4, p.Cmds.Count);            // nessun MD
        Assert.Equal(435_901_230, d.ReadRx(p));
    }

    // ---------------------------------------------------------------------------------------
    //  servizio
    // ---------------------------------------------------------------------------------------

    private static bool WaitFor(Func<bool> cond, int ms = 3000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until) { if (cond()) return true; Thread.Sleep(20); }
        return cond();
    }

    [Fact]
    public void Service_writes_rounded_frequencies_and_follows_dial()
    {
        var p = new FakeIcom(0xA2);
        using var cat = new CatService(() => p, RadioDrivers.Create(RadioModel.Ic9700),
                                       new CatOptions { IntervalMs = 30, StepHz = 10, DialToleranceHz = 50 });
        cat.SetTarget(new CatTarget(435_901_234, 145_898_766, CatMode.Usb, CatMode.Lsb));
        Assert.True(WaitFor(() => cat.Connected && p.Freq == 435_901_230));
        Assert.True(WaitFor(() => p.TxFreq == 145_898_770));
        Assert.Null(cat.Dial);

        // l'operatore gira la manopola di 2 kHz: pubblicato, non sovrascritto
        p.Freq = 435_903_230;
        Assert.True(WaitFor(() => cat.Dial is { Hz: 435_903_230 }));
        Thread.Sleep(150);
        Assert.Equal(435_903_230, p.Freq);

        // l'applicazione prende la nuova sintonia: si riparte da lì
        cat.SetTarget(new CatTarget(435_901_234, 145_898_766, CatMode.Usb, CatMode.Lsb)); // ancora vecchio
        Thread.Sleep(150);
        Assert.Equal(435_903_230, p.Freq);
        cat.SetTarget(new CatTarget(435_903_300, 145_896_700, CatMode.Usb, CatMode.Lsb, cat.Dial!.Value.Seq));
        Assert.True(WaitFor(() => p.Freq == 435_903_300));
    }

    [Fact]
    public void Service_pauses_without_target_and_on_ic7000_transmit()
    {
        var p = new FakeIcom(0x70);
        using var cat = new CatService(() => p, RadioDrivers.Create(RadioModel.Ic7000),
                                       new CatOptions { IntervalMs = 30 });
        Assert.True(WaitFor(() => cat.Connected && cat.Status.Contains("pausa")));
        Assert.DoesNotContain(p.Cmds, c => c.StartsWith("05", StringComparison.Ordinal));

        p.Tx = true;
        cat.SetTarget(new CatTarget(436_795_000, 145_850_000, CatMode.Fm, CatMode.Fm));
        Assert.True(WaitFor(() => cat.Status == "in trasmissione"));
        Assert.DoesNotContain(p.Cmds, c => c.StartsWith("05", StringComparison.Ordinal));

        p.Tx = false;
        Assert.True(WaitFor(() => p.Freq == 436_795_000 && p.TxFreq == 145_850_000 && p.Cmds.Contains("0F01")));
    }

    /// <summary>
    /// IC-7000: ogni scrittura del TX passa per il VFO B (la radio per un attimo riceve sul TX),
    /// quindi il TX si riscrive solo a 50 Hz di scarto in SSB e 500 Hz in FM; l'RX resta a 10 Hz.
    /// </summary>
    [Fact]
    public void Ic7000_rewrites_vfo_b_only_on_coarser_tx_steps()
    {
        var p = new FakeIcom(0x70);
        using var cat = new CatService(() => p, RadioDrivers.Create(RadioModel.Ic7000),
                                       new CatOptions { IntervalMs = 20, StepHz = 10 });
        cat.SetTarget(new CatTarget(435_640_000, 145_960_000, CatMode.Usb, CatMode.Lsb));
        Assert.True(WaitFor(() => p.Freq == 435_640_000 && p.TxFreq == 145_960_000));
        int VfoB() => p.Cmds.Count(c => c == "0701");
        int b0 = VfoB();

        // 30 Hz di Doppler sul TX: l'RX si aggiorna, il VFO B no
        cat.SetTarget(new CatTarget(435_640_090, 145_960_030, CatMode.Usb, CatMode.Lsb));
        Assert.True(WaitFor(() => p.Freq == 435_640_090));
        Thread.Sleep(100);
        Assert.Equal(145_960_000, p.TxFreq);
        Assert.Equal(b0, VfoB());

        // 60 Hz: ora sì
        cat.SetTarget(new CatTarget(435_640_180, 145_960_060, CatMode.Usb, CatMode.Lsb));
        Assert.True(WaitFor(() => p.TxFreq == 145_960_060));
        Assert.Equal(b0 + 1, VfoB());

        // uplink FM: 400 Hz non bastano, 600 sì
        cat.SetTarget(new CatTarget(436_795_000, 145_850_000, CatMode.Fm, CatMode.Fm));
        Assert.True(WaitFor(() => p.TxFreq == 145_850_000));
        cat.SetTarget(new CatTarget(436_795_000, 145_850_400, CatMode.Fm, CatMode.Fm));
        Thread.Sleep(150);
        Assert.Equal(145_850_000, p.TxFreq);
        cat.SetTarget(new CatTarget(436_795_000, 145_850_600, CatMode.Fm, CatMode.Fm));
        Assert.True(WaitFor(() => p.TxFreq == 145_850_600));
    }
}
