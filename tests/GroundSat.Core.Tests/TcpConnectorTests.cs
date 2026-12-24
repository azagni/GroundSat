// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using GroundSat.Core.Cat;
using Xunit;

namespace GroundSat.Core.Tests;

/// <summary>Occupa tutto il pool di thread: gira da solo per non rallentare gli altri test.</summary>
[CollectionDefinition("Pool occupato", DisableParallelization = true)]
public sealed class BusyPoolCollection;

[Collection("Pool occupato")]
public class TcpConnectorTests
{
    private static TcpListener Listen()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return l;
    }

    private static int Port(TcpListener l) => ((IPEndPoint)l.LocalEndpoint).Port;

    /// <summary>Il difetto del 24/12/2026: server pronto, ma col pool occupato il collegamento scadeva.</summary>
    [Fact]
    public void Connects_while_the_thread_pool_is_busy()
    {
        var l = Listen();
        int port = Port(l), ok = 0;
        using var stop = new ManualResetEventSlim();
        using var done = new CountdownEvent(300);
        for (int i = 0; i < 300; i++)
            ThreadPool.UnsafeQueueUserWorkItem(_ => { stop.Wait(); done.Signal(); }, null);
        try
        {
            var t = new Thread(() =>
            {
                for (int k = 0; k < 10; k++)
                    try { using var c = TcpConnector.Connect("127.0.0.1", port, 300); if (c.Connected) ok++; }
                    catch (TimeoutException) { }
            });
            t.Start();
            t.Join();
        }
        finally
        {
            stop.Set();
            done.Wait();
            l.Stop();
        }
        Assert.Equal(10, ok);
    }

    /// <summary>"localhost" vale prima ::1: con un server solo IPv4 si perdevano 2 secondi a ogni collegamento.</summary>
    [Fact]
    public void Localhost_reaches_an_ipv4_server_at_once()
    {
        var l = Listen();
        try
        {
            var sw = Stopwatch.StartNew();
            using var p = new TcpCatPort("localhost", Port(l));
            Assert.True(p.IsOpen);
            Assert.True(sw.ElapsedMilliseconds < 1000, $"{sw.ElapsedMilliseconds} ms");
        }
        finally { l.Stop(); }
    }

    [Fact]
    public void Closed_port_is_reported()
    {
        var l = Listen();
        int port = Port(l);
        l.Stop();
        Assert.Throws<IOException>(() => new TcpCatPort("127.0.0.1", port, 6000));
    }
}
