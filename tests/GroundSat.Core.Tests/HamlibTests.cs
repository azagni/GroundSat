// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Text;
using GroundSat.Core.Cat;
using Xunit;

namespace GroundSat.Core.Tests;

public class HamlibTests
{
    /// <summary>rigctld finto, protocollo esteso: VFOA/VFOB o Main/Sub, split, modi e PTT.</summary>
    private sealed class FakeRigctld : ICatPort
    {
        private readonly Queue<byte> _out = new();
        public readonly List<string> Cmds = [];
        public readonly Dictionary<string, long> Freq = new() { ["VFOA"] = 145_800_000, ["VFOB"] = 145_800_000, ["Main"] = 145_900_000, ["Sub"] = 435_800_000 };
        public readonly Dictionary<string, string> Mode = new();
        public string Vfo = "VFOA";
        public bool HasMainSub = true;
        public bool Silent;
        public bool Ptt;
        public long SplitFreq;
        public string SplitMode = "";
        public bool Split;
        public bool IsOpen => true;
        public void DiscardInput() => _out.Clear();
        public void Dispose() { }

        private void Reply(string cmd, int code, params string[] fields)
        {
            var sb = new StringBuilder();
            string[] p = cmd.Split(' ');
            sb.Append(p[0]).Append(":\n");
            foreach (string f in fields) sb.Append(f).Append('\n');
            sb.Append("RPRT ").Append(code.ToString(CultureInfo.InvariantCulture)).Append('\n');
            foreach (byte b in Encoding.ASCII.GetBytes(sb.ToString())) _out.Enqueue(b);
        }

        public void Write(byte[] data)
        {
            string c = Encoding.ASCII.GetString(data).Trim();
            Assert.StartsWith("+", c);
            c = c[1..];
            Cmds.Add(c);
            if (Silent) { Reply(c, -5); return; }
            string[] a = c.Split(' ');
            switch (a[0])
            {
                case "f": Reply(c, 0, $"Frequency: {Freq[Vfo]}"); break;
                case "F": Freq[Vfo] = long.Parse(a[1], CultureInfo.InvariantCulture); Reply(c, 0); break;
                case "M": Mode[Vfo] = a[1]; Reply(c, 0); break;
                case "V":
                    if (a[1] is "Main" or "Sub" && !HasMainSub) { Reply(c, -12); break; }
                    if (!Freq.ContainsKey(a[1])) { Reply(c, -1); break; }
                    Vfo = a[1]; Reply(c, 0); break;
                case "S": Split = a[1] == "1"; Reply(c, 0); break;
                case "I": SplitFreq = long.Parse(a[1], CultureInfo.InvariantCulture); Reply(c, 0); break;
                case "X": SplitMode = a[1]; Reply(c, 0); break;
                case "t": Reply(c, 0, $"PTT: {(Ptt ? 1 : 0)}"); break;
                case "U": Reply(c, HasMainSub ? 0 : -11); break;
                default: Reply(c, -4); break;
            }
        }

        public byte[] ReadUntil(byte terminator)
        {
            var l = new List<byte>();
            while (_out.Count > 0) { byte b = _out.Dequeue(); l.Add(b); if (b == terminator) return l.ToArray(); }
            throw new TimeoutException();
        }
    }

    [Fact]
    public void Parse_reads_fields_and_code()
    {
        var r = HamlibProtocol.Parse(["get_mode:", "Mode: USB", "Passband: 2400", "RPRT 0"]);
        Assert.Equal(0, r.Code);
        Assert.Equal("USB", r.Fields["Mode"]);
        Assert.Equal("2400", r.Fields["passband"]);
        Assert.Equal(-11, HamlibProtocol.Parse(["set_func: SATMODE 1", "RPRT -11"]).Code);
    }

    [Fact]
    public void ParseList_reads_rigctld_list()
    {
        const string text =
            " Rig #  Mfg                    Model                   Version         Status      Macro\r\n" +
            "     1  Hamlib                 Dummy                   20240709.0      Stable      RIG_MODEL_DUMMY\r\n" +
            "  2014  Kenwood                TS-2000                 20250515.2      Stable      RIG_MODEL_TS2000\r\n" +
            "  3081  Icom                   IC-9700                 20250517.20     Stable      RIG_MODEL_IC9700\r\n" +
            "     5  TRXManager             TRXManager 5.7.630+     20210613.0      Stable      RIG_MODEL_TRXMANAGER_RIG\r\n";
        var l = Rigctld.ParseList(text);
        Assert.Equal(4, l.Count);
        Assert.Equal(new HamlibRig(3081, "Icom", "IC-9700", "Stable"), l[2]);
        Assert.Equal("TRXManager 5.7.630+", l[3].Model);
        Assert.Equal("Icom IC-9700  (3081)", l[2].ToString());
    }

