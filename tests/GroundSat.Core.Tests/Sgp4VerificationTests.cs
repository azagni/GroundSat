// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using GroundSat.Core.Orbit;
using Xunit.Abstractions;

namespace GroundSat.Core.Tests;

/// <summary>
/// Verifica del propagatore contro i casi ufficiali di Vallado et al. (AIAA 2006-6753):
/// SGP4-VER.TLE contiene 33 satelliti con intervalli di propagazione, tcppver.out le
/// posizioni/velocità TEME prodotte dal codice C++ di riferimento (WGS-72, modo 'i').
/// Stessa procedura del test di python-sgp4.
/// </summary>
public class Sgp4VerificationTests(ITestOutputHelper output)
{
    private const double Tolerance = 2e-7; // km e km/s, come python-sgp4

    private static string DataPath(string name) => Path.Combine(AppContext.BaseDirectory, "Data", name);

    private sealed record Expected(double Tsince, double[] Rv);

    private static List<(string SatNum, List<Expected> Lines)> ReadTcppver()
    {
        var blocks = new List<(string, List<Expected>)>();
        List<Expected>? current = null;
        foreach (string raw in File.ReadLines(DataPath("tcppver.out")))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            string[] f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length == 2 && f[1] == "xx")
            {
                current = new List<Expected>();
                blocks.Add((f[0], current));
                continue;
            }
            double[] nums = f.Take(7).Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            current!.Add(new Expected(nums[0], nums[1..]));
        }
        return blocks;
    }

    private static IEnumerable<(string L1, string L2)> ReadVerificationTles()
    {
        string[] lines = File.ReadAllLines(DataPath("SGP4-VER.TLE"));
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith('1') && i + 1 < lines.Length)
            {
                yield return (lines[i], lines[i + 1]);
                i++;
            }
        }
    }

    [Fact]
    public void Sgp4_MatchesVallado_tcppver()
    {
        var expectedBlocks = ReadTcppver();
        var errors = new List<int>();
        int compared = 0;
        double maxDiff = 0;
        int satellites = 0;
        int blockIndex = 0;

        foreach (var (l1, l2) in ReadVerificationTles())
        {
            satellites++;
            var tle = Tle.Parse(l1, l2);
            var sat = new Sgp4(tle);
            string satnum = int.Parse(tle.SatNum, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
            var (blockSat, expected) = expectedBlocks[blockIndex++];
            Assert.Equal(blockSat, satnum);

            // Stessa sequenza di istanti del test di riferimento
            var produced = new List<(double T, Vec3 R, Vec3 V)>();
            var e0 = sat.Propagate(0.0, out Vec3 r0, out Vec3 v0);
            if (e0 != Sgp4Error.None && e0 != Sgp4Error.Decayed)
            {
                // tcppver.out ripete qui la riga precedente: nessun dato proprio da confrontare
                errors.Add((int)e0);
                Assert.Single(expected);
                continue;
            }
            produced.Add((0.0, r0, v0));

            string[] times = l2[69..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double tstart = double.Parse(times[0], CultureInfo.InvariantCulture);
            double tend = double.Parse(times[1], CultureInfo.InvariantCulture);
            double tstep = double.Parse(times[2], CultureInfo.InvariantCulture);

            bool stopped = false;
            double tsince = tstart;
            while (tsince <= tend)
            {
                if (tsince == tstart && tstart == 0.0)
                {
                    tsince += tstep;
                    continue;
                }
                var e = sat.Propagate(tsince, out Vec3 r, out Vec3 v);
                if (e != Sgp4Error.None)
                {
                    errors.Add((int)e);
                    stopped = true;
                    break;
                }
                produced.Add((tsince, r, v));
                tsince += tstep;
            }
            if (!stopped && tsince - tend < tstep - 1e-6)
            {
                var e = sat.Propagate(tend, out Vec3 r, out Vec3 v);
                if (e != Sgp4Error.None) errors.Add((int)e);
                else produced.Add((tend, r, v));
            }

            Assert.True(expected.Count == produced.Count,
                $"sat {satnum}: righe attese {expected.Count}, prodotte {produced.Count}, " +
                $"errore {sat.Error}, ultimo t {(produced.Count > 0 ? produced[^1].T : double.NaN)}");
            for (int i = 0; i < produced.Count; i++)
            {
                var (t, r, v) = produced[i];
                var x = expected[i];
                Assert.Equal(x.Tsince, t, 6);
                double[] got = [r.X, r.Y, r.Z, v.X, v.Y, v.Z];
                for (int k = 0; k < 6; k++)
                {
                    double d = Math.Abs(got[k] - x.Rv[k]);
                    maxDiff = Math.Max(maxDiff, d);
                    Assert.True(d < Tolerance,
                        $"sat {satnum} t={t} componente {k}: atteso {x.Rv[k]}, ottenuto {got[k]} (diff {d:E2})");
                }
                compared++;
            }
        }

        output.WriteLine($"Satelliti: {satellites}, righe confrontate: {compared}, scarto massimo: {maxDiff:E3}");
        Assert.Equal(33, satellites);
        Assert.Equal(new[] { 1, 1, 6, 6, 4, 3, 6 }, errors);
    }

    [Fact]
    public void PropagateByDate_EqualsPropagateByMinutes()
    {
        // ISS di esempio
        var tle = Tle.Parse(
            "1 25544U 98067A   26350.50000000  .00016717  00000-0  30123-3 0  9993",
            "2 25544  51.6400 120.0000 0005000  90.0000 270.0000 15.50000000400005");
        var sat = new Sgp4(tle);
        DateTime when = tle.EpochUtc.AddMinutes(123.5);
        sat.Propagate(123.5, out Vec3 r1, out Vec3 v1);
        sat.Propagate(when, out Vec3 r2, out Vec3 v2);
        Assert.True((r1 - r2).Length < 1e-3); // < 1 m (risoluzione dei tick di DateTime)
        Assert.True((v1 - v2).Length < 1e-6);
    }

    [Theory]
    [InlineData("1 00005U 58002B   00179.78495062  .00000023  00000-0  28098-4 0  4753", true)]
    [InlineData("1 00005U 58002B   00179.78495062  .00000023  00000-0  28098-4 0  4754", false)]
    public void Checksum(string line, bool ok) => Assert.Equal(ok, Tle.ChecksumOk(line));

    [Fact]
    public void Parse_Vanguard()
    {
        var tle = Tle.Parse(
            "1 00005U 58002B   00179.78495062  .00000023  00000-0  28098-4 0  4753",
            "2 00005  34.2682 348.7242 1859667 331.7664  19.3264 10.82419157413667", "VANGUARD 1");
        Assert.Equal("00005", tle.SatNum);
        Assert.Equal(2000, tle.EpochYear);
        Assert.Equal(0.1859667, tle.Eccentricity, 10);
        Assert.Equal(34.2682 * Math.PI / 180, tle.Inclination, 12);
        Assert.Equal(new DateTime(2000, 6, 27, 18, 50, 19, 733, DateTimeKind.Utc), tle.EpochUtc, TimeSpan.FromMilliseconds(1));
    }
}
