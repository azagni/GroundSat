// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later
// Termini aggiuntivi, sezione 7(b) e 7(c) della licenza: vedi NOTICE.md / Additional terms: see NOTICE.md

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using GroundSat.Core.Tracking;

namespace GroundSat.App.Controls;

/// <summary>
/// Linee verticali dei downlink ricevuti, con l'asse di frequenza della cascata SDR: verde in vista, giallo entro 10 minuti,
/// blu entro un'ora. I nomi si dispongono su più righe; se non c'è posto restano quelli dei satelliti più vicini nel
/// tempo, e gli altri si leggono fermandosi con il mouse. Un clic sceglie il satellite.
/// </summary>
public sealed class BandWatchView : Control
{
    private const double ScaleH = 15, RowH = 14;
    private const double Reach = 5;                      // px dalla linea entro cui il mouse la prende
    private static readonly Color[] Colors = [Color.Parse("#39ff14"), Color.Parse("#ffd600"), Color.Parse("#4d9dff")];
    private static readonly IBrush[] Brushes = Colors.Select(c => (IBrush)new SolidColorBrush(c)).ToArray();
    private static readonly IPen[] Pens = Colors.Select((c, i) => (IPen)new Pen(new SolidColorBrush(c, i == 2 ? 0.55 : 0.9), 1)).ToArray();
    private static readonly IPen[] SelPens = Brushes.Select(b => (IPen)new Pen(b, 3)).ToArray();
    private static readonly IBrush[] Bands = Colors.Select(c => (IBrush)new SolidColorBrush(c, 0.10)).ToArray();
    private static readonly IBrush Face = new SolidColorBrush(Color.Parse("#0d1016"));
    private static readonly IBrush LabelFace = new SolidColorBrush(Color.Parse("#0d1016"), 0.85);
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8796a5"));
    private static readonly IBrush White = new SolidColorBrush(Color.Parse("#e8e8e8"));
    private static readonly IPen Grid = new Pen(new SolidColorBrush(Color.Parse("#1f2a33")), 1);
    private static readonly IPen Tick = new Pen(new SolidColorBrush(Color.Parse("#5f7a8a")), 1);
    private static readonly Typeface Font = new("Bahnschrift, Segoe UI");
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    private IReadOnlyList<BandSignal> _signals = [];
    private DateTime _now;
    private int _selected = -1;
    private bool _local;
    private double _center = 435e6, _span = 10e6, _x0, _w;
    private static readonly Cursor Hand = new(StandardCursorType.Hand);
    private Point? _mouse;
    private (int Sat, string Tx) _tip = (-1, "");
    private readonly List<(Rect Box, BandSignal Signal)> _labels = [];

    public static IBrush BrushOf(Arrival a) => Brushes[(int)a];

    public double LowHz => _center - _span / 2;
    public double HighHz => _center + _span / 2;

    public event Action<BandSignal>? Picked;

    public BandWatchView()
    {
        ClipToBounds = true;
        ToolTip.SetServiceEnabled(this, false);           // il testo cambia con la linea: si apre e si chiude da qui
    }

    /// <summary>Stesso asse della cascata; <paramref name="x0"/> e <paramref name="width"/>: dove sta, in coordinate di questo controllo.</summary>
    public void SetAxis(double centerHz, double spanHz, double x0, double width)
    {
        if (spanHz <= 0 || (centerHz, spanHz, x0, width) == (_center, _span, _x0, _w)) return;
        (_center, _span, _x0, _w) = (centerHz, spanHz, x0, width);
        InvalidateVisual();
    }

    public void SetData(IReadOnlyList<BandSignal> signals, DateTime nowUtc, int selectedId, bool localTime)
    {
        (_signals, _now, _selected, _local) = (signals, nowUtc, selectedId, localTime);
        ShowTip();
        InvalidateVisual();
    }

