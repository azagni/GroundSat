// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using GroundSat.Core.Decoders;

namespace GroundSat.App.Controls;

/// <summary>
/// Pannello del decoder CW: sopra l'inviluppo della nota (onda quadra, soglia tratteggiata), sotto la cascata a
/// scorrimento orizzontale della banda in cui il decoder cerca la nota. I due hanno lo stesso asse dei tempi, il più
/// recente a destra: ogni segno sta sotto la sua onda. Un pixel dello schermo è una colonna (20 ms), così scorrendo
/// l'immagine non cambia.
/// </summary>
public sealed class CwView : Control
{
    /// <summary>Colori: dal nero (rumore) al bianco in 36 dB.</summary>
    private const double RangeDb = 36, FloorDb = 1, Gap = 6;

    private static readonly IBrush Face = new SolidColorBrush(Color.Parse("#0d1016"));
    private static readonly IBrush LabelBack = new SolidColorBrush(Color.Parse("#b00d1016"));
    private static readonly IBrush LabelText = new SolidColorBrush(Color.Parse("#c8d2dc"));
    private static readonly IBrush Orange = new SolidColorBrush(Color.Parse("#ff9500"));
    private static readonly IPen Frame = new Pen(new SolidColorBrush(Color.Parse("#3a4a55")), 1);
    private static readonly IPen Mid = new Pen(new SolidColorBrush(Color.Parse("#3a4a55")), 1, new DashStyle([3, 3], 0));
    private static readonly IPen Zero = new Pen(new SolidColorBrush(Color.Parse("#90ff9500")), 1, new DashStyle([3, 3], 0));
    private static readonly IPen Trace = new Pen(new SolidColorBrush(Color.Parse("#c039ff14")), 1);
    private static readonly IPen TraceIdle = new Pen(new SolidColorBrush(Color.Parse("#608796a5")), 1);
    private static readonly Typeface Font = new("Bahnschrift, Segoe UI");
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    private readonly DispatcherTimer _timer;
    private CwDecoder? _src;
    private int _shown = -1;
    private WriteableBitmap? _front, _back;             // si scrive in quello che non è a schermo
    private int[] _img = [];

    public CwView()
    {
        ClipToBounds = true;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Render, (_, _) =>
        {
            if (_src is { } s && s.MonitorCount != _shown && IsEffectivelyVisible) InvalidateVisual();
        });
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    /// <summary>Decoder da mostrare; null: riquadri vuoti.</summary>
    public CwDecoder? Source
    {
        get => _src;
        set
        {
            if (ReferenceEquals(_src, value)) return;
            _src = value;
            _shown = -1;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 60 || h < 90) return;
        double hs = Math.Round(Math.Clamp(0.42 * (h - Gap), 30, 110));
        var top = new Rect(0, 0, w, hs);
        var fall = new Rect(0, hs + Gap, w, Math.Max(0, h - hs - Gap));
        ctx.DrawRectangle(Face, Frame, top.Deflate(0.5), 4, 4);
        ctx.DrawRectangle(Face, Frame, fall.Deflate(0.5), 4, 4);
        double sc = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        int pw = (int)Math.Floor((w - 2) * sc), ph = (int)Math.Floor((fall.Height - 2) * sc);
        ctx.DrawLine(Mid, new Point(3, hs / 2), new Point(w - 3, hs / 2));
        if (_src is not { } src || pw < 8 || ph < 8) return;

        _shown = src.MonitorCount;
        pw = Math.Min(pw, 1024);
        var (cols, scope) = src.Monitor(pw);
        double x0 = 1, dx = 1 / sc / CwDecoder.ScopePerColumn;

        // ---- onda quadra: ±0,5 (rumore, tono) a tre quarti dell'altezza
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            // a passi di mezzo pixel, e solo i punti in cui cambia: i tratti piatti sono quasi tutti
            double Yv(int i) => Math.Round(2 * Math.Clamp(hs / 2 - scope[i] * 0.72 * hs, 2, hs - 2)) / 2;
            double prev = Yv(0);
            g.BeginFigure(new Point(x0, prev), false);
            for (int i = 1; i < scope.Length; i++)
            {
                double y = Yv(i);
                if (y == prev && i < scope.Length - 1) continue;
                if (y != prev) g.LineTo(new Point(x0 + (i - 1) * dx, prev));
                g.LineTo(new Point(x0 + i * dx, y));
                prev = y;
            }
            g.EndFigure(false);
        }
        ctx.DrawGeometry(null, src.Stats.Locked ? Trace : TraceIdle, geo);

