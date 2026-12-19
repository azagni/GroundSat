// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Port C# del propagatore SGP4/SDP4 di David Vallado ("Revisiting Spacetrack Report #3",
// Vallado, Crawford, Hujsak, Kelso, AIAA 2006-6753), versione sgp4unit.cpp di riferimento,
// seguendo anche il port Python di Brandon Rhodes (python-sgp4, licenza MIT).
// Nomi delle variabili e struttura mantenuti identici all'originale per tracciabilità;
// fmod() del C corrisponde all'operatore % di C# (troncamento verso zero).
// Verificato con i casi ufficiali SGP4-VER.TLE / tcppver.out (vedi GroundSat.Core.Tests).

namespace GroundSat.Core.Orbit;

/// <summary>Modo operativo: 'a' compatibile AFSPC, 'i' migliorato (default, come python-sgp4).</summary>
public enum Sgp4OpsMode
{
    Afspc,
    Improved,
}

/// <summary>Codici d'errore di SGP4 (stessa numerazione di Vallado).</summary>
public enum Sgp4Error
{
    None = 0,
    MeanEccentricityOutOfRange = 1,
    MeanMotionNegative = 2,
    PerturbedEccentricityOutOfRange = 3,
    SemiLatusRectumNegative = 4,
    Decayed = 6,
}

/// <summary>
/// Propagatore SGP4/SDP4. Fornisce posizione (km) e velocità (km/s) nel sistema TEME.
/// Un'istanza non è thread-safe (SDP4 mantiene lo stato dell'integratore di risonanza).
/// </summary>
public sealed class Sgp4
{
    private const double Pi = Math.PI;
    private const double TwoPi = 2.0 * Math.PI;
    private const double Deg2Rad = Math.PI / 180.0;
    private const double X2o3 = 2.0 / 3.0;

    public Tle Tle { get; }
    public GravityConstants Constants { get; }
    public Sgp4OpsMode OpsMode { get; }
    public Sgp4Error Error { get; private set; }

    /// <summary>True se si usa il ramo deep space (periodo ≥ 225 min).</summary>
    public bool IsDeepSpace => method == 'd';

    /// <summary>Tempo siderale di Greenwich all'epoca, rad.</summary>
    public double Gsto => gsto;

    /// <summary>Moto medio "unKozai" (Brouwer), rad/min.</summary>
    public double NoUnkozai => no_unkozai;

    // ---- elementi (copie modificabili: SDP4 li perturba all'inizializzazione) ----
    private readonly double bstar, ndot, nddot;
    private double ecco, argpo, inclo, mo, no_kozai, nodeo;
    private double no_unkozai;

    // ---- costanti ----
    private readonly double tumin, mu, radiusearthkm, xke, j2, j3, j4, j3oj2;
    private readonly char operationmode;

    // ---- stato di sgp4init (stessi nomi di elsetrec) ----
    private int isimp;
    private char method;
    private char init;
    private double aycof, con41, cc1, cc4, cc5, d2, d3, d4, delmo, eta, argpdot, omgcof,
        sinmao, t, t2cof, t3cof, t4cof, t5cof, x1mth2, x7thm1, mdot, nodedot, xlcof, xmcof, nodecf;

    private int irez;
    private double d2201, d2211, d3210, d3222, d4410, d4422, d5220, d5232, d5421, d5433,
        dedt, del1, del2, del3, didt, dmdt, dnodt, domdt, e3, ee2, peo, pgho, pho, pinco, plo,
        se2, se3, sgh2, sgh3, sgh4, sh2, sh3, si2, si3, sl2, sl3, sl4, gsto, xfact, xgh2, xgh3,
        xgh4, xh2, xh3, xi2, xi3, xl2, xl3, xl4, xlamo, zmol, zmos, atime, xli, xni;

    /// <summary>Elementi osculanti medi dell'ultima propagazione (diagnostica).</summary>
    public double Am { get; private set; }
    public double Em { get; private set; }
    public double Im { get; private set; }
    public double OmLarge { get; private set; }
    public double OmSmall { get; private set; }
    public double Mm { get; private set; }
    public double Nm { get; private set; }

    public Sgp4(Tle tle, GravityModel gravity = GravityModel.Wgs72, Sgp4OpsMode opsMode = Sgp4OpsMode.Improved)
    {
        Tle = tle;
        Constants = GravityConstants.For(gravity);
        OpsMode = opsMode;
        operationmode = opsMode == Sgp4OpsMode.Afspc ? 'a' : 'i';

        (tumin, mu, radiusearthkm, xke, j2, j3, j4, j3oj2) = (
            Constants.TuMin, Constants.Mu, Constants.RadiusEarthKm, Constants.Xke,
            Constants.J2, Constants.J3, Constants.J4, Constants.J3OverJ2);

        bstar = tle.BStar;
        ndot = tle.NDot;
        nddot = tle.NDDot;
        ecco = tle.Eccentricity;
        argpo = tle.ArgPerigee;
        inclo = tle.Inclination;
        mo = tle.MeanAnomaly;
        no_kozai = tle.MeanMotion;
        nodeo = tle.Raan;

        Sgp4Init(tle.Sgp4Epoch);
    }

    /// <summary>Propaga a <paramref name="tsince"/> minuti dall'epoca del TLE.</summary>
    public Sgp4Error Propagate(double tsince, out Vec3 r, out Vec3 v)
    {
        // Sgp4Core usa campi dell'oggetto come appoggio (t, aycof, xlcof, integratore delle
        // risonanze): due thread sullo stesso satellite si corromperebbero i risultati
        lock (_sync) return Sgp4Core(tsince, out r, out v);
    }

    private readonly object _sync = new();

    /// <summary>Propaga a un istante UTC.</summary>
    public Sgp4Error Propagate(DateTime utc, out Vec3 r, out Vec3 v)
    {
        (double jd, double fr) = JulianDate.FromDateTime(utc);
        double tsince = ((jd - Tle.JdEpoch) + (fr - Tle.JdEpochFraction)) * 1440.0;
        return Propagate(tsince, out r, out v);
    }

