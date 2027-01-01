// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GroundSat.Core.Astro;
using GroundSat.Core.Geo;

namespace GroundSat.App.Controls;

/// <summary>Un satellite da disegnare sulla mappa.</summary>
public sealed record MapSatellite(int Id, string Name, GeoPoint SubPoint, double FootprintKm,
                                  bool Selected, bool InView, bool Eclipsed);

/// <summary>
/// Mappa del mondo equirettangolare che si avvolge su se stessa: trascinamento in ogni direzione,
/// zoom con la rotella attorno al cursore, giorno e notte con le foto NASA, footprint e tracce
/// disegnati senza interruzioni attraverso l'antimeridiano.
/// </summary>
public sealed class WorldMap : Control
{
    public const double MaxZoom = 16;

    private static readonly Bitmap DayImage = LoadAsset("earth-day.jpg");
    private static readonly Bitmap NightImage = LoadAsset("earth-night.jpg");

    private static Bitmap LoadAsset(string name) =>
        new(AssetLoader.Open(new Uri($"avares://GroundSat/Assets/Maps/{name}")));

    // colori (palette I2KBD)
    private static readonly IBrush Bg = new SolidColorBrush(Color.Parse("#0a0a0d"));
    private static readonly IBrush Green = new SolidColorBrush(Color.Parse("#39ff14"));
    private static readonly IBrush Cyan = new SolidColorBrush(Color.Parse("#00d9ff"));
    private static readonly IBrush Amber = new SolidColorBrush(Color.Parse("#ff9500"));
    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#ffd21a"));
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#ff1744"));
    private static readonly IBrush White = new SolidColorBrush(Color.Parse("#e8e8e8"));
    private static readonly IBrush LabelBg = new SolidColorBrush(Color.Parse("#b0101318"));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.Parse("#40ffffff")), 0.8);
    private static readonly IPen EquatorPen = new Pen(new SolidColorBrush(Color.Parse("#60ffffff")), 0.8,
                                                      new DashStyle([6, 4], 0));
    private static readonly IPen FootSelPen = new Pen(Cyan, 1.8);
    private static readonly IPen FootSelInViewPen = new Pen(Green, 1.8);
    private static readonly IPen FootInViewPen = new Pen(new SolidColorBrush(Color.Parse("#c039ff14")), 1.2);
    private static readonly IPen FootPen = new Pen(new SolidColorBrush(Color.Parse("#9000d9ff")), 1.0);
    private static readonly IPen TrackPen = new Pen(Yellow, 2.0);
    private static readonly IPen TrackPastPen = new Pen(new SolidColorBrush(Color.Parse("#a0ffffff")), 1.4,
                                                        new DashStyle([3, 3], 0));
    private static readonly IBrush FootFill = new SolidColorBrush(Color.Parse("#1400d9ff"));
    private static readonly IBrush FootInViewFill = new SolidColorBrush(Color.Parse("#1439ff14"));
    private static readonly Typeface Face = new("Bahnschrift, Segoe UI");

    // stato della vista
    private double _centerLon;
    private double _centerLat;
    private double _zoom = 1;

    // dati
    private GeoPoint _qth;
    private string _qthLabel = "";
    private GeoPoint _sun;
    private GeoPoint? _moon;
    private IReadOnlyList<MapSatellite> _sats = [];
    private GeoPoint[] _trackFuture = [];
    private GeoPoint[] _trackPast = [];

    // maschera della notte (1 px = 0,5°), rifatta quando il Sole si sposta di 0,1°
    private readonly WriteableBitmap _nightMask =
        new(new PixelSize(720, 360), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
    private readonly int[] _maskPixels = new int[720 * 360];
    private (int, int) _maskKey = (int.MinValue, 0);
    private ImageBrush? _maskBrush;

    // trascinamento
    private Point? _pressPos;
    private Point _lastPos;
    private bool _dragging;

    public WorldMap()
    {
        ClipToBounds = true;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    /// <summary>Vista cambiata dall'utente (per salvarla).</summary>
    public event EventHandler? ViewChanged;

    /// <summary>Clic su un satellite (numero NORAD).</summary>
    public event EventHandler<int>? SatelliteClicked;

    /// <summary>L'utente ha spostato la mappa a mano (per disattivare l'inseguimento).</summary>
    public event EventHandler? UserPanned;

    public double CenterLon => _centerLon;
    public double CenterLat => _centerLat;
    public double Zoom => _zoom;
    public bool FitWorld => _fitWorld;

    public void SetView(double centerLon, double centerLat, double zoom, bool fitWorld = false)
    {
        _centerLon = Geodesy.NormalizeLon(centerLon);
        _centerLat = centerLat;
        _zoom = zoom;
        _fitWorld = fitWorld;
        ClampView();
        InvalidateVisual();
    }

    public void SetObserver(GeoPoint qth, string label)
    {
        _qth = qth;
        _qthLabel = label;
        InvalidateVisual();
    }

    public void SetScene(GeoPoint subSolar, GeoPoint? subLunar, IReadOnlyList<MapSatellite> sats,
                         GeoPoint[] trackPast, GeoPoint[] trackFuture)
    {
        _sun = subSolar;
        _moon = subLunar;
        _sats = sats;
        _trackPast = trackPast;
        _trackFuture = trackFuture;
        InvalidateVisual();
    }

    /// <summary>Centra la mappa su una longitudine (e facoltativamente una latitudine) senza cambiare lo zoom.</summary>
    public void CenterOn(double lon, double? lat = null)
    {
        _centerLon = Geodesy.NormalizeLon(lon);
        if (lat is double l) _centerLat = l;
        ClampView();
        InvalidateVisual();
    }

    public void ZoomBy(double factor) => ZoomAt(factor, new Point(Bounds.Width / 2, Bounds.Height / 2));

    /// <summary>Tutto il mondo, centrato sulla longitudine indicata.</summary>
    public void ResetView(double centerLon)
    {
        _zoom = MinZoom;
        _fitWorld = true;
        _centerLat = _qth.LatDeg;      // se la vista è più larga di 2:1 si vede la fascia del QTH
        _centerLon = Geodesy.NormalizeLon(centerLon);
        ClampView();
        InvalidateVisual();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------------------------------
    //  proiezione
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// Zoom minimo: il mondo riempie esattamente la larghezza, una sola copia. Con la vista più larga di
    /// 2:1 (cascata SDR aperta) si perde un po' delle calotte polari, raggiungibili trascinando.
    /// </summary>
    private double MinZoom => Bounds.Height <= 0 ? 1 : Bounds.Width / (2 * Bounds.Height);

    /// <summary>Pixel per grado.</summary>
    private double Scale => Bounds.Height / 180 * _zoom;

    private double X(double lon) => Bounds.Width / 2 + (lon - _centerLon) * Scale;
    private double Y(double lat) => Bounds.Height / 2 - (lat - _centerLat) * Scale;
    private Point P(GeoPoint g) => new(X(g.LonDeg), Y(g.LatDeg));

    /// <summary>Vista a tutto il mondo: resta tale anche quando la mappa cambia forma (cascata aperta o chiusa).</summary>
    private bool _fitWorld = true;

    private void ClampView()
    {
        if (Bounds.Height <= 0) return;
        if (_fitWorld) _zoom = MinZoom;
        _zoom = Math.Clamp(_zoom, MinZoom, MaxZoom);
        _fitWorld = _zoom <= MinZoom * 1.0001;
        double halfLat = Bounds.Height / 2 / Scale;
        _centerLat = halfLat >= 90 ? 0 : Math.Clamp(_centerLat, -90 + halfLat, 90 - halfLat);
        _centerLon = Geodesy.NormalizeLon(_centerLon);
    }

    /// <summary>Esegue <paramref name="draw"/> per ogni copia orizzontale (multipli di 360°) che cade nella vista.</summary>
    private void ForEachCopy(double minLon, double maxLon, Action<double> draw, double marginPx = 60)
    {
        double w = 360 * Scale;
        double x0 = X(minLon), x1 = X(maxLon);
        int kMin = (int)Math.Ceiling((-marginPx - x1) / w);
        int kMax = (int)Math.Floor((Bounds.Width + marginPx - x0) / w);
        for (int k = kMin; k <= kMax; k++) draw(k * w);
    }

    // ---------------------------------------------------------------------------------------
    //  disegno
    // ---------------------------------------------------------------------------------------

    public override void Render(DrawingContext ctx)
    {
        var bounds = new Rect(Bounds.Size);
        ctx.FillRectangle(Bg, bounds);
        if (Bounds.Width < 10 || Bounds.Height < 10) return;
        ClampView();

        UpdateNightMask();
        DrawEarth(ctx);

        DrawGraticule(ctx);
        DrawTrack(ctx);
        DrawFootprints(ctx);
        DrawSunMoon(ctx);
        DrawQth(ctx);
        DrawSatellites(ctx);
    }

    // sfondo già composto (foto del giorno, luci della notte, terminatore) alla misura della mappa:
    // scalare le due foto in alta qualità costa ~130 ms per quadro, e la mappa si ridisegna ogni 500 ms
    // per i satelliti; con lo sfondo pronto la cascata SDR non si ferma più a ogni ridisegno
    private RenderTargetBitmap? _earth;
    private (double W, double H, double Scaling, double Lon, double Lat, double Zoom, (int, int) Mask) _earthKey;

    private void DrawEarth(DrawingContext ctx)
    {
        double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var key = (Bounds.Width, Bounds.Height, scaling, _centerLon, _centerLat, _zoom, _maskKey);
        if (_earth is null || key != _earthKey)
        {
            var px = new PixelSize(Math.Max(1, (int)Math.Ceiling(Bounds.Width * scaling)),
                                   Math.Max(1, (int)Math.Ceiling(Bounds.Height * scaling)));
            if (_earth is null || _earth.PixelSize != px)
            {
                _earth?.Dispose();
                _earth = new RenderTargetBitmap(px, new Vector(96 * scaling, 96 * scaling));
            }
            using (var dc = _earth.CreateDrawingContext())
            using (dc.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            {
                dc.FillRectangle(Bg, new Rect(Bounds.Size));
                double s = Scale;
                double top = Y(90), worldW = 360 * s, worldH = 180 * s;
                var srcDay = new Rect(DayImage.Size);
                var srcNight = new Rect(NightImage.Size);
                // foto del giorno e luci della notte, per ogni copia del mondo
                ForEachCopy(-180, 180, off =>
                {
                    var dest = new Rect(X(-180) + off, top, worldW, worldH);
                    dc.DrawImage(DayImage, srcDay, dest);
                    using (dc.PushOpacityMask(_maskBrush!, dest))
                        dc.DrawImage(NightImage, srcNight, dest);
                }, 0);
            }
            _earthKey = key;
        }
        // 1:1 con i pixel dello schermo: copia senza ricampionare
        using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        {
            // il rettangolo sorgente è in pixel, non in unità logiche: con _earth.Size, su uno schermo
            // ingrandito (150%, 200%) si vedeva solo l'angolo in alto a sinistra dello sfondo
            ctx.DrawImage(_earth, new Rect(0, 0, _earth.PixelSize.Width, _earth.PixelSize.Height), new Rect(_earth.Size));
        }
    }

    private void UpdateNightMask()
    {
        var key = ((int)Math.Round(_sun.LatDeg * 10), (int)Math.Round(_sun.LonDeg * 10));
        if (key == _maskKey && _maskBrush is not null) return;
        _maskKey = key;
        for (int j = 0; j < 360; j++)
        {
            double lat = 90 - (j + 0.5) * 0.5;
            for (int i = 0; i < 720; i++)
            {
                double lon = -180 + (i + 0.5) * 0.5;
                double alt = SunMoon.SunAltitudeAt(lat, lon, _sun);
                // crepuscolo: da +0,5° (giorno) a −12° (notte piena), con raccordo morbido
                double f = Math.Clamp((0.5 - alt) / 12.5, 0, 1);
                f = f * f * (3 - 2 * f);
                int a = (int)(f * 255);
                _maskPixels[j * 720 + i] = a << 24; // nero premoltiplicato: conta solo l'alfa
            }
        }
        using (var fb = _nightMask.Lock())
            Marshal.Copy(_maskPixels, 0, fb.Address, _maskPixels.Length);
        _maskBrush = new ImageBrush(_nightMask) { Stretch = Stretch.Fill };
    }

    private void DrawGraticule(DrawingContext ctx)
    {
        double s = Scale;
        double step = s * 30 < 70 ? 30 : s * 10 < 60 ? 10 : 5;
        double y90 = Y(90), ym90 = Y(-90);
        double lonStart = Math.Floor((_centerLon - Bounds.Width / 2 / s) / step) * step;
        double lonEnd = _centerLon + Bounds.Width / 2 / s;
        for (double lon = lonStart; lon <= lonEnd; lon += step)
        {
            double x = X(lon);
            ctx.DrawLine(GridPen, new Point(x, Math.Max(0, y90)), new Point(x, Math.Min(Bounds.Height, ym90)));
            double l = Geodesy.NormalizeLon(lon);
            string t = l == 0 ? "0°" : Math.Abs(l) == 180 ? "180°" : $"{Math.Abs(l):0}°{(l > 0 ? "E" : "W")}";
            DrawLabel(ctx, t, new Point(x + 3, Math.Max(2, y90 + 2)), 10, White, background: false);
        }
        for (double lat = -90 + step; lat < 90; lat += step)
        {
            double y = Y(lat);
            if (y < 0 || y > Bounds.Height) continue;
            ctx.DrawLine(lat == 0 ? EquatorPen : GridPen, new Point(0, y), new Point(Bounds.Width, y));
            string t = lat == 0 ? "0°" : $"{Math.Abs(lat):0}°{(lat > 0 ? "N" : "S")}";
            DrawLabel(ctx, t, new Point(3, y - 14), 10, White, background: false);
        }
    }

    private StreamGeometry Polyline(GeoPoint[] pts, bool closed)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(P(pts[0]), closed);
        for (int i = 1; i < pts.Length; i++) c.LineTo(P(pts[i]));
        c.EndFigure(closed);
        return g;
    }

    private void DrawPolyline(DrawingContext ctx, GeoPoint[] pts, IPen? pen, IBrush? fill = null, bool closed = false)
    {
        if (pts.Length < 2) return;
        var g = Polyline(pts, closed);
        double min = pts.Min(p => p.LonDeg), max = pts.Max(p => p.LonDeg);
        ForEachCopy(min, max, off =>
        {
            using (ctx.PushTransform(Matrix.CreateTranslation(off, 0)))
                ctx.DrawGeometry(fill, pen, g);
        });
    }

    private void DrawTrack(DrawingContext ctx)
    {
        DrawPolyline(ctx, _trackPast, TrackPastPen);
        DrawPolyline(ctx, _trackFuture, TrackPen);
    }

    private void DrawFootprints(DrawingContext ctx)
    {
        foreach (var sat in _sats)
        {
            if (sat.FootprintKm <= 0) continue;
            if (!sat.Selected && !sat.InView && !ShowAllFootprints) continue;
            var outline = GreatCircle.FootprintOutline(sat.SubPoint, sat.FootprintKm, 144);
            // se il footprint contiene un polo la linea srotolata copre 360°: si chiude lungo il bordo
            double span = outline.Max(p => p.LonDeg) - outline.Min(p => p.LonDeg);
            bool polar = span > 359;
            var pen = sat.Selected ? sat.InView ? FootSelInViewPen : FootSelPen : sat.InView ? FootInViewPen : FootPen;
            if (polar)
            {
                // la chiusura lungo il bordo (salita e discesa alla stessa longitudine) serve solo al
                // riempimento: se si traccia, compare una linea verticale sulla cucitura
                double edge = sat.SubPoint.LatDeg > 0 ? 90 : -90;
                if (sat.Selected)
                {
                    var list = outline.ToList();
                    list.Add(new GeoPoint(edge, outline[^1].LonDeg));
                    list.Add(new GeoPoint(edge, outline[0].LonDeg));
                    DrawPolyline(ctx, list.ToArray(), null, sat.InView ? FootInViewFill : FootFill, closed: true);
                }
                DrawPolyline(ctx, outline, pen);
                continue;
            }
            DrawPolyline(ctx, outline, pen, !sat.Selected ? null : sat.InView ? FootInViewFill : FootFill, closed: true);
        }
    }

    /// <summary>false: solo il selezionato e quelli in vista.</summary>
    public bool ShowAllFootprints { get; set; } = true;

    private void DrawSunMoon(DrawingContext ctx)
    {
        ForEachCopy(_sun.LonDeg, _sun.LonDeg, off =>
        {
            var c = P(_sun) + new Point(off, 0);
            var rayPen = new Pen(Yellow, 1.6);
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4;
                ctx.DrawLine(rayPen, c + new Point(9 * Math.Cos(a), 9 * Math.Sin(a)),
                             c + new Point(13 * Math.Cos(a), 13 * Math.Sin(a)));
            }
            ctx.DrawEllipse(Yellow, null, c, 6.5, 6.5);
        });
        if (_moon is GeoPoint m)
        {
            ForEachCopy(m.LonDeg, m.LonDeg, off =>
            {
                var c = P(m) + new Point(off, 0);
                ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#d8d8d8")), new Pen(Bg, 1), c, 6.5, 6.5);
                ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#30000000")), null, c + new Point(2, -1), 2, 2);
            });
        }
    }

    private void DrawQth(DrawingContext ctx)
    {
        ForEachCopy(_qth.LonDeg, _qth.LonDeg, off =>
        {
            var c = P(_qth) + new Point(off, 0);
            var star = new StreamGeometry();
            using (var g = star.Open())
            {
                for (int i = 0; i < 10; i++)
                {
                    double r = i % 2 == 0 ? 8 : 3.4, a = -Math.PI / 2 + i * Math.PI / 5;
                    var p = c + new Point(r * Math.Cos(a), r * Math.Sin(a));
                    if (i == 0) g.BeginFigure(p, true); else g.LineTo(p);
                }
                g.EndFigure(true);
            }
            ctx.DrawGeometry(Red, new Pen(White, 0.8), star);
            if (_qthLabel.Length > 0)
                DrawLabel(ctx, _qthLabel, c + new Point(10, -8), 12, White);
        });
    }

    private void DrawSatellites(DrawingContext ctx)
    {
        // il selezionato per ultimo, sopra gli altri
        foreach (var sat in _sats.OrderBy(x => x.Selected))
        {
            ForEachCopy(sat.SubPoint.LonDeg, sat.SubPoint.LonDeg, off =>
            {
                var c = P(sat.SubPoint) + new Point(off, 0);
                // il colore dice solo se è in vista; il selezionato si riconosce dall'anello, giallo come la sua traccia
                IBrush color = sat.InView ? Green : Cyan;
                double r = sat.Selected ? 6 : 4.5;
                if (sat.Selected)
                    ctx.DrawEllipse(null, new Pen(Yellow, 1.8), c, r + 5, r + 5);
                ctx.DrawEllipse(sat.Eclipsed ? Bg : color, new Pen(color, 1.8), c, r, r);
                DrawLabel(ctx, sat.Name, c + new Point(r + 6, -9), sat.Selected ? 13 : 11,
                          sat.InView ? Green : sat.Selected ? Yellow : White);
            });
        }
    }

    private void DrawLabel(DrawingContext ctx, string text, Point at, double size, IBrush color, bool background = true)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, color);
        if (background)
            ctx.DrawRectangle(LabelBg, null, new Rect(at.X - 3, at.Y - 1, ft.Width + 6, ft.Height + 2), 3, 3);
        ctx.DrawText(ft, at);
    }

    // ---------------------------------------------------------------------------------------
    //  mouse e tastiera
    // ---------------------------------------------------------------------------------------

    private void ZoomAt(double factor, Point at)
    {
        double s0 = Scale;
        double lon = _centerLon + (at.X - Bounds.Width / 2) / s0;
        double lat = _centerLat - (at.Y - Bounds.Height / 2) / s0;
        _zoom = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
        _fitWorld = _zoom <= MinZoom * 1.0001;
        double s1 = Scale;
        // il punto sotto il cursore resta fermo
        _centerLon = lon - (at.X - Bounds.Width / 2) / s1;
        _centerLat = lat + (at.Y - Bounds.Height / 2) / s1;
        ClampView();
        InvalidateVisual();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        ZoomAt(Math.Pow(1.25, e.Delta.Y), e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        Focus();
        var pt = e.GetCurrentPoint(this);
        if (!pt.Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
        {
            ResetView(_qth.LonDeg);
            e.Handled = true;
            return;
        }
        _pressPos = _lastPos = e.GetPosition(this);
        _dragging = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_pressPos is not Point start) return;
        var pos = e.GetPosition(this);
        if (!_dragging && (Math.Abs(pos.X - start.X) > 3 || Math.Abs(pos.Y - start.Y) > 3))
        {
            _dragging = true;
            Cursor = new Cursor(StandardCursorType.SizeAll);
            UserPanned?.Invoke(this, EventArgs.Empty);
        }
        if (_dragging)
        {
            double s = Scale;
            _centerLon -= (pos.X - _lastPos.X) / s;
            _centerLat += (pos.Y - _lastPos.Y) / s;
            _lastPos = pos;
            ClampView();
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_pressPos is null) return;
        var pos = e.GetPosition(this);
        e.Pointer.Capture(null);
        Cursor = new Cursor(StandardCursorType.Hand);
        if (_dragging)
            ViewChanged?.Invoke(this, EventArgs.Empty);
        else if (HitSatellite(pos) is int id)
            SatelliteClicked?.Invoke(this, id);
        _pressPos = null;
        _dragging = false;
    }

    private int? HitSatellite(Point pos)
    {
        int? best = null;
        double bestD = 14;
        double w = 360 * Scale;
        foreach (var sat in _sats)
        {
            var c = P(sat.SubPoint);
            // distanza orizzontale ridotta al periodo della mappa (copie a ±360°)
            double dx = pos.X - c.X;
            dx -= w * Math.Round(dx / w);
            double d = Math.Sqrt(dx * dx + (pos.Y - c.Y) * (pos.Y - c.Y));
            if (d < bestD) { bestD = d; best = sat.Id; }
        }
        return best;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        double stepDeg = 120 / _zoom / 4;
        switch (e.Key)
        {
            case Key.Left: _centerLon -= stepDeg; break;
            case Key.Right: _centerLon += stepDeg; break;
            case Key.Up: _centerLat += stepDeg / 2; break;
            case Key.Down: _centerLat -= stepDeg / 2; break;
            case Key.Add or Key.OemPlus: ZoomBy(1.25); return;
            case Key.Subtract or Key.OemMinus: ZoomBy(0.8); return;
            default: return;
        }
        UserPanned?.Invoke(this, EventArgs.Empty);
        ClampView();
        InvalidateVisual();
        ViewChanged?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }
}
