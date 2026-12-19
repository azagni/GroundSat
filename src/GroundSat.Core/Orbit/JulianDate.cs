// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Orbit;

/// <summary>Conversioni di data giuliana e tempo siderale (convenzioni Vallado).</summary>
public static class JulianDate
{
    private const double TwoPi = 2.0 * Math.PI;
    private const double Deg2Rad = Math.PI / 180.0;

    /// <summary>
    /// Data giuliana divisa in parte "intera" (che termina in ,5) e frazione di giorno,
    /// per non perdere precisione (jday di Vallado).
    /// </summary>
    public static (double Jd, double Fraction) FromCalendar(int year, int mon, int day,
        int hr, int minute, double sec)
    {
        double jd = 367.0 * year
                    - Math.Floor(7 * (year + Math.Floor((mon + 9) / 12.0)) * 0.25)
                    + Math.Floor(275 * mon / 9.0)
                    + day + 1721013.5;
        double fr = (sec + minute * 60.0 + hr * 3600.0) / 86400.0;
        if (Math.Abs(fr) > 1.0)
        {
            double dtt = Math.Floor(fr);
            jd += dtt;
            fr -= dtt;
        }
        return (jd, fr);
    }

    /// <summary>Data giuliana di un istante UTC (DateTime con Kind Utc o Unspecified).</summary>
    public static (double Jd, double Fraction) FromDateTime(DateTime utc)
    {
        if (utc.Kind == DateTimeKind.Local) utc = utc.ToUniversalTime();
        double sec = utc.Second + (utc.Ticks % TimeSpan.TicksPerSecond) / (double)TimeSpan.TicksPerSecond;
        return FromCalendar(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, sec);
    }

    /// <summary>Tempo siderale medio di Greenwich (IAU-82), rad, da data giuliana UT1.</summary>
    public static double Gmst(double jdut1)
    {
        double tut1 = (jdut1 - 2451545.0) / 36525.0;
        double temp = -6.2e-6 * tut1 * tut1 * tut1 + 0.093104 * tut1 * tut1 +
                      (876600.0 * 3600 + 8640184.812866) * tut1 + 67310.54841; // s
        temp = (temp * Deg2Rad / 240.0) % TwoPi; // 360/86400 = 1/240
        if (temp < 0.0) temp += TwoPi;
        return temp;
    }
}