    // =====================================================================================
    //  dpper: periodici lunisolari di lungo periodo (deep space)
    // =====================================================================================
    private void Dpper(char initFlag, ref double ep, ref double inclp, ref double nodep,
        ref double argpp, ref double mp, char opsmode)
    {
        const double zns = 1.19459e-5;
        const double zes = 0.01675;
        const double znl = 1.5835218e-4;
        const double zel = 0.05490;

        double zm = zmos + zns * t;
        if (initFlag == 'y') zm = zmos;
        double zf = zm + 2.0 * zes * Math.Sin(zm);
        double sinzf = Math.Sin(zf);
        double f2 = 0.5 * sinzf * sinzf - 0.25;
        double f3 = -0.5 * sinzf * Math.Cos(zf);
        double ses = se2 * f2 + se3 * f3;
        double sis = si2 * f2 + si3 * f3;
        double sls = sl2 * f2 + sl3 * f3 + sl4 * sinzf;
        double sghs = sgh2 * f2 + sgh3 * f3 + sgh4 * sinzf;
        double shs = sh2 * f2 + sh3 * f3;

        zm = zmol + znl * t;
        if (initFlag == 'y') zm = zmol;
        zf = zm + 2.0 * zel * Math.Sin(zm);
        sinzf = Math.Sin(zf);
        f2 = 0.5 * sinzf * sinzf - 0.25;
        f3 = -0.5 * sinzf * Math.Cos(zf);
        double sel = ee2 * f2 + e3 * f3;
        double sil = xi2 * f2 + xi3 * f3;
        double sll = xl2 * f2 + xl3 * f3 + xl4 * sinzf;
        double sghl = xgh2 * f2 + xgh3 * f3 + xgh4 * sinzf;
        double shll = xh2 * f2 + xh3 * f3;

        double pe = ses + sel;
        double pinc = sis + sil;
        double pl = sls + sll;
        double pgh = sghs + sghl;
        double ph = shs + shll;

        if (initFlag == 'n')
        {
            pe -= peo;
            pinc -= pinco;
            pl -= plo;
            pgh -= pgho;
            ph -= pho;
            inclp += pinc;
            ep += pe;
            double sinip = Math.Sin(inclp);
            double cosip = Math.Cos(inclp);

            // sgp4fix: scelta di Lyddane con inclinazione perturbata (versione GSFC)
            if (inclp >= 0.2)
            {
                ph /= sinip;
                pgh -= cosip * ph;
                argpp += pgh;
                nodep += ph;
                mp += pl;
            }
            else
            {
                // periodici con modifica di Lyddane
                double sinop = Math.Sin(nodep);
                double cosop = Math.Cos(nodep);
                double alfdp = sinip * sinop;
                double betdp = sinip * cosop;
                double dalf = ph * cosop + pinc * cosip * sinop;
                double dbet = -ph * sinop + pinc * cosip * cosop;
                alfdp += dalf;
                betdp += dbet;
                nodep %= TwoPi;
                if (nodep < 0.0 && opsmode == 'a') nodep += TwoPi;
                double xls = mp + argpp + cosip * nodep;
                double dls = pl + pgh - pinc * nodep * sinip;
                xls += dls;
                double xnoh = nodep;
                nodep = Math.Atan2(alfdp, betdp);
                if (nodep < 0.0 && opsmode == 'a') nodep += TwoPi;
                if (Math.Abs(xnoh - nodep) > Pi)
                {
                    if (nodep < xnoh) nodep += TwoPi;
                    else nodep -= TwoPi;
                }
                mp += pl;
                argpp = xls - mp - cosip * nodep;
            }
        }
    }

    // =====================================================================================
    //  dscom: termini comuni deep space (lunisolari)
    // =====================================================================================
    private ref struct DsCom
    {
        public double snodm, cnodm, sinim, cosim, sinomm, cosomm, day, em, emsq, gam, rtemsq,
            s1, s2, s3, s4, s5, s6, s7, ss1, ss2, ss3, ss4, ss5, ss6, ss7,
            sz1, sz2, sz3, sz11, sz12, sz13, sz21, sz22, sz23, sz31, sz32, sz33,
            nm, z1, z2, z3, z11, z12, z13, z21, z22, z23, z31, z32, z33;
    }