    private double X(double hz) => _x0 + (hz - LowHz) / _span * _w;
    private bool Shown(BandSignal s) => s.HighHz >= LowHz && s.LowHz <= HighHz;
    /// <summary>Linea di un transponder: al centro della banda, o della parte che si vede.</summary>
    private double LineHz(BandSignal s) => (Math.Max(s.LowHz, LowHz) + Math.Min(s.HighHz, HighHz)) / 2;
    private double LineX(BandSignal s) => X(LineHz(s));
    /// <summary>Frequenze delle linee verdi mostrate, per i triangoli sulla cascata.</summary>
    public IReadOnlyList<double> InViewHz => _signals.Where(s => s.Arrival == Arrival.InView && Shown(s)).Select(LineHz).ToList();

    private static FormattedText Ft(string t, double size, IBrush b) => new(t, It, FlowDirection.LeftToRight, Font, size, b);

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        _labels.Clear();
        if (w < 20 || h < 30 || _w < 20) return;
        double plot = h - ScaleH;
        ctx.FillRectangle(Face, new Rect(0, 0, w, h));

        // scala, con le stesse tacche della cascata
        double step = WaterfallView.NiceStep(_span / Math.Max(2, _w / 90));
        for (double f = Math.Ceiling(LowHz / step) * step; f <= HighHz; f += step)
        {
            double x = Math.Round(X(f)) + 0.5;
            ctx.DrawLine(Grid, new Point(x, 0), new Point(x, plot));
            ctx.DrawLine(Tick, new Point(x, plot), new Point(x, plot + 3));
            var ft = Ft(WaterfallView.ScaleText(f, step), 10, Dim);
            ctx.DrawText(ft, new Point(Math.Clamp(x - ft.Width / 2, 1, w - ft.Width - 1), h - ft.Height));
        }

        var shown = _signals.Where(Shown).ToList();
        // i più vicini nel tempo sopra gli altri; il selezionato sopra tutti
        foreach (var s in shown.AsEnumerable().Reverse().OrderBy(s => s.Satellite.NoradId == _selected))
        {
            int a = (int)s.Arrival;
            if (s.HighHz > s.LowHz) ctx.FillRectangle(Bands[a], new Rect(X(s.LowHz), 0, Math.Max(1, X(s.HighHz) - X(s.LowHz)), plot));
            double x = Math.Round(LineX(s)) + 0.5;
            ctx.DrawLine(s.Satellite.NoradId == _selected ? SelPens[a] : Pens[a], new Point(x, 0), new Point(x, plot));
        }

        // quanti restano fuori dalla finestra, da una parte e dall'altra
        int below = _signals.Where(s => s.HighHz < LowHz).DistinctBy(s => s.Satellite.NoradId).Count();
        int above = _signals.Where(s => s.LowHz > HighHz).DistinctBy(s => s.Satellite.NoradId).Count();
        var edges = new List<Rect>();
        Edge(ctx, edges, below > 0 ? $"◂ {below}" : "", false, w, plot);
        Edge(ctx, edges, above > 0 ? $"{above} ▸" : "", true, w, plot);

        // nomi: dall'alto, il selezionato per primo e poi in ordine di arrivo; prima un nome a testa, poi le altre linee
        int rows = Math.Max(1, (int)(plot / RowH));
        var named = new HashSet<int>();
        foreach (var s in shown.OrderByDescending(s => s.Satellite.NoradId == _selected).ToLookup(s => named.Add(s.Satellite.NoradId))
                     .OrderByDescending(g => g.Key).SelectMany(g => g))
        {
            bool sel = s.Satellite.NoradId == _selected;
            var ft = Ft(s.Satellite.Name, 11, sel ? White : Brushes[(int)s.Arrival]);
            double x = Math.Round(LineX(s)), tw = Math.Ceiling(ft.Width) + 6;
            double left = x + 2 + tw <= w ? x + 2 : x - 1 - tw;
            for (int r = 0; r < rows; r++)
            {
                var box = new Rect(left, r * RowH, tw, RowH);
                if (_labels.Any(l => l.Box.Intersects(box)) || edges.Any(e => e.Intersects(box))) continue;
                _labels.Add((box, s));
                ctx.FillRectangle(LabelFace, box);
                ctx.DrawText(ft, new Point(left + 3, r * RowH + (RowH - ft.Height) / 2));
                break;
            }
        }