    [Fact]
    public void Split_rx_on_current_vfo_tx_with_split_freq_once()
    {
        var p = new FakeRigctld();
        var d = new HamlibDriver(HamlibVfoMode.Split);
        Assert.False(d.FullDuplex);
        d.Init(p);
        d.SetRx(p, 435_851_230, CatMode.Usb);
        d.SetTx(p, 145_948_770, CatMode.Lsb);
        d.SetTx(p, 145_948_700, null);
        Assert.Equal(435_851_230, p.Freq["VFOA"]);
        Assert.Equal("USB", p.Mode["VFOA"]);
        Assert.True(p.Split);
        Assert.Equal(145_948_700, p.SplitFreq);
        Assert.Equal("LSB", p.SplitMode);
        Assert.Single(p.Cmds, c => c.StartsWith("S ", StringComparison.Ordinal));
        Assert.Equal(435_851_230, d.ReadRx(p));
    }

    [Fact]
    public void MainSub_puts_downlink_on_sub_uplink_on_main_and_ends_on_sub()
    {
        var p = new FakeRigctld();
        var d = new HamlibDriver(HamlibVfoMode.MainSub);
        Assert.True(d.FullDuplex);
        d.Init(p);
        Assert.Contains("U SATMODE 1", p.Cmds);
        d.SetRx(p, 435_850_000, CatMode.Usb);
        d.SetTx(p, 145_950_000, CatMode.Lsb);
        Assert.Equal(435_850_000, p.Freq["Sub"]);
        Assert.Equal(145_950_000, p.Freq["Main"]);
        Assert.Equal("LSB", p.Mode["Main"]);
        Assert.Equal("Sub", p.Vfo);
        Assert.Equal(435_850_000, d.ReadRx(p));
    }

    [Fact]
    public void MainSub_on_radio_without_bands_explains_what_to_choose()
    {
        var p = new FakeRigctld { HasMainSub = false };
        var ex = Assert.Throws<InvalidOperationException>(() => new HamlibDriver(HamlibVfoMode.MainSub).Init(p));
        Assert.Contains("Split", ex.Message);
    }

    [Fact]
    public void Silent_radio_is_a_timeout()
    {
        var p = new FakeRigctld { Silent = true };
        Assert.Throws<TimeoutException>(() => new HamlibDriver(HamlibVfoMode.Split).Init(p));
    }

    [Fact]
    public void Ptt_is_read()
    {
        var p = new FakeRigctld();
        var d = new HamlibDriver(HamlibVfoMode.Split);
        Assert.False(d.Transmitting(p));
        p.Ptt = true;
        Assert.True(d.Transmitting(p));
    }

    [Fact]
    public void Service_with_split_does_not_touch_tx_while_transmitting()
    {
        var p = new FakeRigctld();
        using var svc = new CatService(() => p, new HamlibDriver(HamlibVfoMode.Split), new CatOptions { IntervalMs = 20 });
        svc.SetTarget(new CatTarget(435_850_000, 145_950_000, CatMode.Usb, CatMode.Lsb));
        Assert.True(SpinWait.SpinUntil(() => p.SplitFreq == 145_950_000, 3000));
        p.Ptt = true;
        Thread.Sleep(100);
        svc.SetTarget(new CatTarget(435_850_000, 145_960_000, CatMode.Usb, CatMode.Lsb));
        Thread.Sleep(200);
        Assert.Equal(145_950_000, p.SplitFreq);
        p.Ptt = false;
        Assert.True(SpinWait.SpinUntil(() => p.SplitFreq == 145_960_000, 3000));
    }

    [Fact]
    public void Rigctld_arguments()
    {
        using var r = new Rigctld(@"C:\x\rigctld.exe", 3081, "COM7", 115200, 4534, "A2");
        Assert.Equal("-m 3081 -t 4534 -T 127.0.0.1 -r COM7 -s 115200 -c 0xA2", r.Arguments);
        using var d = new Rigctld(@"C:\x\rigctld.exe", 1, "", 0, 4534);
        Assert.Equal("-m 1 -t 4534 -T 127.0.0.1", d.Arguments);
    }

    /// <summary>Dal vivo, solo se sul PC c'è un rigctld: radio Dummy di Hamlib, porta TCP 45999.</summary>
    [Fact]
    public void Live_dummy_rig_through_real_rigctld()
    {
        string? exe = Rigctld.Find();
        if (exe is null) return;
        using var rig = new Rigctld(exe, 1, "", 0, 45999);
        rig.EnsureRunning();
        using var p = new TcpCatPort("127.0.0.1", 45999);
        var d = new HamlibDriver(HamlibVfoMode.Split);
        d.Init(p);
        d.SetRx(p, 435_851_230, CatMode.Usb);
        d.SetTx(p, 145_948_770, CatMode.Lsb);
        Assert.Equal(435_851_230, d.ReadRx(p));
        Assert.False(d.Transmitting(p));
        Assert.Contains(Rigctld.ListRigs(exe), r => r.Id == 3081);
    }
}