    private void Dscom(double epoch, double ep, double argpp, double tc, double inclp,
        double nodep, double np, ref DsCom c)
    {
        const double zes = 0.01675;
        const double zel = 0.05490;
        const double c1ss = 2.9864797e-6;
        const double c1l = 4.7968065e-7;
        const double zsinis = 0.39785416;
        const double zcosis = 0.91744867;
        const double zcosgs = 0.1945905;
        const double zsings = -0.98088458;

        c.nm = np;
        c.em = ep;
        c.snodm = Math.Sin(nodep);
        c.cnodm = Math.Cos(nodep);
        c.sinomm = Math.Sin(argpp);
        c.cosomm = Math.Cos(argpp);
        c.sinim = Math.Sin(inclp);
        c.cosim = Math.Cos(inclp);
        c.emsq = c.em * c.em;
        double betasq = 1.0 - c.emsq;
        c.rtemsq = Math.Sqrt(betasq);

        // inizializzazione termini lunisolari
        peo = 0.0;
        pinco = 0.0;
        plo = 0.0;
        pgho = 0.0;
        pho = 0.0;
        c.day = epoch + 18261.5 + tc / 1440.0;
        double xnodce = (4.5236020 - 9.2422029e-4 * c.day) % TwoPi;
        double stem = Math.Sin(xnodce);
        double ctem = Math.Cos(xnodce);
        double zcosil = 0.91375164 - 0.03568096 * ctem;
        double zsinil = Math.Sqrt(1.0 - zcosil * zcosil);
        double zsinhl = 0.089683511 * stem / zsinil;
        double zcoshl = Math.Sqrt(1.0 - zsinhl * zsinhl);
        c.gam = 5.8351514 + 0.0019443680 * c.day;
        double zx = 0.39785416 * stem / zsinil;
        double zy = zcoshl * ctem + 0.91744867 * zsinhl * stem;
        zx = Math.Atan2(zx, zy);
        zx = c.gam + zx - xnodce;
        double zcosgl = Math.Cos(zx);
        double zsingl = Math.Sin(zx);

        // termini solari
        double zcosg = zcosgs;
        double zsing = zsings;
        double zcosi = zcosis;
        double zsini = zsinis;
        double zcosh = c.cnodm;
        double zsinh = c.snodm;
        double cc = c1ss;
        double xnoi = 1.0 / c.nm;

        for (int lsflg = 1; lsflg <= 2; lsflg++)
        {
            double a1 = zcosg * zcosh + zsing * zcosi * zsinh;
            double a3 = -zsing * zcosh + zcosg * zcosi * zsinh;
            double a7 = -zcosg * zsinh + zsing * zcosi * zcosh;
            double a8 = zsing * zsini;
            double a9 = zsing * zsinh + zcosg * zcosi * zcosh;
            double a10 = zcosg * zsini;
            double a2 = c.cosim * a7 + c.sinim * a8;
            double a4 = c.cosim * a9 + c.sinim * a10;
            double a5 = -c.sinim * a7 + c.cosim * a8;
            double a6 = -c.sinim * a9 + c.cosim * a10;

            double x1 = a1 * c.cosomm + a2 * c.sinomm;
            double x2 = a3 * c.cosomm + a4 * c.sinomm;
            double x3 = -a1 * c.sinomm + a2 * c.cosomm;
            double x4 = -a3 * c.sinomm + a4 * c.cosomm;
            double x5 = a5 * c.sinomm;
            double x6 = a6 * c.sinomm;
            double x7 = a5 * c.cosomm;
            double x8 = a6 * c.cosomm;

            c.z31 = 12.0 * x1 * x1 - 3.0 * x3 * x3;
            c.z32 = 24.0 * x1 * x2 - 6.0 * x3 * x4;
            c.z33 = 12.0 * x2 * x2 - 3.0 * x4 * x4;
            c.z1 = 3.0 * (a1 * a1 + a2 * a2) + c.z31 * c.emsq;
            c.z2 = 6.0 * (a1 * a3 + a2 * a4) + c.z32 * c.emsq;
            c.z3 = 3.0 * (a3 * a3 + a4 * a4) + c.z33 * c.emsq;
            c.z11 = -6.0 * a1 * a5 + c.emsq * (-24.0 * x1 * x7 - 6.0 * x3 * x5);
            c.z12 = -6.0 * (a1 * a6 + a3 * a5) + c.emsq *
                    (-24.0 * (x2 * x7 + x1 * x8) - 6.0 * (x3 * x6 + x4 * x5));
            c.z13 = -6.0 * a3 * a6 + c.emsq * (-24.0 * x2 * x8 - 6.0 * x4 * x6);
            c.z21 = 6.0 * a2 * a5 + c.emsq * (24.0 * x1 * x5 - 6.0 * x3 * x7);
            c.z22 = 6.0 * (a4 * a5 + a2 * a6) + c.emsq *
                    (24.0 * (x2 * x5 + x1 * x6) - 6.0 * (x4 * x7 + x3 * x8));
            c.z23 = 6.0 * a4 * a6 + c.emsq * (24.0 * x2 * x6 - 6.0 * x4 * x8);
            c.z1 = c.z1 + c.z1 + betasq * c.z31;
            c.z2 = c.z2 + c.z2 + betasq * c.z32;
            c.z3 = c.z3 + c.z3 + betasq * c.z33;
            c.s3 = cc * xnoi;
            c.s2 = -0.5 * c.s3 / c.rtemsq;
            c.s4 = c.s3 * c.rtemsq;
            c.s1 = -15.0 * c.em * c.s4;
            c.s5 = x1 * x3 + x2 * x4;
            c.s6 = x2 * x3 + x1 * x4;
            c.s7 = x2 * x4 - x1 * x3;

            // termini lunari
            if (lsflg == 1)
            {
                c.ss1 = c.s1;
                c.ss2 = c.s2;
                c.ss3 = c.s3;
                c.ss4 = c.s4;
                c.ss5 = c.s5;
                c.ss6 = c.s6;
                c.ss7 = c.s7;
                c.sz1 = c.z1;
                c.sz2 = c.z2;
                c.sz3 = c.z3;
                c.sz11 = c.z11;
                c.sz12 = c.z12;
                c.sz13 = c.z13;
                c.sz21 = c.z21;
                c.sz22 = c.z22;
                c.sz23 = c.z23;
                c.sz31 = c.z31;
                c.sz32 = c.z32;
                c.sz33 = c.z33;
                zcosg = zcosgl;
                zsing = zsingl;
                zcosi = zcosil;
                zsini = zsinil;
                zcosh = zcoshl * c.cnodm + zsinhl * c.snodm;
                zsinh = c.snodm * zcoshl - c.cnodm * zsinhl;
                cc = c1l;
            }
        }

        zmol = (4.7199672 + 0.22997150 * c.day - c.gam) % TwoPi;
        zmos = (6.2565837 + 0.017201977 * c.day) % TwoPi;

        // termini solari
        se2 = 2.0 * c.ss1 * c.ss6;
        se3 = 2.0 * c.ss1 * c.ss7;
        si2 = 2.0 * c.ss2 * c.sz12;
        si3 = 2.0 * c.ss2 * (c.sz13 - c.sz11);
        sl2 = -2.0 * c.ss3 * c.sz2;
        sl3 = -2.0 * c.ss3 * (c.sz3 - c.sz1);
        sl4 = -2.0 * c.ss3 * (-21.0 - 9.0 * c.emsq) * zes;
        sgh2 = 2.0 * c.ss4 * c.sz32;
        sgh3 = 2.0 * c.ss4 * (c.sz33 - c.sz31);
        sgh4 = -18.0 * c.ss4 * zes;
        sh2 = -2.0 * c.ss2 * c.sz22;
        sh3 = -2.0 * c.ss2 * (c.sz23 - c.sz21);

        // termini lunari
        ee2 = 2.0 * c.s1 * c.s6;
        e3 = 2.0 * c.s1 * c.s7;
        xi2 = 2.0 * c.s2 * c.z12;
        xi3 = 2.0 * c.s2 * (c.z13 - c.z11);
        xl2 = -2.0 * c.s3 * c.z2;
        xl3 = -2.0 * c.s3 * (c.z3 - c.z1);
        xl4 = -2.0 * c.s3 * (-21.0 - 9.0 * c.emsq) * zel;
        xgh2 = 2.0 * c.s4 * c.z32;
        xgh3 = 2.0 * c.s4 * (c.z33 - c.z31);
        xgh4 = -18.0 * c.s4 * zel;
        xh2 = -2.0 * c.s2 * c.z22;
        xh3 = -2.0 * c.s2 * (c.z23 - c.z21);
    }

