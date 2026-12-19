// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Rotator;

namespace GroundSat.Core.Tests;

public class RotatorTests
{
    [Theory]
    [InlineData("+0030+0000", 30, 0.0)]       // ARCO (GS-232A), risposta reale del 19/12/2026
    [InlineData("+0123+0045", 123, 45.0)]
    [InlineData("AZ=123  EL=045", 123, 45.0)] // GS-232B
    [InlineData("AZ=359", 359, null)]
    [InlineData("+0030", 30, null)]
    public void Parse_Gs232(string reply, double az, double? el)
    {
        Assert.True(Gs232.TryParse(reply, out var p));
        Assert.Equal(az, p.AzDeg);
        Assert.Equal(el, p.ElDeg);
    }

    [Fact]
    public void Parse_Garbage() => Assert.False(Gs232.TryParse("?>", out _));

    [Fact]
    public void Move_Commands()
    {
        Assert.Equal("M030", Gs232.Move(29.6, null));
        Assert.Equal("W359 045", Gs232.Move(359.2, 45.4));
        Assert.Equal("W000 000", Gs232.Move(-3, -10));
    }

    private static readonly RotatorConfig Az360 = new() { MinAzDeg = 0, MaxAzDeg = 360, ToleranceDeg = 2 };
    private static readonly RotatorConfig Az450 = new() { MinAzDeg = 0, MaxAzDeg = 450, ToleranceDeg = 2 };

    [Fact]
    public void Plan_NorthCrossing_UsesOverlap()
    {
        // passaggio da 320° a 40° passando per il Nord
        double[] path = [320, 340, 0, 20, 40];
        var (lo, hi) = RotatorTracker.PlanWindow(path, Az450, 300);
        Assert.Equal(320, lo);
        Assert.Equal(400, hi);   // con la sovrapposizione: 320 → 400 senza fare il giro
        var (lo0, hi0) = RotatorTracker.PlanWindow(path, Az360, 300);
        Assert.True(hi0 - lo0 == 80); // senza sovrapposizione non sta: resta la scelta meno fuori corsa
    }

    [Fact]
    public void Track_StaysOnPlannedSide()
    {
        var t = new RotatorTracker(Az450);
        double[] path = [320, 340, 0, 20, 40];
        var now = DateTime.UtcNow;
        var r = t.Target(10, 30, 0, "p1", path, now.AddMinutes(-3), now, new RotatorPosition(355, null));
        Assert.NotNull(r);
        Assert.Equal(370, r!.Value.AzDeg);   // 10° comandato come 370°, oltre il Nord
        Assert.Null(r.Value.ElDeg);          // rotore solo azimut
    }

    [Fact]
    public void Track_ToleranceAndPreposition()
    {
        var t = new RotatorTracker(Az360 with { HasElevation = true, PrepositionMinutes = 2 });
        double[] path = [100, 150, 200];
        var now = DateTime.UtcNow;
        // dentro la tolleranza: nessun comando
        Assert.Null(t.Target(101, 20, 0, "p", path, now.AddMinutes(-1), now, new RotatorPosition(100, 19)));
        // sotto l'orizzonte, AOS fra 1 minuto: ci si porta sull'azimut di levata
        var pre = t.Target(80, -5, 0, "q", path, now.AddMinutes(1), now, new RotatorPosition(30, 10));
        Assert.Equal(100, pre!.Value.AzDeg);
        Assert.Equal(0, pre.Value.ElDeg);
        // AOS fra 10 minuti: fermo
        Assert.Null(t.Target(80, -5, 0, "q", path, now.AddMinutes(10), now, new RotatorPosition(30, 10)));
    }

    /// <summary>Rotore finto: registra i comandi e risponde come l'ARCO.</summary>
    private sealed class FakeLink : IRotatorLink
    {
        public readonly List<string> Sent = [];
        public double Az = 30;
        public bool IsOpen => true;
        public string? Exchange(string command, bool expectReply)
        {
            lock (Sent) Sent.Add(command);
            if (command.StartsWith('M')) Az = int.Parse(command[1..]);
            return expectReply ? $"+0{Az:000}+0000" : null;
        }
        public void Dispose() { }
    }

    [Fact]
    public void Service_ReadsMovesAndStops()
    {
        var fake = new FakeLink();
        using var svc = new RotatorService(() => fake, readElevation: false);
        SpinWait.SpinUntil(() => svc.Position is not null, 3000);
        Assert.Equal(30, svc.Position!.Value.AzDeg);
        Assert.Null(svc.Position.Value.ElDeg);
        svc.Move(45, null);
        SpinWait.SpinUntil(() => svc.Position?.AzDeg == 45, 3000);
        Assert.Equal(45, svc.Position!.Value.AzDeg);
        svc.Move(90, null);
        svc.Stop();   // lo STOP annulla un movimento non ancora inviato (se già partito, lo ferma)
        SpinWait.SpinUntil(() => svc.LastCommand == "S", 3000);
        Assert.Equal("S", svc.LastCommand);
        lock (fake.Sent)
        {
            Assert.All(fake.Sent, c => Assert.Matches("^(C|M045|M090|S)$", c));
            Assert.True(fake.Sent.LastIndexOf("S") > fake.Sent.LastIndexOf("M090"));
        }
    }
}
