// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Orbit;

/// <summary>Modello gravitazionale usato da SGP4. I TLE sono generati con WGS-72.</summary>
public enum GravityModel
{
    Wgs72Old,
    Wgs72,
    Wgs84,
}

/// <summary>Costanti gravitazionali per SGP4 (Vallado, getgravconst).</summary>
public readonly record struct GravityConstants(
    double TuMin,
    double Mu,
    double RadiusEarthKm,
    double Xke,
    double J2,
    double J3,
    double J4,
    double J3OverJ2)
{
    public static GravityConstants For(GravityModel model)
    {
        switch (model)
        {
            case GravityModel.Wgs72Old:
            {
                const double mu = 398600.79964;
                const double re = 6378.135;
                const double xke = 0.0743669161;
                const double j2 = 0.001082616, j3 = -0.00000253881, j4 = -0.00000165597;
                return new GravityConstants(1.0 / xke, mu, re, xke, j2, j3, j4, j3 / j2);
            }
            case GravityModel.Wgs72:
            {
                const double mu = 398600.8;
                const double re = 6378.135;
                double xke = 60.0 / Math.Sqrt(re * re * re / mu);
                const double j2 = 0.001082616, j3 = -0.00000253881, j4 = -0.00000165597;
                return new GravityConstants(1.0 / xke, mu, re, xke, j2, j3, j4, j3 / j2);
            }
            case GravityModel.Wgs84:
            {
                const double mu = 398600.5;
                const double re = 6378.137;
                double xke = 60.0 / Math.Sqrt(re * re * re / mu);
                const double j2 = 0.00108262998905, j3 = -0.00000253215306, j4 = -0.00000161098761;
                return new GravityConstants(1.0 / xke, mu, re, xke, j2, j3, j4, j3 / j2);
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(model));
        }
    }
}