    // =====================================================================================
    //  dsinit: inizializzazione deep space e risonanze (12 h e 24 h)
    // =====================================================================================
    private void Dsinit(ref DsCom c, double tc, double xpidot, double eccsq,
        ref double em, ref double argpm, ref double inclm, ref double mm, ref double nm,
        ref double nodem, out double dndt)
    {
        const double q22 = 1.7891679e-6;
        const double q31 = 2.1460748e-6;
        const double q33 = 2.2123015e-7;
        const double root22 = 1.7891679e-6;
        const double root44 = 7.3636953e-9;
        const double root54 = 2.1765803e-9;
        const double rptim = 4.37526908801129966e-3; // 7.29211514668855e-5 rad/s
        const double root32 = 3.7393792e-7;
        const double root52 = 1.1428639e-7;
        const double znl = 1.5835218e-4;
        const double zns = 1.19459e-5;

        double cosim = c.cosim, sinim = c.sinim, emsq = c.emsq;

        // risonanza?
        irez = 0;
        if (nm < 0.0052359877 && nm > 0.0034906585) irez = 1;
        if (nm >= 8.26e-3 && nm <= 9.24e-3 && em >= 0.5) irez = 2;

        // termini solari
        double ses = c.ss1 * zns * c.ss5;
        double sis = c.ss2 * zns * (c.sz11 + c.sz13);
        double sls = -zns * c.ss3 * (c.sz1 + c.sz3 - 14.0 - 6.0 * emsq);
        double sghs = c.ss4 * zns * (c.sz31 + c.sz33 - 6.0);
        double shs = -zns * c.ss2 * (c.sz21 + c.sz23);
        // sgp4fix per inclinazione 180°
        if (inclm < 5.2359877e-2 || inclm > Pi - 5.2359877e-2) shs = 0.0;
        if (sinim != 0.0) shs /= sinim;
        double sgs = sghs - cosim * shs;

        // termini lunari
        dedt = ses + c.s1 * znl * c.s5;
        didt = sis + c.s2 * znl * (c.z11 + c.z13);
        dmdt = sls - znl * c.s3 * (c.z1 + c.z3 - 14.0 - 6.0 * emsq);
        double sghl = c.s4 * znl * (c.z31 + c.z33 - 6.0);
        double shll = -znl * c.s2 * (c.z21 + c.z23);
        if (inclm < 5.2359877e-2 || inclm > Pi - 5.2359877e-2) shll = 0.0;
        domdt = sgs + sghl;
        dnodt = shs;
        if (sinim != 0.0)
        {
            domdt -= cosim / sinim * shll;
            dnodt += shll / sinim;
        }

        // risonanze: integrazione numerica Euler-Maclaurin
        dndt = 0.0;
        double theta = (gsto + tc * rptim) % TwoPi;
        em += dedt * t;
        inclm += didt * t;
        argpm += domdt * t;
        nodem += dnodt * t;
        mm += dmdt * t;

        if (irez != 0)
        {
            double aonv = Math.Pow(nm / xke, X2o3);

            // risonanza geopotenziale per orbite di 12 ore
            if (irez == 2)
            {
                double cosisq = cosim * cosim;
                double emo = em;
                em = ecco;
                double emsqo = emsq;
                emsq = eccsq;
                double eoc = em * emsq;
                double g201 = -0.306 - (em - 0.64) * 0.440;
                double g211, g310, g322, g410, g422, g520, g521, g532, g533;
                if (em <= 0.65)
                {
                    g211 = 3.616 - 13.2470 * em + 16.2900 * emsq;
                    g310 = -19.302 + 117.3900 * em - 228.4190 * emsq + 156.5910 * eoc;
                    g322 = -18.9068 + 109.7927 * em - 214.6334 * emsq + 146.5816 * eoc;
                    g410 = -41.122 + 242.6940 * em - 471.0940 * emsq + 313.9530 * eoc;
                    g422 = -146.407 + 841.8800 * em - 1629.014 * emsq + 1083.4350 * eoc;
                    g520 = -532.114 + 3017.977 * em - 5740.032 * emsq + 3708.2760 * eoc;
                }
                else
                {
                    g211 = -72.099 + 331.819 * em - 508.738 * emsq + 266.724 * eoc;
                    g310 = -346.844 + 1582.851 * em - 2415.925 * emsq + 1246.113 * eoc;
                    g322 = -342.585 + 1554.908 * em - 2366.899 * emsq + 1215.972 * eoc;
                    g410 = -1052.797 + 4758.686 * em - 7193.992 * emsq + 3651.957 * eoc;
                    g422 = -3581.690 + 16178.110 * em - 24462.770 * emsq + 12422.520 * eoc;
                    if (em > 0.715)
                        g520 = -5149.66 + 29936.92 * em - 54087.36 * emsq + 31324.56 * eoc;
                    else
                        g520 = 1464.74 - 4664.75 * em + 3763.64 * emsq;
                }
                if (em < 0.7)
                {
                    g533 = -919.22770 + 4988.6100 * em - 9064.7700 * emsq + 5542.21 * eoc;
                    g521 = -822.71072 + 4568.6173 * em - 8491.4146 * emsq + 5337.524 * eoc;
                    g532 = -853.66600 + 4690.2500 * em - 8624.7700 * emsq + 5341.4 * eoc;
                }
                else
                {
                    g533 = -37995.780 + 161616.52 * em - 229838.20 * emsq + 109377.94 * eoc;
                    g521 = -51752.104 + 218913.95 * em - 309468.16 * emsq + 146349.42 * eoc;
                    g532 = -40023.880 + 170470.89 * em - 242699.48 * emsq + 115605.82 * eoc;
                }

                double sini2 = sinim * sinim;
                double f220 = 0.75 * (1.0 + 2.0 * cosim + cosisq);
                double f221 = 1.5 * sini2;
                double f321 = 1.875 * sinim * (1.0 - 2.0 * cosim - 3.0 * cosisq);
                double f322 = -1.875 * sinim * (1.0 + 2.0 * cosim - 3.0 * cosisq);
                double f441 = 35.0 * sini2 * f220;
                double f442 = 39.3750 * sini2 * sini2;
                double f522 = 9.84375 * sinim * (sini2 * (1.0 - 2.0 * cosim - 5.0 * cosisq) +
                              0.33333333 * (-2.0 + 4.0 * cosim + 6.0 * cosisq));
                double f523 = sinim * (4.92187512 * sini2 * (-2.0 - 4.0 * cosim +
                              10.0 * cosisq) + 6.56250012 * (1.0 + 2.0 * cosim - 3.0 * cosisq));
                double f542 = 29.53125 * sinim * (2.0 - 8.0 * cosim + cosisq *
                              (-12.0 + 8.0 * cosim + 10.0 * cosisq));
                double f543 = 29.53125 * sinim * (-2.0 - 8.0 * cosim + cosisq *
                              (12.0 + 8.0 * cosim - 10.0 * cosisq));
                double xno2 = nm * nm;
                double ainv2 = aonv * aonv;
                double temp1 = 3.0 * xno2 * ainv2;
                double temp = temp1 * root22;
                d2201 = temp * f220 * g201;
                d2211 = temp * f221 * g211;
                temp1 *= aonv;
                temp = temp1 * root32;
                d3210 = temp * f321 * g310;
                d3222 = temp * f322 * g322;
                temp1 *= aonv;
                temp = 2.0 * temp1 * root44;
                d4410 = temp * f441 * g410;
                d4422 = temp * f442 * g422;
                temp1 *= aonv;
                temp = temp1 * root52;
                d5220 = temp * f522 * g520;
                d5232 = temp * f523 * g532;
                temp = 2.0 * temp1 * root54;
                d5421 = temp * f542 * g521;
                d5433 = temp * f543 * g533;
                xlamo = (mo + nodeo + nodeo - theta - theta) % TwoPi;
                xfact = mdot + dmdt + 2.0 * (nodedot + dnodt - rptim) - no_unkozai;
                em = emo;
                emsq = emsqo;
            }

            // risonanza sincrona (24 ore)
            if (irez == 1)
            {
                double g200 = 1.0 + emsq * (-2.5 + 0.8125 * emsq);
                double g310 = 1.0 + 2.0 * emsq;
                double g300 = 1.0 + emsq * (-6.0 + 6.60937 * emsq);
                double f220 = 0.75 * (1.0 + cosim) * (1.0 + cosim);
                double f311 = 0.9375 * sinim * sinim * (1.0 + 3.0 * cosim) - 0.75 * (1.0 + cosim);
                double f330 = 1.0 + cosim;
                f330 = 1.875 * f330 * f330 * f330;
                del1 = 3.0 * nm * nm * aonv * aonv;
                del2 = 2.0 * del1 * f220 * g200 * q22;
                del3 = 3.0 * del1 * f330 * g300 * q33 * aonv;
                del1 = del1 * f311 * g310 * q31 * aonv;
                xlamo = (mo + nodeo + argpo - theta) % TwoPi;
                xfact = mdot + xpidot - rptim + dmdt + domdt + dnodt - no_unkozai;
            }

            // inizializzazione dell'integratore
            xli = xlamo;
            xni = no_unkozai;
            atime = 0.0;
            nm = no_unkozai + dndt;
        }

        c.emsq = emsq;
    }

