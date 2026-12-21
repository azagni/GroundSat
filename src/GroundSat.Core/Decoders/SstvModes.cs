// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO.Compression;

namespace GroundSat.Core.Decoders;

/// <summary>Come sono codificati i colori di un modo SSTV.</summary>
public enum SstvColor
{
    /// <summary>Tre scansioni R, G, B (Martin, Scottie): canale 0 = R, 1 = G, 2 = B.</summary>
    Rgb,
    /// <summary>Robot 36: luminanza a ogni riga, R−Y e B−Y a righe alterne (canale 0 = Y, 1 = crominanza).</summary>
    Robot36,
    /// <summary>Robot 72: Y, R−Y, B−Y a ogni riga (canali 0, 1, 2).</summary>
    Robot72,
    /// <summary>PD: una riga trasmessa porta due righe d'immagine: Y pari, R−Y, B−Y, Y dispari (canali 0…3).</summary>
    Pd,
}

/// <summary>Una scansione di una riga: canale, inizio rispetto al fronte del sincronismo e durata (ms).</summary>
public sealed record SstvScan(int Channel, double StartMs, double Ms);

/// <summary>
/// Modo SSTV: codice VIS, formato, durata della riga e posizione delle scansioni rispetto al fronte del
/// sincronismo di riga (negativa per lo Scottie, che ha il sincronismo a metà riga, prima del rosso).
/// </summary>
/// <param name="FirstSyncMs">Dalla fine del VIS al fronte del primo sincronismo di riga.</param>
public sealed record SstvMode(string Name, int Vis, int Width, int Height, SstvColor Color, double LineMs,
                              double SyncMs, double FirstSyncMs, SstvScan[] Scans)
{
    /// <summary>Righe trasmesse (nei PD la metà delle righe dell'immagine).</summary>
    public int Lines => Color == SstvColor.Pd ? Height / 2 : Height;

    /// <summary>Durata dell'immagine dopo il VIS (s).</summary>
    public double Seconds => (FirstSyncMs + Lines * LineMs) / 1000;

    public override string ToString() => Name;
}

/// <summary>Modi SSTV riconosciuti, dal codice VIS (tempi delle specifiche pubbliche dei modi).</summary>
public static class SstvModes
{
    public static readonly SstvMode[] All =
    [
        Robot("Robot 36", 8, 36),
        Robot("Robot 72", 12, 72),
        Martin("Martin M1", 44, 146.432),
        Martin("Martin M2", 40, 73.216),
        Scottie("Scottie S1", 60, 138.24),
        Scottie("Scottie S2", 56, 88.064),
        Scottie("Scottie DX", 76, 345.6),
        Pd("PD50", 93, 320, 256, 0.286),
        Pd("PD90", 99, 320, 256, 0.532),
        Pd("PD120", 95, 640, 496, 0.19),
        Pd("PD160", 98, 512, 400, 0.382),
        Pd("PD180", 96, 640, 496, 0.286),
        Pd("PD240", 97, 640, 496, 0.382),
        Pd("PD290", 94, 800, 616, 0.286),
    ];

    public static SstvMode? ByVis(int vis) => All.FirstOrDefault(m => m.Vis == vis);
    public static SstvMode? ByName(string name) => All.FirstOrDefault(m => m.Name == name);

    /// <summary>Martin: sincronismo 4,862 ms, poi verde, blu, rosso, ciascuno preceduto da 0,572 ms a 1500 Hz.</summary>
    private static SstvMode Martin(string name, int vis, double scan)
    {
        const double sync = 4.862, gap = 0.572;
        double s0 = sync + gap;
        return new(name, vis, 320, 256, SstvColor.Rgb, s0 + 3 * (scan + gap), sync, 0,
            [new(1, s0, scan), new(2, s0 + scan + gap, scan), new(0, s0 + 2 * (scan + gap), scan)]);
    }

    /// <summary>
    /// Scottie: separatore 1,5 ms, verde, separatore, blu, sincronismo 9 ms, separatore, rosso. Il fronte del
    /// sincronismo è a metà riga; prima della prima riga c'è un sincronismo iniziale di 9 ms.
    /// </summary>
    private static SstvMode Scottie(string name, int vis, double scan)
    {
        const double sync = 9, gap = 1.5;
        return new(name, vis, 320, 256, SstvColor.Rgb, 3 * scan + 2 * gap + sync + gap, sync, sync + 2 * (scan + gap),
            [new(1, -(2 * scan + gap), scan), new(2, -scan, scan), new(0, sync + gap, scan)]);
    }

    /// <summary>
    /// Robot: sincronismo 9 ms, 3 ms a 1500 Hz, luminanza; poi 4,5 ms di separatore (1500 Hz prima di R−Y,
    /// 2300 Hz prima di B−Y), 1,5 ms a 1900 Hz e la crominanza (metà durata della luminanza).
    /// </summary>
    private static SstvMode Robot(string name, int vis, int seconds) => seconds == 36
        ? new(name, vis, 320, 240, SstvColor.Robot36, 150, 9, 0, [new(0, 12, 88), new(1, 106, 44)])
        : new(name, vis, 320, 240, SstvColor.Robot72, 300, 9, 0, [new(0, 12, 138), new(1, 156, 69), new(2, 231, 69)]);

