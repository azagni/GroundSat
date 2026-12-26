// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using System.Text;
using GroundSat.Core.Net;
using GroundSat.Core.Rotator;
using Xunit;

namespace GroundSat.Core.Tests;

public class NetTests
{
    private sealed class Echo(int port) : GroundSat.Core.Net.LineServer(port, true)
    {
        public override string? Handle(string line, out bool close) { close = false; return line + "\n"; }
    }

    /// <summary>Fermato mentre il suo thread sta per mettersi in ascolto: un'eccezione lì chiuderebbe il programma.</summary>
    [Fact]
    public void Server_StoppedAtOnce_DoesNotThrowInItsThread()
    {
        // più server che core: il thread viene sospeso proprio fra il controllo e l'ascolto
        var all = Enumerable.Range(0, 4 * Environment.ProcessorCount).Select(k => new Thread(() =>
        {
            for (int i = 0; i < 250; i++)
            {
                var s = new Echo(0);
                Thread.SpinWait((i * 7 + k) % 60 * 50);
                s.Dispose();
            }
        })).ToList();
        all.ForEach(t => t.Start());
        all.ForEach(t => t.Join());
    }

    private sealed class FakeRig : IRigEndpoint
    {
        public RigSnapshot? Snapshot { get; set; } = new(435_901_230, 145_898_770, "USB", 2400);
        public long? Tuned;
        public bool SetRxHz(long hz) { Tuned = hz; return Snapshot is not null; }
    }

    private sealed class FakeRot : IRotatorEndpoint
    {
        public RotatorSnapshot? Snapshot { get; set; } = new(123.4, 12.5, false);
        public (double Az, double? El)? Moved;
        public bool Stopped, Parked;
        public bool? Track;
        public bool SetPosition(double azDeg, double? elDeg) { Moved = (azDeg, elDeg); return Snapshot is not null; }
        public void Stop() => Stopped = true;
        public void Park() => Parked = true;
        public void SetTracking(bool on) => Track = on;
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private static int FreeUdpPair()
    {
        for (int i = 0; i < 50; i++)
        {
            int p = Random.Shared.Next(40000, 60000);
            try
            {
                using var a = new UdpClient(new IPEndPoint(IPAddress.Loopback, p));
                using var b = new UdpClient(new IPEndPoint(IPAddress.Any, p + 1));
                return p;
            }
            catch (SocketException) { }
        }
        throw new InvalidOperationException("nessuna coppia di porte UDP libera");
    }

    // ---------------------------------------------------------------------------------------

    [Fact]
    public void Pst_messages_are_built_and_parsed()
    {
        Assert.Equal("<PST><AZIMUTH>85</AZIMUTH><ELEVATION>23</ELEVATION></PST>", PstProtocol.Move(85.2, 22.6));
        Assert.Equal("<PST><AZIMUTH>10</AZIMUTH></PST>", PstProtocol.Move(370, null));    // sovrapposizione → 0-360
        Assert.True(PstProtocol.TryParsePosition("AZ:123.4", out var ax, out double v));
        Assert.Equal(("AZ", 123.4), (ax, v));
        Assert.True(PstProtocol.TryParsePosition("EL:5", out ax, out v));
        Assert.Equal(("EL", 5.0), (ax, v));
        Assert.False(PstProtocol.TryParsePosition("OK:ACQ:1", out _, out _));

        var p = PstProtocol.Parse("<PST><STOP>1</STOP><TRACK>0</TRACK><AZIMUTH>85</AZIMUTH></PST>")!.Value;
        Assert.Equal(new[] { ("STOP", "1"), ("TRACK", "0"), ("AZIMUTH", "85") }, p.Commands);
        Assert.Equal(new[] { "AZ?" }, PstProtocol.Parse("<PST>AZ?</PST>")!.Value.Queries);
        Assert.Null(PstProtocol.Parse("AZIMUTH 85"));
    }

    [Fact]
    public void Rigctld_answers_like_hamlib()
    {
        var rig = new FakeRig();
        int port = FreePort();
        using var srv = new RigctldServer(rig, port);
        Assert.Equal("435901230\n", srv.Handle("f", out _));
        Assert.Equal("get_freq:\nFrequency: 435901230\nRPRT 0\n", srv.Handle("+f", out _));
        Assert.Equal("435901230\n", srv.Handle(@"\get_freq", out _));
        Assert.Equal("USB\n2400\n", srv.Handle("m", out _));
        Assert.Equal("get_mode:\nMode: USB\nPassband: 2400\nRPRT 0\n", srv.Handle("+m", out _));
        Assert.Equal("1\nVFOB\n", srv.Handle("s", out _));
        Assert.Equal("145898770\n", srv.Handle("i", out _));
        Assert.Equal("0\n", srv.Handle(@"\chk_vfo", out _));
        Assert.Equal("0\n", srv.Handle("t", out _));
        Assert.Equal("RPRT -11\n", srv.Handle("T 1", out _));     // niente PTT da fuori
        Assert.Equal("RPRT -4\n", srv.Handle("xyz", out _));
        string ds = srv.Handle(@"\dump_state", out _)!;
        Assert.StartsWith("1\n1\n0\n150000.000000 1500000000.000000", ds);
        Assert.EndsWith("\ndone\n", ds);

        Assert.Equal("RPRT 0\n", srv.Handle("F 435903000", out _));
        Assert.Equal(435_903_000, rig.Tuned);
        Assert.Equal("set_freq: 145800000.000000\nRPRT 0\n", srv.Handle("+F 145800000.000000", out _));

        rig.Snapshot = null;
        Assert.Equal("RPRT -11\n", srv.Handle("f", out _));
        Assert.Null(srv.Handle("q", out bool close));
        Assert.True(close);
    }