        if (shown.Count == 0)
        {
            var ft = Ft(_signals.Count == 0 ? "Nessun satellite entro un'ora nelle bande scelte." : "Nessun satellite in questo tratto di frequenze.", 12, Dim);
            ctx.DrawText(ft, new Point((w - ft.Width) / 2, (plot - ft.Height) / 2));
        }
    }

    private static void Edge(DrawingContext ctx, List<Rect> edges, string text, bool right, double w, double plot)
    {
        if (text.Length == 0) return;
        var ft = Ft(text, 11, White);
        var box = new Rect(right ? w - ft.Width - 8 : 0, plot - RowH - 2, ft.Width + 8, RowH + 2);
        edges.Add(box);
        ctx.FillRectangle(LabelFace, box);
        ctx.DrawText(ft, new Point(box.X + 4, box.Y + (box.Height - ft.Height) / 2));
    }

    // ---- mouse

    /// <summary>I segnali sotto il puntatore, il migliore per primo: il nome su cui si è, poi le linee più vicine.</summary>
    private List<BandSignal> Under(Point p)
    {
        var hit = _labels.Where(l => l.Box.Contains(p)).Select(l => l.Signal).Take(1).ToList();
        if (hit.Count == 0)
            hit = _signals.Where(s => Shown(s) && Math.Abs(LineX(s) - p.X) <= Reach)
                .OrderBy(s => Math.Round(Math.Abs(LineX(s) - p.X) / 2)).ThenBy(s => s.Arrival).ToList();
        return hit;
    }

    private void ShowTip()
    {
        var hit = _mouse is { } p ? Under(p) : [];
        Cursor = hit.Count > 0 ? Hand : Cursor.Default;
        var key = hit.Count > 0 ? (hit[0].Satellite.NoradId, hit[0].Tx.Uuid) : (-1, "");
        if (key != _tip) ToolTip.SetIsOpen(this, false);  // un'altra linea: si riapre accanto al puntatore
        _tip = key;
        if (hit.Count == 0) return;
        ToolTip.SetTip(this, string.Join("\n\n", hit.Take(5).Select(Describe)) + (hit.Count > 5 ? $"\n\ne altri {hit.Count - 5}" : ""));
        ToolTip.SetIsOpen(this, true);
    }

    private string Describe(BandSignal s)
    {
        string Mhz(double hz) => (hz / 1e6).ToString("#,0.0000", It);
        string Clock(DateTime u) => (_local ? u.ToLocalTime() : u).ToString("HH:mm:ss");
        string when = s.Arrival == Arrival.InView ? $"in vista fino alle {Clock(s.Pass.Los)}"
            : $"arriva fra {Math.Ceiling((s.Pass.Aos - _now).TotalMinutes):0} min, alle {Clock(s.Pass.Aos)}";
        string freq = s.HighHz > s.LowHz ? $"{Mhz(s.LowHz)}–{Mhz(s.HighHz)} MHz" : $"{Mhz(s.LowHz)} MHz";
        return $"{s.Satellite.Name} · {when} · max {s.Pass.MaxElDeg:0}°\n{freq} con il Doppler{(s.Arrival == Arrival.InView ? "" : " dell'AOS")}\n{s.Tx.Label}";
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _mouse = e.GetPosition(this);
        ShowTip();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _mouse = null;
        ShowTip();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && Under(e.GetPosition(this)) is [var s, ..]) Picked?.Invoke(s);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && !IsVisible) { _mouse = null; ShowTip(); }
    }
}