    // =====================================================================================
    //  dspace: contributi deep space e integrazione delle risonanze
    // =====================================================================================
    private void Dspace(double tc, ref double em, ref double argpm, ref double inclm,
        ref double mm, ref double nodem, out double dndt, ref double nm)
    {
        const double fasx2 = 0.13130908;
        const double fasx4 = 2.8843198;
        const double fasx6 = 0.37448087;
        const double g22 = 5.7686396;
        const double g32 = 0.95240898;
        const double g44 = 1.8014998;
        const double g52 = 1.0508330;
        const double g54 = 4.4108898;
        const double rptim = 4.37526908801129966e-3;
        const double stepp = 720.0;
        const double stepn = -720.0;
        const double step2 = 259200.0;

        dndt = 0.0;
        double theta = (gsto + tc * rptim) % TwoPi;
        em += dedt * t;
        inclm += didt * t;
        argpm += domdt * t;
        nodem += dnodt * t;
        mm += dmdt * t;

        double ft = 0.0;
        if (irez != 0)
        {
            // sgp4fix: ripartenza dall'epoca quando serve (anche tempi negativi)
            if (atime == 0.0 || t * atime <= 0.0 || Math.Abs(t) < Math.Abs(atime))
            {
                atime = 0.0;
                xni = no_unkozai;
                xli = xlamo;
            }

            double delt = t > 0.0 ? stepp : stepn;
            double xndt = 0, xldot = 0, xnddt = 0;
            int iretn = 381;
            while (iretn == 381)
            {
                if (irez != 2)
                {
                    // termini per risonanza sincrona
                    xndt = del1 * Math.Sin(xli - fasx2) + del2 * Math.Sin(2.0 * (xli - fasx4)) +
                           del3 * Math.Sin(3.0 * (xli - fasx6));
                    xldot = xni + xfact;
                    xnddt = del1 * Math.Cos(xli - fasx2) +
                            2.0 * del2 * Math.Cos(2.0 * (xli - fasx4)) +
                            3.0 * del3 * Math.Cos(3.0 * (xli - fasx6));
                    xnddt *= xldot;
                }
                else
                {
                    // termini per risonanza di 12 ore
                    double xomi = argpo + argpdot * atime;
                    double x2omi = xomi + xomi;
                    double x2li = xli + xli;
                    xndt = d2201 * Math.Sin(x2omi + xli - g22) + d2211 * Math.Sin(xli - g22) +
                           d3210 * Math.Sin(xomi + xli - g32) + d3222 * Math.Sin(-xomi + xli - g32) +
                           d4410 * Math.Sin(x2omi + x2li - g44) + d4422 * Math.Sin(x2li - g44) +
                           d5220 * Math.Sin(xomi + xli - g52) + d5232 * Math.Sin(-xomi + xli - g52) +
                           d5421 * Math.Sin(xomi + x2li - g54) + d5433 * Math.Sin(-xomi + x2li - g54);
                    xldot = xni + xfact;
                    xnddt = d2201 * Math.Cos(x2omi + xli - g22) + d2211 * Math.Cos(xli - g22) +
                            d3210 * Math.Cos(xomi + xli - g32) + d3222 * Math.Cos(-xomi + xli - g32) +
                            d5220 * Math.Cos(xomi + xli - g52) + d5232 * Math.Cos(-xomi + xli - g52) +
                            2.0 * (d4410 * Math.Cos(x2omi + x2li - g44) +
                            d4422 * Math.Cos(x2li - g44) + d5421 * Math.Cos(xomi + x2li - g54) +
                            d5433 * Math.Cos(-xomi + x2li - g54));
                    xnddt *= xldot;
                }

                if (Math.Abs(t - atime) >= stepp)
                {
                    iretn = 381;
                }
                else
                {
                    ft = t - atime;
                    iretn = 0;
                }

                if (iretn == 381)
                {
                    xli = xli + xldot * delt + xndt * step2;
                    xni = xni + xndt * delt + xnddt * step2;
                    atime += delt;
                }
            }

            nm = xni + xndt * ft + xnddt * ft * ft * 0.5;
            double xl = xli + xldot * ft + xndt * ft * ft * 0.5;
            if (irez != 1)
            {
                mm = xl - 2.0 * nodem + 2.0 * theta;
                dndt = nm - no_unkozai;
            }
            else
            {
                mm = xl - nodem - argpm + theta;
                dndt = nm - no_unkozai;
            }
            nm = no_unkozai + dndt;
        }
    }