    /// <summary>PD: sincronismo 20 ms, 2,08 ms a 1500 Hz, poi Y pari, R−Y, B−Y, Y dispari di uguale durata.</summary>
    private static SstvMode Pd(string name, int vis, int w, int h, double pixelMs)
    {
        const double sync = 20, porch = 2.08;
        double scan = w * pixelMs, s0 = sync + porch;
        return new(name, vis, w, h, SstvColor.Pd, s0 + 4 * scan, sync, 0,
            [new(0, s0, scan), new(1, s0 + scan, scan), new(2, s0 + 2 * scan, scan), new(3, s0 + 3 * scan, scan)]);
    }

    // ---- colore

    /// <summary>Frequenza (Hz) del livello 0…255: nero 1500 Hz, bianco 2300 Hz.</summary>
    public static double Freq(double level) => 1500 + level * 800 / 255;

    /// <summary>Livello 0…255 (non limitato) dalla frequenza.</summary>
    public static double Level(double hz) => (hz - 1500) * 255 / 800;

    public static byte Clamp(double v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);

    /// <summary>Y, Cb, Cr (JPEG, scala piena) da R, G, B.</summary>
    public static (double Y, double Cb, double Cr) ToYcc(double r, double g, double b)
    {
        double y = 0.299 * r + 0.587 * g + 0.114 * b;
        return (y, 128 + 0.564 * (b - y), 128 + 0.713 * (r - y));
    }

    /// <summary>R, G, B da Y, Cb, Cr (JPEG, scala piena).</summary>
    public static (byte R, byte G, byte B) ToRgb(double y, double cb, double cr) =>
        (Clamp(y + 1.402 * (cr - 128)), Clamp(y - 0.344136 * (cb - 128) - 0.714136 * (cr - 128)), Clamp(y + 1.772 * (cb - 128)));
}

/// <summary>
/// Modulatore SSTV (per i test e per la sorgente simulata): VIS e immagine in FM audio a fase continua,
/// un tono per pixel. <paramref name="clockPpm"/> simula l'errore del clock del trasmettitore (immagine inclinata).
/// </summary>
public static class SstvEncoder
{
    public static float[] Audio(SstvMode mode, byte[] rgb, double fs, double leadSec = 0.5, double tailSec = 0.5,
                                double clockPpm = 0, double amplitude = 0.5)
    {
        double k = (1 + clockPpm * 1e-6) * fs / 1000;           // campioni per ms del trasmettitore
        int lead = (int)(leadSec * fs);
        int visLen = (int)Math.Round(910 * k);
        int body = (int)Math.Ceiling(mode.Seconds * 1000 * k);
        int n = lead + visLen + body + (int)(tailSec * fs);
        var f = new float[n];
        Array.Fill(f, float.NaN, 0, lead);                      // silenzio
        Array.Fill(f, float.NaN, n - (int)(tailSec * fs), (int)(tailSec * fs));
        void Paint(double fromMs, double ms, double hz, double origin)
        {
            int a = (int)Math.Round(origin + fromMs * k), b = (int)Math.Round(origin + (fromMs + ms) * k);
            for (int i = Math.Max(a, 0); i < Math.Min(b, n); i++) f[i] = (float)hz;
        }
        // VIS: 300 ms a 1900, 10 ms a 1200, 300 ms a 1900, start 30 ms a 1200, 7 bit (1 = 1100 Hz) dal meno
        // significativo, parità pari, stop 30 ms a 1200
        double o = lead;
        Paint(0, 300, 1900, o);
        Paint(300, 10, 1200, o);
        Paint(310, 300, 1900, o);
        Paint(610, 30, 1200, o);
        int ones = 0;
        for (int b = 0; b < 8; b++)
        {
            bool one = b < 7 ? ((mode.Vis >> b) & 1) == 1 : (ones & 1) == 1;
            if (b < 7 && one) ones++;
            Paint(640 + 30 * b, 30, one ? 1100 : 1300, o);
        }
        Paint(880, 30, 1200, o);
        double img = lead + 910 * k;                            // fine del VIS
        Paint(0, mode.Seconds * 1000, 1500, img);
        if (mode.Name.StartsWith("Scottie")) Paint(0, 9, 1200, img);   // sincronismo iniziale

        int w = mode.Width;
        for (int line = 0; line < mode.Lines; line++)
        {
            double s = mode.FirstSyncMs + line * mode.LineMs;     // fronte del sincronismo (ms dalla fine del VIS)
            Paint(s, mode.SyncMs, 1200, img);
            if (mode.Color == SstvColor.Robot36)
            {
                bool cr = line % 2 == 0;
                Paint(s + 100, 4.5, cr ? 1500 : 2300, img);
                Paint(s + 104.5, 1.5, 1900, img);
            }
            else if (mode.Color == SstvColor.Robot72)
            {
                Paint(s + 150, 4.5, 1500, img);
                Paint(s + 154.5, 1.5, 1900, img);
                Paint(s + 225, 4.5, 2300, img);
                Paint(s + 229.5, 1.5, 1900, img);
            }
            foreach (var sc in mode.Scans)
            {
                double px = sc.Ms / w;
                for (int x = 0; x < w; x++)
                    Paint(s + sc.StartMs + x * px, px, SstvModes.Freq(Value(mode, rgb, line, sc.Channel, x)), img);
            }
        }

        var y = new float[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            if (float.IsNaN(f[i])) continue;
            ph += 2 * Math.PI * f[i] / fs;
            if (ph > Math.PI) ph -= 2 * Math.PI;
            y[i] = (float)(amplitude * Math.Sin(ph));
        }
        return y;
    }

