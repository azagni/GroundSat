// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Apps;
using Xunit;

namespace GroundSat.Core.Tests;

public class AppCommandTests
{
    [Theory]
    [InlineData("", "", "")]
    [InlineData(@"C:\WSJT\wsjtx\bin\wsjtx.exe", @"C:\WSJT\wsjtx\bin\wsjtx.exe", "")]
    [InlineData(@"""C:\Program Files\wsjtx\bin\wsjtx.exe"" --rig-name=SAT", @"C:\Program Files\wsjtx\bin\wsjtx.exe", "--rig-name=SAT")]
    [InlineData(@"C:\Program Files\direwolf\direwolf.exe -c sat.conf", @"C:\Program Files\direwolf\direwolf.exe", "-c sat.conf")]
    [InlineData(@"C:\Dropbox\FT8Pilota\AVVIA_SMARTCW.bat", @"C:\Dropbox\FT8Pilota\AVVIA_SMARTCW.bat", "")]
    [InlineData(@"C:\tools\dec.exe.old\dec.py {norad}", @"C:\tools\dec.exe.old\dec.py", "{norad}")]
    [InlineData(@"""C:\senza fine", @"C:\senza fine", "")]
    [InlineData("prog arg1 arg2", "prog", "arg1 arg2")]
    public void Split(string cmd, string exe, string args)
    {
        var r = AppCommand.Split(cmd);
        Assert.Equal(exe, r.Exe);
        Assert.Equal(args, r.Args);
    }

    [Fact]
    public void Expand_replaces_known_keeps_unknown()
    {
        var v = new Dictionary<string, string> { ["sat"] = "FO-29", ["norad"] = "24278", ["freq"] = "435850000", ["modo"] = "USB" };
        Assert.Equal("--sat FO-29 --id 24278 -f 435850000 USB {altro}",
                     AppCommand.Expand("--sat {sat} --id {NORAD} -f {freq} {Modo} {altro}", v));
        Assert.Equal("nessuno", AppCommand.Expand("nessuno", v));
        Assert.Equal("aperta {sat", AppCommand.Expand("aperta {sat", v));
    }

    [Theory]
    [InlineData(@"""C:\Program Files\wsjtx\bin\wsjtx.exe"" -r SAT", "wsjtx")]
    [InlineData(@"C:\Dropbox\FT8Pilota\AVVIA_SMARTCW.bat", "SMARTCW")]
    [InlineData("", "")]
    public void ShortName(string cmd, string name) => Assert.Equal(name, AppCommand.ShortName(cmd));

    [Fact]
    public void Detect_takes_first_existing()
    {
        Assert.Equal(@"C:\Ham\MMSSTV\MMSSTV.EXE", AppCommand.Detect("SSTV", p => p == @"C:\Ham\MMSSTV\MMSSTV.EXE"));
        Assert.Null(AppCommand.Detect("SSTV", _ => false));
        Assert.Null(AppCommand.Detect("CubeSat 10 GHz", _ => true));
    }
}
