// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Cat;
using GroundSat.Core.Decoders;
using Xunit;

namespace GroundSat.Core.Tests;

public class AprsTests
{
    private sealed class FakePtt : IPtt
    {
        public bool Dead;
        public bool IsOn { get; private set; }
        public void Set(bool on) => IsOn = on && !Dead;
        public void Dispose() => IsOn = false;
    }

    private sealed class FakeAudio : ITxAudio
    {
        public float[]? Played;
        public int Stops;
        public double Level { set { } }
        public void Play(float[] samples, double delayS) => Played = samples;
        public void Stop() => Stops++;
        public void Dispose() { }
    }

    private static string Is(AprsMessage? m) => m is null ? "null" : $"{m.From}>{m.To}|{m.Text}|{m.Repeater}|{m.Id}|{m.Grid}|{m.IsCq}";

    [Fact]
    public void A_message_goes_there_and_back()
    {
        var f = AprsMessage.Build("I2KBD", "IW6NXR", "JN45 599", ["DP0SNX"]);
        Assert.True(Ax25.CheckFcs(f));
        Assert.True(Ax25.ToText(f) == "I2KBD>APZGST,DP0SNX::IW6NXR   :JN45 599", Ax25.ToText(f));
        Assert.True(Is(AprsMessage.Parse(f)) == "I2KBD>IW6NXR|JN45 599|||JN45|False", Is(AprsMessage.Parse(f)));
    }

    [Theory]
    [InlineData("APDW17", ":CQ       :CQ JN72", "IW6NXR>CQ|CQ JN72|DP0SNX||JN72|True")]
    [InlineData("APDW17", ":I2KBD-7  :ciao{12", "IW6NXR>I2KBD-7|ciao|DP0SNX|12||False")]
    [InlineData("CQ", "JN72 hello", "IW6NXR>CQ|JN72 hello|DP0SNX||JN72|True")]
    [InlineData("I2KBD", "599 JN72cm", "IW6NXR>I2KBD|599 JN72cm|DP0SNX||JN72cm|False")]
    [InlineData("APRS", "=4500.00N/01200.00E-prova", "IW6NXR>|=4500.00N/01200.00E-prova|DP0SNX|||False")]
    public void Heard_frames_are_read(string dst, string info, string expected)
    {
        var m = AprsMessage.Parse(Ax25.BuildUi("IW6NXR", dst, ["DP0SNX*"], info));
        Assert.True(Is(m) == expected, Is(m));
    }

    [Fact]
    public void Text_calls_and_paths_are_checked()
    {
        Assert.True(AprsMessage.Clean("  perché no? {~|} l’ora è  ") == "perche no? } l'ora e");
        Assert.True(AprsMessage.Clean(new string('x', 90)).Length == 67);
        Assert.True(AprsMessage.ValidCall("I2KBD") && AprsMessage.ValidCall("I2KBD-15") && !AprsMessage.ValidCall("I2KBD-16") && !AprsMessage.ValidCall("CIAO") && !AprsMessage.ValidCall(""));
        Assert.True(AprsMessage.Path("wide1-1, wide2-1") is ["WIDE1-1", "WIDE2-1"]);
        Assert.True(AprsMessage.Path("") is { Length: 0 } && AprsMessage.Path("TROPPOLUNGO") is null);
    }

    [Fact]
    public void Position_is_in_degrees_and_minutes()
    {
        string t = Ax25.ToText(AprsMessage.BuildPosition("I2KBD", 45.4642, -9.19, "JN45", ["ARISS"]));
        Assert.True(t == "I2KBD>APZGST,ARISS:!4527.85N/00911.40W-JN45", t);
        t = Ax25.ToText(AprsMessage.BuildPosition("I2KBD", -45.99999, 9, "", []));
        Assert.True(t == "I2KBD>APZGST:!4600.00S/00900.00E-", t);
    }

    [Fact]
    public void The_transmitted_audio_is_decoded()
    {
        var f = AprsMessage.Build("I2KBD", "CQ", "CQ JN45", ["ARISS"]);
        var d = new Afsk1200Decoder(48000);
        string got = "";
        d.Frame += x => got = x.Text;
        d.Process(PacketTransmitter.Samples(f, 350));
        d.Process(new float[4800]);
        Assert.True(got == "I2KBD>APZGST,ARISS::CQ       :CQ JN45", got);
    }

    [Fact]
    public void It_waits_for_the_channel_keys_plays_and_releases()
    {
        var t = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var (ptt, audio, busy) = (new FakePtt(), new FakeAudio(), true);
        using var tx = new PacketTransmitter(ptt, audio, () => busy, () => t);
        int started = 0, done = 0;
        tx.Started += (_, _) => started++;
        tx.Completed += (_, _) => done++;
        void Run(double s) { for (int i = 0; i < s * 50; i++) { t = t.AddMilliseconds(20); tx.Step(); } }
        Assert.True(tx.Send(AprsMessage.Build("I2KBD", "CQ", "CQ JN45", ["ARISS"])));
        Assert.True(!tx.Send([1]));
        Run(1);
        Assert.True(!ptt.IsOn && audio.Played is null);
        busy = false;
        Run(0.1);
        Assert.True(ptt.IsOn && audio.Played is not null && started == 1);
        Run(2);
        Assert.True(!ptt.IsOn && done == 1 && !tx.Active);
    }

    [Fact]
    public void A_channel_always_busy_waits_three_seconds_and_a_dead_ptt_stops()
    {
        var t = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var (ptt, audio) = (new FakePtt { Dead = true }, new FakeAudio());
        using var tx = new PacketTransmitter(ptt, audio, () => true, () => t);
        string why = "";
        tx.Failed += w => why = w;
        tx.Send(AprsMessage.Build("I2KBD", "CQ", "CQ", []));
        for (int i = 0; i < 50 * 2.8; i++) { t = t.AddMilliseconds(20); tx.Step(); }
        Assert.True(tx.Active && !tx.OnAir);
        for (int i = 0; i < 50 * 2; i++) { t = t.AddMilliseconds(20); tx.Step(); }
        Assert.True(why == "il PTT non risponde" && !tx.Active && audio.Played is null, why);
    }
}