    /// <summary>Livello di un canale di una riga trasmessa.</summary>
    private static double Value(SstvMode m, byte[] rgb, int line, int ch, int x)
    {
        int w = m.Width;
        (double r, double g, double b) Px(int row) { int i = 3 * (row * w + x); return (rgb[i], rgb[i + 1], rgb[i + 2]); }
        switch (m.Color)
        {
            case SstvColor.Rgb:
            {
                var p = Px(line);
                return ch == 0 ? p.r : ch == 1 ? p.g : p.b;
            }
            case SstvColor.Robot36:
            {
                var p = Px(line);
                var (yy, _, _) = SstvModes.ToYcc(p.r, p.g, p.b);
                if (ch == 0) return yy;
                // crominanza media delle due righe della coppia: R−Y sulle pari, B−Y sulle dispari
                int a = line & ~1, bb = Math.Min(a + 1, m.Height - 1);
                var p0 = SstvModes.ToYcc(Px(a).r, Px(a).g, Px(a).b);
                var p1 = SstvModes.ToYcc(Px(bb).r, Px(bb).g, Px(bb).b);
                return line % 2 == 0 ? (p0.Cr + p1.Cr) / 2 : (p0.Cb + p1.Cb) / 2;
            }
            case SstvColor.Robot72:
            {
                var p = Px(line);
                var c = SstvModes.ToYcc(p.r, p.g, p.b);
                return ch == 0 ? c.Y : ch == 1 ? c.Cr : c.Cb;
            }
            default:
            {
                int r0 = 2 * line, r1 = 2 * line + 1;
                var c0 = SstvModes.ToYcc(Px(r0).r, Px(r0).g, Px(r0).b);
                var c1 = SstvModes.ToYcc(Px(r1).r, Px(r1).g, Px(r1).b);
                return ch switch { 0 => c0.Y, 3 => c1.Y, 1 => (c0.Cr + c1.Cr) / 2, _ => (c0.Cb + c1.Cb) / 2 };
            }
        }
    }

    /// <summary>
    /// Immagine di prova: barre di colore, scala di grigi, reticolo e un cerchio, per vedere colori,
    /// risoluzione e inclinazione.
    /// </summary>
    public static byte[] TestCard(int w, int h)
    {
        var p = new byte[3 * w * h];
        (byte, byte, byte)[] bars = [(255, 255, 255), (255, 255, 0), (0, 255, 255), (0, 255, 0), (255, 0, 255), (255, 0, 0), (0, 0, 255), (0, 0, 0)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                (byte r, byte g, byte b) c;
                if (y < h / 2) c = bars[x * bars.Length / w];
                else if (y < 3 * h / 4) { byte v = (byte)(x * 255 / (w - 1)); c = (v, v, v); }
                else c = ((x / (w / 16)) % 2 == ((y - 3 * h / 4) / (h / 16)) % 2) ? ((byte)40, (byte)40, (byte)40) : ((byte)220, (byte)220, (byte)220);
                double dx = x - w / 2.0, dy = y - h / 2.0, rr = Math.Sqrt(dx * dx + dy * dy);
                if (Math.Abs(rr - h * 0.4) < 1.5) c = (255, 128, 0);
                if (x % (w / 8) == 0 || y % (h / 8) == 0) c = (128, 128, 128);
                int i = 3 * (y * w + x);
                (p[i], p[i + 1], p[i + 2]) = c;
            }
        return p;
    }
}

/// <summary>PNG a colori veri (8 bit per canale), senza librerie esterne.</summary>
public static class Png
{
    public static byte[] Encode(byte[] rgb, int w, int h)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BE(ihdr, 0, (uint)w);
        BE(ihdr, 4, (uint)h);
        ihdr[8] = 8;        // bit per canale
        ihdr[9] = 2;        // RGB
        Chunk(ms, "IHDR", ihdr);
        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
                for (int y = 0; y < h; y++)
                {
                    z.WriteByte(0);                                  // nessun filtro
                    z.Write(rgb, 3 * w * y, 3 * w);
                }
            Chunk(ms, "IDAT", raw.ToArray());
        }
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        BE(len, 0, (uint)data.Length);
        s.Write(len);
        var td = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
        data.CopyTo(td, 4);
        s.Write(td);
        var crc = new byte[4];
        BE(crc, 0, Crc32(td));
        s.Write(crc);
    }

    private static void BE(byte[] b, int o, uint v)
    {
        b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
    }

    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc32(byte[] d)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in d) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