    // =====================================================================================
    //  initl + sgp4init
    // =====================================================================================
    private void Initl(double epoch, out double ainv, out double ao, out double con42,
        out double cosio, out double cosio2, out double eccsq, out double omeosq,
        out double posq, out double rp, out double rteosq, out double sinio)
    {
        eccsq = ecco * ecco;
        omeosq = 1.0 - eccsq;
        rteosq = Math.Sqrt(omeosq);
        cosio = Math.Cos(inclo);
        cosio2 = cosio * cosio;

        // recupero del moto medio originale (un-Kozai)
        double ak = Math.Pow(xke / no_kozai, X2o3);
        double d1 = 0.75 * j2 * (3.0 * cosio2 - 1.0) / (rteosq * omeosq);
        double del = d1 / (ak * ak);
        double adel = ak * (1.0 - del * del - del * (1.0 / 3.0 + 134.0 * del * del / 81.0));
        del = d1 / (adel * adel);
        no_unkozai = no_kozai / (1.0 + del);

        ao = Math.Pow(xke / no_unkozai, X2o3);
        sinio = Math.Sin(inclo);
        double po = ao * omeosq;
        con42 = 1.0 - 5.0 * cosio2;
        con41 = -con42 - cosio2 - cosio2;
        ainv = 1.0 / ao;
        posq = po * po;
        rp = ao * (1.0 - ecco);
        method = 'n';

        if (operationmode == 'a')
        {
            // metodo AFSPC per il tempo siderale all'epoca
            double ts70 = epoch - 7305.0;
            double ds70 = Math.Floor(ts70 + 1.0e-8);
            double tfrac = ts70 - ds70;
            const double c1 = 1.72027916940703639e-2;
            const double thgr70 = 1.7321343856509374;
            const double fk5r = 5.07551419432269442e-15;
            double c1p2p = c1 + TwoPi;
            gsto = (thgr70 + c1 * ds70 + c1p2p * tfrac + ts70 * ts70 * fk5r) % TwoPi;
            if (gsto < 0.0) gsto += TwoPi;
        }
        else
        {
            gsto = JulianDate.Gmst(epoch + 2433281.5);
        }
    }

