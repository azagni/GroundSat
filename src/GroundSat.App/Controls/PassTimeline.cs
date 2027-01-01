// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace GroundSat.App.Controls;

/// <summary>Un passaggio da disegnare: elevazione campionata nel tempo (UTC).</summary>
public sealed record TimelinePass(int Id, string Name, DateTime Aos, DateTime Los, DateTime Tca, double MaxElDeg,
                                  (DateTime T, double El)[] Points, IReadOnlyList<(DateTime From, DateTime To)> Shadow);

/// <summary>
/// Linea temporale dei passaggi: ogni passaggio è una "collina" con l'elevazione nel tempo e il nome
/// al culmine (idea di SkyRoof). Rotella: intervallo mostrato; trascinamento: scorre nel tempo;
/// doppio clic: torna all'ora attuale; clic su un passaggio: lo seleziona.
/// </summary>
public sealed class PassTimeline : Control
{
    private const double AxisH = 20;   // asse dei tempi in basso
    private const double ScaleW = 30;  // scala delle elevazioni a sinistra
    private const double TopPad = 1;   // i 90° sul bordo superiore
    private static readonly TimeSpan DefaultSpan = TimeSpan.FromHours(2);
    private static readonly TimeSpan LongPass = TimeSpan.FromHours(3);