    [Fact]
    public void Rigctld_serves_over_tcp()
    {
        int port = FreePort();
        using var srv = new RigctldServer(new FakeRig(), port);
        using var c = new TcpClient("127.0.0.1", port);
        using var s = c.GetStream();
        var w = new StreamWriter(s, Encoding.ASCII) { NewLine = "\n", AutoFlush = true };
        var r = new StreamReader(s, Encoding.ASCII);
        w.WriteLine("f");
        Assert.Equal("435901230", r.ReadLine());
        w.WriteLine("+m");
        Assert.Equal("get_mode:", r.ReadLine());
        Assert.Equal("Mode: USB", r.ReadLine());
    }

    [Fact]
    public void Rotctld_reads_moves_and_checks_limits()
    {
        var rot = new FakeRot();
        using var srv = new RotctldServer(rot, new RotatorLimits(0, 450, 0, 90), FreePort());
        Assert.Equal("123.400000\n12.500000\n", srv.Handle("p", out _));
        Assert.Equal("get_pos:\nAzimuth: 123.400000\nElevation: 12.500000\nRPRT 0\n", srv.Handle("+p", out _));
        Assert.Equal("RPRT 0\n", srv.Handle("P 200.5 30", out _));
        Assert.Equal((200.5, (double?)30), rot.Moved);
        Assert.Equal("RPRT -1\n", srv.Handle("P 460 10", out _));
        Assert.Equal("RPRT -1\n", srv.Handle("P 100 95", out _));
        Assert.Equal("RPRT 0\n", srv.Handle("S", out _));
        Assert.True(rot.Stopped);
        Assert.Equal("RPRT 0\n", srv.Handle(@"\park", out _));
        Assert.True(rot.Parked);
        rot.Snapshot = null;
        Assert.Equal("RPRT -11\n", srv.Handle("p", out _));
    }

    [Fact]
    public void Pst_udp_server_executes_commands_and_answers_queries()
    {
        var rot = new FakeRot();
        int port = FreeUdpPair();
        using var srv = new PstUdpServer(rot, port);
        Assert.Empty(srv.Process("<PST><AZIMUTH>85</AZIMUTH><ELEVATION>23</ELEVATION></PST>"));
        Assert.Equal((85.0, (double?)23), rot.Moved);
        srv.Process("<PST><STOP>1</STOP><TRACK>0</TRACK></PST>").ToList();
        Assert.True(rot.Stopped);
        Assert.False(rot.Track);
        Assert.Equal(new[] { "AZ:123.4\r" }, srv.Process("<PST>AZ?</PST>"));
        Assert.Equal(new[] { "EL:12.5\r" }, srv.Process("<PST>EL?</PST>"));
        Assert.Equal(new[] { "MODE:0\r" }, srv.Process("<PST>MODE?</PST>"));
    }

    /// <summary>PstRotator finto: ascolta sulla porta di controllo e risponde alla porta + 1.</summary>
    [Fact]
    public void Pst_backend_talks_to_pstrotator_over_udp()
    {
        int port = FreeUdpPair();
        using var fake = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
        var got = new List<string>();
        double az = 30;
        var t = new Thread(() =>
        {
            try
            {
                while (true)
                {
                    IPEndPoint? ep = null;
                    string m = Encoding.ASCII.GetString(fake.Receive(ref ep));
                    lock (got) got.Add(m);
                    var p = PstProtocol.Parse(m)!.Value;
                    foreach (var (n, v) in p.Commands) if (n == "AZIMUTH") az = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
                    foreach (var q in p.Queries)
                    {
                        string r = q == "AZ?" ? $"AZ:{az:0.0}\r".Replace(',', '.') : "EL:0.0\r";
                        byte[] b = Encoding.ASCII.GetBytes(r);
                        fake.Send(b, b.Length, new IPEndPoint(IPAddress.Loopback, port + 1));
                    }
                }
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }) { IsBackground = true };
        t.Start();

        using (var be = new PstRotatorBackend("127.0.0.1", port, readElevation: false))
        {
            Assert.Equal(new RotatorPosition(30, null), be.Read());
            be.Move(95.4, null);
            Thread.Sleep(100);
            Assert.Equal(95, be.Read()!.Value.AzDeg);
            be.Stop();
            Thread.Sleep(100);
        }
        fake.Dispose();
        lock (got)
        {
            Assert.Contains("<PST><AZIMUTH>95</AZIMUTH></PST>", got);
            Assert.Contains(PstProtocol.Stop, got);
        }
    }
}