    private void Sgp4Init(double epoch)
    {
        const double temp4 = 1.5e-12;

        // costanti di quota del modello di densità
        double ss = 78.0 / radiusearthkm + 1.0;
        double qzms2ttemp = (120.0 - 78.0) / radiusearthkm;
        double qzms2t = qzms2ttemp * qzms2ttemp * qzms2ttemp * qzms2ttemp;

        init = 'y';
        t = 0.0;
        method = 'n';
        Error = Sgp4Error.None;

        Initl(epoch, out _, out double ao, out double con42, out double cosio,
            out double cosio2, out double eccsq, out double omeosq, out double posq,
            out double rp, out double rteosq, out double sinio);

        if (omeosq >= 0.0 || no_unkozai >= 0.0)
        {
            isimp = 0;
            if (rp < 220.0 / radiusearthkm + 1.0) isimp = 1;
            double sfour = ss;
            double qzms24 = qzms2t;
            double perige = (rp - 1.0) * radiusearthkm;

            // per perigei sotto 156 km si modificano s e qoms2t
            if (perige < 156.0)
            {
                sfour = perige - 78.0;
                if (perige < 98.0) sfour = 20.0;
                double qzms24temp = (120.0 - sfour) / radiusearthkm;
                qzms24 = qzms24temp * qzms24temp * qzms24temp * qzms24temp;
                sfour = sfour / radiusearthkm + 1.0;
            }

            double pinvsq = 1.0 / posq;
            double tsi = 1.0 / (ao - sfour);
            eta = ao * ecco * tsi;
            double etasq = eta * eta;
            double eeta = ecco * eta;
            double psisq = Math.Abs(1.0 - etasq);
            double coef = qzms24 * Math.Pow(tsi, 4.0);
            double coef1 = coef / Math.Pow(psisq, 3.5);
            double cc2 = coef1 * no_unkozai * (ao * (1.0 + 1.5 * etasq + eeta *
                         (4.0 + etasq)) + 0.375 * j2 * tsi / psisq * con41 *
                         (8.0 + 3.0 * etasq * (8.0 + etasq)));
            cc1 = bstar * cc2;
            double cc3 = 0.0;
            if (ecco > 1.0e-4) cc3 = -2.0 * coef * tsi * j3oj2 * no_unkozai * sinio / ecco;
            x1mth2 = 1.0 - cosio2;
            cc4 = 2.0 * no_unkozai * coef1 * ao * omeosq *
                  (eta * (2.0 + 0.5 * etasq) + ecco *
                  (0.5 + 2.0 * etasq) - j2 * tsi / (ao * psisq) *
                  (-3.0 * con41 * (1.0 - 2.0 * eeta + etasq *
                  (1.5 - 0.5 * eeta)) + 0.75 * x1mth2 *
                  (2.0 * etasq - eeta * (1.0 + etasq)) * Math.Cos(2.0 * argpo)));
            cc5 = 2.0 * coef1 * ao * omeosq * (1.0 + 2.75 * (etasq + eeta) + eeta * etasq);
            double cosio4 = cosio2 * cosio2;
            double temp1 = 1.5 * j2 * pinvsq * no_unkozai;
            double temp2 = 0.5 * temp1 * j2 * pinvsq;
            double temp3 = -0.46875 * j4 * pinvsq * pinvsq * no_unkozai;
            mdot = no_unkozai + 0.5 * temp1 * rteosq * con41 + 0.0625 *
                   temp2 * rteosq * (13.0 - 78.0 * cosio2 + 137.0 * cosio4);
            argpdot = -0.5 * temp1 * con42 + 0.0625 * temp2 *
                      (7.0 - 114.0 * cosio2 + 395.0 * cosio4) +
                      temp3 * (3.0 - 36.0 * cosio2 + 49.0 * cosio4);
            double xhdot1 = -temp1 * cosio;
            nodedot = xhdot1 + (0.5 * temp2 * (4.0 - 19.0 * cosio2) +
                      2.0 * temp3 * (3.0 - 7.0 * cosio2)) * cosio;
            double xpidot = argpdot + nodedot;
            omgcof = bstar * cc3 * Math.Cos(argpo);
            xmcof = 0.0;
            if (ecco > 1.0e-4) xmcof = -X2o3 * coef * bstar / eeta;
            nodecf = 3.5 * omeosq * xhdot1 * cc1;
            t2cof = 1.5 * cc1;
            // sgp4fix divisione per zero con inclinazione 180°
            if (Math.Abs(cosio + 1.0) > 1.5e-12)
                xlcof = -0.25 * j3oj2 * sinio * (3.0 + 5.0 * cosio) / (1.0 + cosio);
            else
                xlcof = -0.25 * j3oj2 * sinio * (3.0 + 5.0 * cosio) / temp4;
            aycof = -0.5 * j3oj2 * sinio;
            double delmotemp = 1.0 + eta * Math.Cos(mo);
            delmo = delmotemp * delmotemp * delmotemp;
            sinmao = Math.Sin(mo);
            x7thm1 = 7.0 * cosio2 - 1.0;

            // inizializzazione deep space
            if (2 * Pi / no_unkozai >= 225.0)
            {
                method = 'd';
                isimp = 1;
                double tc = 0.0;
                double inclm = inclo;

                var c = new DsCom();
                Dscom(epoch, ecco, argpo, tc, inclo, nodeo, no_unkozai, ref c);

                double ep = ecco, ip = inclo, np = nodeo, ap = argpo, mp = mo;
                Dpper(init, ref ep, ref ip, ref np, ref ap, ref mp, operationmode);
                ecco = ep;
                inclo = ip;
                nodeo = np;
                argpo = ap;
                mo = mp;

                double argpm = 0.0;
                double nodem = 0.0;
                double mm = 0.0;
                double em = c.em;
                double nm = c.nm;
                Dsinit(ref c, tc, xpidot, eccsq, ref em, ref argpm, ref inclm, ref mm, ref nm,
                    ref nodem, out _);
            }

            // termini secolari per il ramo non semplificato
            if (isimp != 1)
            {
                double cc1sq = cc1 * cc1;
                d2 = 4.0 * ao * tsi * cc1sq;
                double temp = d2 * tsi * cc1 / 3.0;
                d3 = (17.0 * ao + sfour) * temp;
                d4 = 0.5 * temp * ao * tsi * (221.0 * ao + 31.0 * sfour) * cc1;
                t3cof = d2 + 2.0 * cc1sq;
                t4cof = 0.25 * (3.0 * d3 + cc1 * (12.0 * d2 + 10.0 * cc1sq));
                t5cof = 0.2 * (3.0 * d4 + 12.0 * cc1 * d3 + 6.0 * d2 * d2 +
                        15.0 * cc1sq * (2.0 * d2 + cc1sq));
            }
        }

        // propagazione a t = 0 per inizializzare (come nell'originale)
        Sgp4Core(0.0, out _, out _);
        init = 'n';
    }

