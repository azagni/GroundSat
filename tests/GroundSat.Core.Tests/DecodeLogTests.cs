// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Decoders;
using Xunit;

namespace GroundSat.Core.Tests;

public class DecodeLogTests
{
    private static string Temp() => Path.Combine(Path.GetTempPath(), "gs-log-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("AX.25 AFSK 1200", "RS0ISS>CQ,ARISS:ciao", "AX25.txt")]
    [InlineData("AX.25 G3RUH 9600", "RS0ISS>CQ:ciao", "AX25.txt")]
    [InlineData("BPSK 1200", "ITMSAT-1>CQ:tlm", "AX25.txt")]
    [InlineData("AX.25 BPSK 1200", "ITMSAT-1>CQ:tlm", "AX25.txt")]
    [InlineData("BPSK 1200", "[FUNcube-1 · WO3 · RS 0 corr.] batteria 8,1 V", "FUNcube.txt")]
    [InlineData("CW", "[20 wpm] DE I2KBD", "CW.txt")]
    [InlineData("SSTV", "[PD120] 496 righe", "SSTV.txt")]
    [InlineData("FT4", "CQ I2KBD JN45", "FT4.txt")]
    [InlineData("Nuovo", "x", "Altri.txt")]
    public void Each_kind_has_its_file(string decoder, string text, string file)
    {
        Assert.True(DecodeLog.FileName(decoder, text) == file);
    }

    [Fact]
    public void A_line_always_has_six_fields()
    {
        string l = DecodeLog.Line(new DateTime(2027, 1, 1, 18, 55, 12, DateTimeKind.Utc), "ITAMSAT", "CW", double.NaN, "a\tb\r\nc", "4142");
        Assert.True(l == "2027-01-01 18:55:12Z\tITAMSAT\tCW\t\ta b c\t4142");
    }

    [Fact]
    public void The_header_is_written_once()
    {
        string dir = Temp();
        try
        {
            DecodeLog.Append(dir, "CW.txt", ["uno"]);
            DecodeLog.Append(dir, "CW.txt", ["due"]);
            Assert.True(File.ReadAllLines(Path.Combine(dir, "CW.txt")).SequenceEqual([DecodeLog.Header, "uno", "due"]));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_old_daily_log_is_split_by_kind_and_kept()
    {
        string old = Temp(), dir = Temp();
        try
        {
            Directory.CreateDirectory(old);
            string cw1 = "2026-12-30 10:00:00Z\tA\tCW\t5.0\t[20 wpm] UNO\t", ax = "2026-12-30 10:01:00Z\tB\tAX.25 AFSK 1200\t9.0\tA>B:x\t00", cw2 = "2026-12-31 10:00:00Z\tA\tCW\t5.0\tDUE\t";
            File.WriteAllLines(Path.Combine(old, "2026-12-31.txt"), [cw2]);
            File.WriteAllLines(Path.Combine(old, "2026-12-30.txt"), [cw1, ax, "riga rotta"]);
            Assert.True(DecodeLog.Import(old, dir) == 3);
            Assert.True(File.ReadAllLines(Path.Combine(dir, "CW.txt")).SequenceEqual([DecodeLog.Header, cw1, cw2]));
            Assert.True(File.ReadAllLines(Path.Combine(dir, "AX25.txt")).SequenceEqual([DecodeLog.Header, ax]));
            Assert.True(Directory.GetFiles(old).Length == 2);
            Assert.True(DecodeLog.Import(old, dir) == 0);      // una volta sola
        }
        finally { Directory.Delete(old, true); if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