    private static readonly IBrush SkyTop = new SolidColorBrush(Color.Parse("#16263a"));
    private static readonly IBrush SkyBottom = new SolidColorBrush(Color.Parse("#0d1016"));
    private static readonly IBrush AxisBg = new SolidColorBrush(Color.Parse("#111318"));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.Parse("#2a3a45")), 1);
    private static readonly IPen TickPen = new Pen(new SolidColorBrush(Color.Parse("#5f7a8a")), 1);
    private static readonly IPen NowPen = new Pen(new SolidColorBrush(Color.Parse("#39ff14")), 1);
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8796a5"));
    private static readonly IBrush Text = new SolidColorBrush(Color.Parse("#e8e8e8"));
    private static readonly IBrush Night = new SolidColorBrush(Color.FromArgb(185, 5, 7, 11));
    private static readonly Typeface Face = new("Bahnschrift, Segoe UI");

    /// <summary>Colori dei satelliti: vivaci e distinguibili sul fondo scuro.</summary>
    private static readonly Color[] Colors =
    [
        Color.Parse("#ff5252"), Color.Parse("#ffb74d"), Color.Parse("#ffee58"), Color.Parse("#9ccc65"),
        Color.Parse("#39ff14"), Color.Parse("#26c6da"), Color.Parse("#00d9ff"), Color.Parse("#7986cb"),
        Color.Parse("#ba68c8"), Color.Parse("#f06292"), Color.Parse("#a1887f"), Color.Parse("#e0e0e0"),
    ];

    private IReadOnlyList<TimelinePass> _passes = [];
    private DateTime _now = DateTime.UtcNow;
    private int _selectedId = -1;
    private bool _local;

    private TimeSpan _span = DefaultSpan;
    private DateTime? _start;           // null: segue l'ora attuale
    private Point? _press;
    private Point _last;
    private bool _dragging;

    public event EventHandler<TimelinePass>? PassClicked;

    public PassTimeline()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public void SetData(IReadOnlyList<TimelinePass> passes, DateTime nowUtc, int selectedId, bool localTime)
    {
        _passes = passes;
        _now = nowUtc;
        _selectedId = selectedId;
        _local = localTime;
        InvalidateVisual();
    }

    /// <summary>Inizio della finestra: un decimo dell'intervallo prima di adesso, se non spostata a mano.</summary>
    private DateTime Start => _start ?? _now - _span / 10;

    private double PlotW => Math.Max(1, Bounds.Width - ScaleW);
    private double PlotH => Math.Max(1, Bounds.Height - AxisH - TopPad);

    private double X(DateTime t) => ScaleW + (t - Start).TotalSeconds / _span.TotalSeconds * PlotW;
    private double Y(double el) => TopPad + (1 - Math.Clamp(el, 0, 90) / 90) * PlotH;

    private static Color ColorFor(int id) => Colors[(id % Colors.Length + Colors.Length) % Colors.Length];

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 50 || h < 50) return;
        var plot = new Rect(ScaleW, 0, PlotW, h - AxisH);

        // cielo: sfumatura dal blu notte al fondo dei pannelli
        var sky = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(((SolidColorBrush)SkyTop).Color, 0), new GradientStop(((SolidColorBrush)SkyBottom).Color, 1) },
        };
        ctx.FillRectangle(sky, plot);
        ctx.FillRectangle(AxisBg, new Rect(0, h - AxisH, w, AxisH));

        // scala delle elevazioni
        foreach (double el in new[] { 0.0, 30, 60, 90 })
        {
            double y = Y(el);
            ctx.DrawLine(GridPen, new Point(ScaleW, y), new Point(w, y));
            var ft = Ft($"{el:0}°", 10, Dim);
            double ty = el >= 90 ? y : el <= 0 ? y - ft.Height : y - ft.Height / 2;
            ctx.DrawText(ft, new Point(ScaleW - ft.Width - 5, ty));
        }

        DrawTimeAxis(ctx, w, h);

        // colline: sotto a tutte le fasce lunghe (geostazionari), poi le altre, il selezionato sopra
        var labels = new List<Rect>();
        using (ctx.PushClip(plot))
        {
            foreach (var p in _passes.OrderBy(p => p.Los - p.Aos < LongPass).ThenBy(p => p.Id == _selectedId).ThenBy(p => p.Aos))
            {
                if (p.Los < Start || p.Aos > Start + _span || p.Points.Length < 2) continue;
                DrawHill(ctx, p);
            }
            // etichette in ordine di tempo, sollevate se si sovrappongono
            foreach (var p in _passes.OrderBy(p => p.Tca))
            {
                if (p.Tca < Start - _span / 20 || p.Tca > Start + _span * 1.05) continue;
                DrawHillLabel(ctx, p, labels);
            }

            double xn = X(_now);
            ctx.DrawLine(NowPen, new Point(xn, 0), new Point(xn, h - AxisH));
        }
    }

    private void DrawHill(DrawingContext ctx, TimelinePass p)
    {
        var c = ColorFor(p.Id);
        bool sel = p.Id == _selectedId;
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.BeginFigure(new Point(X(p.Points[0].T), Y(0)), true);
            foreach (var (t, el) in p.Points) gc.LineTo(new Point(X(t), Y(el)));
            gc.LineTo(new Point(X(p.Points[^1].T), Y(0)));
            gc.EndFigure(true);
        }
        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb((byte)(sel ? 150 : 110), c.R, c.G, c.B), 0),
                new GradientStop(Color.FromArgb(25, c.R, c.G, c.B), 1),
            },
        };
        ctx.DrawGeometry(fill, new Pen(new SolidColorBrush(c), sel ? 1.3 : 0.8), g);
        // in ombra della Terra: la collina si scurisce
        foreach (var (from, to) in p.Shadow)
        {
            double x1 = X(from), x2 = X(to);
            if (x2 <= ScaleW || x1 >= Bounds.Width) continue;
            using (ctx.PushClip(new Rect(x1, 0, Math.Max(0, x2 - x1), Bounds.Height))) ctx.DrawGeometry(Night, null, g);
        }
    }

    private void DrawHillLabel(DrawingContext ctx, TimelinePass p, List<Rect> placed)
    {
        bool sel = p.Id == _selectedId;
        var ft = Ft(p.Name, sel ? 12 : 11, sel ? new SolidColorBrush(ColorFor(p.Id)) : Text);
        double x = X(p.Tca) - ft.Width / 2;
        double y = Y(p.MaxElDeg) - ft.Height - 2;
        if (y < 0) y = Y(p.MaxElDeg) + 3;
        var r = new Rect(x - 2, y, ft.Width + 4, ft.Height);
        // se tocca un'etichetta già messa la si alza (o, in cima, la si abbassa sotto il culmine)
        for (int k = 0; k < 6 && placed.Any(q => q.Intersects(r)); k++)
        {
            double ny = r.Y - ft.Height;
            if (ny < 0) ny = Y(p.MaxElDeg) + 2 + k * ft.Height;
            r = r.WithY(ny);
        }
        placed.Add(r);
        ctx.DrawText(ft, new Point(r.X + 2, r.Y));
    }

    private void DrawTimeAxis(DrawingContext ctx, double w, double h)
    {
        // passo delle tacche: circa ogni 90 px
        double minutesPerPx = _span.TotalMinutes / PlotW;
        int[] steps = [5, 10, 15, 20, 30, 60, 120, 180, 360];
        int step = steps.FirstOrDefault(s => s / minutesPerPx >= 90, 720);
        // in basso a destra: giorno e riferimento orario (le ore che ci finirebbero sotto si saltano)
        var day = Ft(Disp(Start + _span / 2).ToString("ddd dd/MM", CultureInfo.GetCultureInfo("it-IT")) +
                     (_local ? " · ora locale" : " · UTC"), 10, Dim);
        double dayX = w - day.Width - 6;
        DateTime startDisp = Disp(Start);
        var first = new DateTime(startDisp.Year, startDisp.Month, startDisp.Day, startDisp.Hour, 0, 0);
        while (first < startDisp) first = first.AddMinutes(step);
        // allineamento al passo (per i passi multipli dell'ora)
        if (step >= 60) while (first.Hour % (step / 60) != 0) first = first.AddMinutes(60);
        for (var td = first; td <= Disp(Start + _span); td = td.AddMinutes(step))
        {
            double x = ScaleW + (td - startDisp).TotalSeconds / _span.TotalSeconds * PlotW;
            ctx.DrawLine(TickPen, new Point(x, h - AxisH), new Point(x, h - AxisH + 3));
            ctx.DrawLine(GridPen, new Point(x, 0), new Point(x, h - AxisH));
            var ft = Ft(td.ToString(td.Hour == 0 && td.Minute == 0 ? "dd/MM" : "HH:mm", CultureInfo.InvariantCulture), 11, Text);
            if (x + ft.Width / 2 < dayX - 6) ctx.DrawText(ft, new Point(x - ft.Width / 2, h - AxisH + 3));
        }
        ctx.DrawText(day, new Point(dayX, h - AxisH + 4));
    }

    private DateTime Disp(DateTime utc) => _local ? utc.ToLocalTime() : utc;

    private static FormattedText Ft(string t, double size, IBrush b) =>
        new(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, b);

    // ---------------------------------------------------------------------------------------
    //  mouse
    // ---------------------------------------------------------------------------------------

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        // l'istante sotto il cursore resta fermo
        double x = e.GetPosition(this).X;
        DateTime at = Start + TimeSpan.FromSeconds((x - ScaleW) / PlotW * _span.TotalSeconds);
        double f = Math.Pow(0.8, e.Delta.Y);
        var span = TimeSpan.FromMinutes(Math.Clamp(_span.TotalMinutes * f, 30, 24 * 60));
        double frac = (x - ScaleW) / PlotW;
        _start = at - span * frac;
        _span = span;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
        {
            _start = null;
            _span = DefaultSpan;
            InvalidateVisual();
            return;
        }
        _press = _last = e.GetPosition(this);
        _dragging = false;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_press is not Point p0) return;
        var pos = e.GetPosition(this);
        if (!_dragging && Math.Abs(pos.X - p0.X) > 3) _dragging = true;
        if (!_dragging) return;
        _start = Start - TimeSpan.FromSeconds((pos.X - _last.X) / PlotW * _span.TotalSeconds);
        _last = pos;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_press is null) return;
        e.Pointer.Capture(null);
        if (!_dragging && HitPass(e.GetPosition(this)) is { } hit) PassClicked?.Invoke(this, hit);
        _press = null;
        _dragging = false;
    }

    /// <summary>
    /// Il passaggio sotto il punto: fra le colline che lo contengono la più bassa (quella più alta si può cliccare
    /// sopra di essa), altrimenti la più vicina entro l'altezza dell'etichetta.
    /// </summary>
    private TimelinePass? HitPass(Point pos)
    {
        DateTime t = Start + TimeSpan.FromSeconds((pos.X - ScaleW) / PlotW * _span.TotalSeconds);
        TimelinePass? best = null, near = null;
        double nearest = 18;
        foreach (var p in _passes)
        {
            if (t < p.Aos || t > p.Los) continue;
            double el = p.Points.MinBy(q => Math.Abs((q.T - t).TotalSeconds)).El;
            if (pos.Y > Y(0)) continue;
            double above = Y(el) - pos.Y;      // sopra il profilo: positivo
            if (above <= 0) { if (best is null || p.MaxElDeg < best.MaxElDeg) best = p; }
            else if (above <= nearest) { nearest = above; near = p; }
        }
        // sull'etichetta di una collina bassa si è già dentro una fascia lunga: vince la collina
        return best is null || near is not null && best.Los - best.Aos >= LongPass ? near ?? best : best;
    }
}