    // =====================================================================================
    //  sgp4: propagazione
    // =====================================================================================
    private Sgp4Error Sgp4Core(double tsince, out Vec3 r, out Vec3 v)
    {
        const double temp4 = 1.5e-12;
        double vkmpersec = radiusearthkm * xke / 60.0;
        double mrt = 0.0;

        r = Vec3.NaN;
        v = Vec3.NaN;
        t = tsince;
        Error = Sgp4Error.None;

        // termini secolari di gravità e resistenza atmosferica
        double xmdf = mo + mdot * t;
        double argpdf = argpo + argpdot * t;
        double nodedf = nodeo + nodedot * t;
        double argpm = argpdf;
        double mm = xmdf;
        double t2 = t * t;
        double nodem = nodedf + nodecf * t2;
        double tempa = 1.0 - cc1 * t;
        double tempe = bstar * cc4 * t;
        double templ = t2cof * t2;

        if (isimp != 1)
        {
            double delomg = omgcof * t;
            double delmtemp = 1.0 + eta * Math.Cos(xmdf);
            double delm = xmcof * (delmtemp * delmtemp * delmtemp - delmo);
            double temp0 = delomg + delm;
            mm = xmdf + temp0;
            argpm = argpdf - temp0;
            double t3 = t2 * t;
            double t4 = t3 * t;
            tempa = tempa - d2 * t2 - d3 * t3 - d4 * t4;
            tempe += bstar * cc5 * (Math.Sin(mm) - sinmao);
            templ = templ + t3cof * t3 + t4 * (t4cof + t * t5cof);
        }

        double nm = no_unkozai;
        double em = ecco;
        double inclm = inclo;
        if (method == 'd')
        {
            double tc = t;
            Dspace(tc, ref em, ref argpm, ref inclm, ref mm, ref nodem, out _, ref nm);
        }

        if (nm <= 0.0)
        {
            Error = Sgp4Error.MeanMotionNegative;
            return Error;
        }

        double am = Math.Pow(xke / nm, X2o3) * tempa * tempa;
        nm = xke / Math.Pow(am, 1.5);
        em -= tempe;

        // sgp4fix: tolleranza per evitare un errore spurio
        if (em >= 1.0 || em < -0.001)
        {
            Error = Sgp4Error.MeanEccentricityOutOfRange;
            return Error;
        }
        // sgp4fix: limite inferiore dell'eccentricità
        if (em < 1.0e-6) em = 1.0e-6;
        mm += no_unkozai * templ;
        double xlm = mm + argpm + nodem;
        nodem %= TwoPi;
        argpm %= TwoPi;
        xlm %= TwoPi;
        mm = (xlm - argpm - nodem) % TwoPi;

        Am = am;
        Em = em;
        Im = inclm;
        OmLarge = nodem;
        OmSmall = argpm;
        Mm = mm;
        Nm = nm;

        // periodici lunisolari
        double sinim = Math.Sin(inclm);
        double cosim = Math.Cos(inclm);
        double ep = em;
        double xincp = inclm;
        double argpp = argpm;
        double nodep = nodem;
        double mp = mm;
        double sinip = sinim;
        double cosip = cosim;
        if (method == 'd')
        {
            Dpper('n', ref ep, ref xincp, ref nodep, ref argpp, ref mp, operationmode);
            if (xincp < 0.0)
            {
                xincp = -xincp;
                nodep += Pi;
                argpp -= Pi;
            }
            if (ep < 0.0 || ep > 1.0)
            {
                Error = Sgp4Error.PerturbedEccentricityOutOfRange;
                return Error;
            }
        }

        // periodici di lungo periodo
        if (method == 'd')
        {
            sinip = Math.Sin(xincp);
            cosip = Math.Cos(xincp);
            aycof = -0.5 * j3oj2 * sinip;
            if (Math.Abs(cosip + 1.0) > 1.5e-12)
                xlcof = -0.25 * j3oj2 * sinip * (3.0 + 5.0 * cosip) / (1.0 + cosip);
            else
                xlcof = -0.25 * j3oj2 * sinip * (3.0 + 5.0 * cosip) / temp4;
        }
        double axnl = ep * Math.Cos(argpp);
        double temp = 1.0 / (am * (1.0 - ep * ep));
        double aynl = ep * Math.Sin(argpp) + temp * aycof;
        double xl = mp + argpp + nodep + temp * xlcof * axnl;

        // equazione di Keplero
        double u = (xl - nodep) % TwoPi;
        double eo1 = u;
        double tem5 = 9999.9;
        int ktr = 1;
        double sineo1 = 0, coseo1 = 0;
        // sgp4fix: limite al numero di iterazioni
        while (Math.Abs(tem5) >= 1.0e-12 && ktr <= 10)
        {
            sineo1 = Math.Sin(eo1);
            coseo1 = Math.Cos(eo1);
            tem5 = 1.0 - coseo1 * axnl - sineo1 * aynl;
            tem5 = (u - aynl * coseo1 + axnl * sineo1 - eo1) / tem5;
            if (Math.Abs(tem5) >= 0.95) tem5 = tem5 > 0.0 ? 0.95 : -0.95;
            eo1 += tem5;
            ktr++;
        }

        // periodici di corto periodo
        double ecose = axnl * coseo1 + aynl * sineo1;
        double esine = axnl * sineo1 - aynl * coseo1;
        double el2 = axnl * axnl + aynl * aynl;
        double pl = am * (1.0 - el2);
        if (pl < 0.0)
        {
            Error = Sgp4Error.SemiLatusRectumNegative;
            return Error;
        }

        double rl = am * (1.0 - ecose);
        double rdotl = Math.Sqrt(am) * esine / rl;
        double rvdotl = Math.Sqrt(pl) / rl;
        double betal = Math.Sqrt(1.0 - el2);
        temp = esine / (1.0 + betal);
        double sinu = am / rl * (sineo1 - aynl - axnl * temp);
        double cosu = am / rl * (coseo1 - axnl + aynl * temp);
        double su = Math.Atan2(sinu, cosu);
        double sin2u = (cosu + cosu) * sinu;
        double cos2u = 1.0 - 2.0 * sinu * sinu;
        temp = 1.0 / pl;
        double temp1 = 0.5 * j2 * temp;
        double temp2 = temp1 * temp;

        if (method == 'd')
        {
            double cosisq = cosip * cosip;
            con41 = 3.0 * cosisq - 1.0;
            x1mth2 = 1.0 - cosisq;
            x7thm1 = 7.0 * cosisq - 1.0;
        }

        mrt = rl * (1.0 - 1.5 * temp2 * betal * con41) + 0.5 * temp1 * x1mth2 * cos2u;
        su -= 0.25 * temp2 * x7thm1 * sin2u;
        double xnode = nodep + 1.5 * temp2 * cosip * sin2u;
        double xinc = xincp + 1.5 * temp2 * cosip * sinip * cos2u;
        double mvt = rdotl - nm * temp1 * x1mth2 * sin2u / xke;
        double rvdot = rvdotl + nm * temp1 * (x1mth2 * cos2u + 1.5 * con41) / xke;

        // vettori unitari di orientamento
        double sinsu = Math.Sin(su);
        double cossu = Math.Cos(su);
        double snod = Math.Sin(xnode);
        double cnod = Math.Cos(xnode);
        double sini = Math.Sin(xinc);
        double cosi = Math.Cos(xinc);
        double xmx = -snod * cosi;
        double xmy = cnod * cosi;
        double ux = xmx * sinsu + cnod * cossu;
        double uy = xmy * sinsu + snod * cossu;
        double uz = sini * sinsu;
        double vx = xmx * cossu - cnod * sinsu;
        double vy = xmy * cossu - snod * sinsu;
        double vz = sini * cossu;

        // posizione (km) e velocità (km/s)
        double mr = mrt * radiusearthkm;
        r = new Vec3(mr * ux, mr * uy, mr * uz);
        v = new Vec3((mvt * ux + rvdot * vx) * vkmpersec,
                     (mvt * uy + rvdot * vy) * vkmpersec,
                     (mvt * uz + rvdot * vz) * vkmpersec);

        // sgp4fix: satellite decaduto
        if (mrt < 1.0) Error = Sgp4Error.Decayed;
        return Error;
    }
}