        // ---- cascata
        // scala in frequenza udibile; in LSB la nota sale quando la radiofrequenza scende: immagine capovolta
        var (lo, hi) = src.SearchRange;
        (lo, hi) = (src.HeardHz(lo), src.HeardHz(hi));
        bool flip = lo > hi;
        if (flip) (lo, hi) = (hi, lo);
        Paint(cols, pw, ph, flip);
        using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            ctx.DrawImage(Present(pw, ph), new Rect(0, 0, pw, ph), new Rect(x0, fall.Y + 1, pw / sc, ph / sc));

        double Y(double hz) => fall.Y + 1 + (hi - hz) / (hi - lo) * (fall.Height - 2);
        if (!src.AudioInput) ctx.DrawLine(Zero, new Point(1, Math.Round(Y(src.HeardHz(0))) + 0.5), new Point(w - 1, Math.Round(Y(src.HeardHz(0))) + 0.5));
        double step = hi - lo > 2000 ? 1000 : 500;
        for (double f = Math.Ceiling(lo / step) * step + 0.0; f <= hi; f += step)
        {
            string s = f.ToString("0", It);
            var ft = new FormattedText(s, It, FlowDirection.LeftToRight, Font, 10, LabelText);
            double y = Math.Clamp(Y(f) - ft.Height / 2, fall.Y + 2, fall.Bottom - ft.Height - 2);
            ctx.FillRectangle(LabelBack, new Rect(2, y, ft.Width + 6, ft.Height), 2);
            ctx.DrawText(ft, new Point(5, y));
        }
        if (src.Stats.Locked && src.ToneHz is var tone && double.IsFinite(tone))
        {
            double y = Math.Clamp(Y(src.HeardHz(tone)), fall.Y + 5, fall.Bottom - 5);
            var tri = new StreamGeometry();
            using (var g = tri.Open())
            {
                g.BeginFigure(new Point(w - 7, y), true);
                g.LineTo(new Point(w - 1, y - 4));
                g.LineTo(new Point(w - 1, y + 4));
                g.EndFigure(true);
            }
            ctx.DrawGeometry(Orange, null, tri);
        }
    }

    /// <summary>Colora l'immagine: la frequenza più alta in alto; più righe di spettro in un pixel danno la più forte.</summary>
    private void Paint(float[]?[] cols, int pw, int ph, bool flip)
    {
        if (_img.Length != pw * ph) _img = new int[pw * ph];
        var pal = WaterfallView.Palette;
        double k = (pal.Length - 1) / RangeDb;
        for (int x = 0; x < pw; x++)
        {
            var c = cols[x];
            for (int y = 0; y < ph; y++)
            {
                double v = 0;
                if (c is not null)
                {
                    double a = (c.Length - 1) * (1 - (y + 1.0) / ph), b = (c.Length - 1) * (1 - (double)y / ph);
                    if (b - a > 1)
                    {
                        v = double.MinValue;
                        for (int i = (int)Math.Ceiling(a); i <= (int)b; i++) v = Math.Max(v, c[i]);
                    }
                    else
                    {
                        double m = (a + b) / 2;
                        int i = Math.Min((int)m, c.Length - 2);
                        v = c[i] + (m - i) * (c[i + 1] - c[i]);
                    }
                }
                _img[(flip ? ph - 1 - y : y) * pw + x] = unchecked((int)pal[(int)Math.Clamp((v - FloorDb) * k, 0, pal.Length - 1)]);
            }
        }
    }

    private WriteableBitmap Present(int pw, int ph)
    {
        var b = _back;
        if (b is null || b.PixelSize.Width != pw || b.PixelSize.Height != ph)
        {
            b?.Dispose();
            b = new WriteableBitmap(new PixelSize(pw, ph), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }
        using (var fb = b.Lock())
            for (int y = 0; y < ph; y++) Marshal.Copy(_img, y * pw, fb.Address + y * fb.RowBytes, pw);
        (_back, _front) = (_front, b);
        return b;
    }
}
