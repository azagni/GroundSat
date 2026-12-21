// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using GroundSat.Core.Orbit;

namespace GroundSat.Core.Tracking;

/// <summary>
/// Satellite di prova «APRS 144.800»: un geostazionario fittizio costruito all'avvio sopra la longitudine
/// della stazione, quindi sempre in vista (circa 38° di elevazione da 45° N) e senza Doppler apprezzabile.
/// Il suo unico trasmettitore è la frequenza APRS terrestre della Regione 1 (144,800 MHz FM, AX.25 AFSK
/// 1200): selezionandolo, radio, SDR e decoder si mettono sul traffico APRS locale, un banco di prova
/// reale per i decoder AX.25 senza aspettare un passaggio.
/// </summary>
public static class TestSatellite
{
    /// <summary>Numero «Alpha-5» Z0144 = 330144: fuori dal catalogo reale.</summary>
    public const string SatNum = "Z0144";
    public const int NoradId = 330144;
    public const string Name = "APRS 144.800 (prova)";
    public const double AprsHz = 144_800_000;

    /// <summary>TLE di un geostazionario (i = 0, e = 0) con epoca <paramref name="utc"/> sopra <paramref name="lonDeg"/>.</summary>
    public static Tle Geostationary(double lonDeg, DateTime utc, string satnum = SatNum, string name = Name)
    {
        var ic = CultureInfo.InvariantCulture;
        utc = utc.ToUniversalTime();
        double doy = utc.DayOfYear + utc.TimeOfDay.TotalDays;
        string epoch = (utc.Year % 100).ToString("00", ic) + doy.ToString("000.00000000", ic);
        // l'epoca come la leggerà SGP4 (8 decimali del giorno), per calcolare lo stesso tempo siderale
        var ep = new DateTime(utc.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                 .AddDays(double.Parse(epoch.AsSpan(2), ic) - 1);
        var (jd, fr) = JulianDate.FromDateTime(ep);
        double gmstDeg = JulianDate.Gmst(jd + fr) * 180 / Math.PI;
        // longitudine del sottosatellite = (Ω + ω + M) − GMST: con Ω = ω = 0 basta l'anomalia media
        double m = ((lonDeg + gmstDeg) % 360 + 360) % 360;
        string l1 = $"1 {satnum}U 26001A   {epoch}  .00000000  00000-0  00000-0 0  999";
        string l2 = $"2 {satnum}   0.0000   0.0000 0000000   0.0000 {m.ToString("000.0000", ic).PadLeft(8)} {1.00273791.ToString("00.00000000", ic)}    1";
        return Tle.Parse(l1 + Checksum(l1), l2 + Checksum(l2), name);
    }

    /// <summary>Il trasmettitore del satellite di prova (modo APRS: decoder AX.25 AFSK 1200).</summary>
    public static Transmitter AprsTransmitter() => new()
    {
        Uuid = "groundsat-test-aprs-144800",
        Description = "APRS 144,800 FM (traffico terrestre, prova dei decoder)",
        Type = "Transmitter",
        DownlinkLow = AprsHz,
        Mode = "APRS",
        Baud = 1200,
        NoradId = NoradId,
        Alive = true,
        Status = "active",
    };

    private static char Checksum(string line)
    {
        int sum = 0;
        foreach (char c in line.AsSpan(0, Math.Min(68, line.Length)))
        {
            if (c is >= '0' and <= '9') sum += c - '0';
            else if (c == '-') sum++;
        }
        return (char)('0' + sum % 10);
    }
}
