// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace GroundSat.App.Controls;

/// <summary>
/// Spettro e cascata: in alto la scala delle frequenze, poi lo spettro dell'ultima riga, sotto la cascata
/// (la riga più nuova in alto). Le righe arrivano da qualunque thread con <see cref="PushRow"/> e vengono
/// disegnate a 30 quadri al secondo. Il livello si regola da solo sul rumore (percentile basso).
/// Un clic restituisce la frequenza assoluta con <see cref="Tuned"/>.
/// </summary>
public sealed class WaterfallView : Control
{
    /// <summary>Righe FFT conservate e righe che si vogliono sullo schermo, quale che sia l'altezza.</summary>
    private const int Keep = 1200, Shown = 400;
    private const double ScaleH = 18;
    /// <summary>Fascia sotto la scala per la banda passante del transponder (1 px di stacco sopra e sotto).</summary>
    private const double BandH = 7;
    private static readonly IBrush BandBar = new SolidColorBrush(Color.FromArgb(200, 0x39, 0xff, 0x14));
    private static readonly IBrush BandTrack = new SolidColorBrush(Color.Parse("#141a22"));
    private static readonly IPen BandEdge = new Pen(new SolidColorBrush(Color.FromArgb(90, 0x39, 0xff, 0x14)), 1);
    private static readonly IBrush Face = new SolidColorBrush(Color.Parse("#0d1016"));
    private static readonly IPen Grid = new Pen(new SolidColorBrush(Color.Parse("#1f2a33")), 1);
    private static readonly IPen Tick = new Pen(new SolidColorBrush(Color.Parse("#5f7a8a")), 1);
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8796a5"));
    private static readonly IPen Trace = new Pen(new SolidColorBrush(Color.Parse("#39ff14")), 1.2);
    private static readonly IBrush TraceFill = new SolidColorBrush(Color.FromArgb(40, 0x39, 0xff, 0x14));
    private static readonly IBrush Band = new SolidColorBrush(Color.FromArgb(45, 0xff, 0x95, 0x00));
    private static readonly IPen Marker = new Pen(new SolidColorBrush(Color.Parse("#ff9500")), 1, new DashStyle([3, 3], 0));
    private static readonly Typeface Font = new("Bahnschrift, Segoe UI");
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    internal static readonly uint[] Palette = MakePalette();

    private readonly ConcurrentQueue<float[]> _queue = new();
    private readonly DispatcherTimer _timer;
    // storia: livello dei colori 0…255 per colonna, ad anello; _count è il numero d'ordine della prossima riga
    private readonly byte[][] _hist = new byte[Keep][];
    private readonly bool[] _mark = new bool[Keep];
    private long _count;
    private bool _markNext;
    // Immagine a pixel dello schermo. Una riga riunisce sempre le stesse _group righe FFT, intere: scritta una volta non
    // cambia più e scende di un pixel per volta. (Riducendo l'immagine a ogni quadro una linea sottile appariva e spariva.)
    private uint[] _img = [];
    private int _pw, _ph, _group = 1;
    private long _drawn;                         // gruppi già nell'immagine
    // doppio buffer: si scrive sempre in quello che non è sullo schermo
    private WriteableBitmap? _front, _back;
    private bool _dirty;
    private float[] _last = [];
    private double _floor = double.NaN;
    /// <summary>Centro e semiampiezza (Hz) della banda piatta della sorgente, su cui si misura il rumore; NaN = tutta la riga.</summary>
    public double FlatCenterHz { get; set; }
    public double FlatHz { get; set; } = double.NaN;

    /// <summary>Frequenza assoluta al centro e ampiezza mostrata (Hz).</summary>
    public double CenterHz { get; set; }
    public double SpanHz { get; set; } = 48000;
    /// <summary>Gamma dinamica dei colori sopra il rumore (dB).</summary>
    public double RangeDb { get; set; } = 50;
    /// <summary>
    /// Spostamento del livello del nero (dB) rispetto a quello automatico: positivo, il rumore di fondo si
    /// scurisce; negativo, si schiarisce. Vale per le righe nuove e per lo spettro.
    /// </summary>
    public double FloorOffsetDb { get; set; }
    /// <summary>Scala in kHz relativi al centro (zoom) invece che in MHz assoluti.</summary>
    public bool RelativeScale { get; set; }
    /// <summary>Frequenze audio: scala in Hz, senza la fascia del transponder.</summary>
    public bool AudioScale { get; set; }
    /// <summary>Spettro dell'ultima riga sopra la cascata (spento: solo cascata e scala).</summary>
    public bool ShowSpectrum { get; set; } = true;
    /// <summary>Frequenza assoluta della sintonia e larghezza della banda passante (NaN = nessuna).</summary>
    public double MarkerHz { get; set; } = double.NaN;
    public double MarkerWidthHz { get; set; }
    /// <summary>Centro della banda passante rispetto alla sintonia (USB sopra, LSB sotto).</summary>
    public double MarkerShiftHz { get; set; }
    /// <summary>Estremi assoluti della banda passante del transponder (NaN = nessuno).</summary>
    public double BandLowHz { get; set; } = double.NaN;
    public double BandHighHz { get; set; } = double.NaN;

    /// <summary>Frequenza nominale di un beacon: triangolo giallo con il vertice sul bordo della cascata (NaN = nessuno).</summary>
    public double NominalHz { get; set; } = double.NaN;
    private static readonly IBrush Nominal = new SolidColorBrush(Color.Parse("#ffd600"));

    /// <summary>Downlink ricevuti dei satelliti in vista (Candidati): triangoli verdi, come quello giallo.</summary>
    public IReadOnlyList<double> InViewHz { get; private set; } = [];
    private static readonly IBrush InView = new SolidColorBrush(Color.Parse("#39ff14"));

    public void SetInView(IReadOnlyList<double> hz)
    {
        if (hz.Count == 0 && InViewHz.Count == 0) return;
        InViewHz = hz;
        InvalidateVisual();
    }

    /// <summary>Segno di trasmissione, rosso (NaN = nessuno).</summary>
    public double TxMarkerHz { get; set; } = double.NaN;
    private static readonly IPen TxMarker = new Pen(new SolidColorBrush(Color.Parse("#ff1744")), 2);

    public event Action<double>? Tuned;
    /// <summary>Rotella: +1 verso l'alto, −1 verso il basso, con i tasti premuti.</summary>
    public event Action<int, KeyModifiers>? Wheel;
    /// <summary>
    /// Trascinamento della scala delle frequenze: centro chiesto (Hz) e se il tasto è stato rilasciato. Chi ascolta decide
    /// fin dove si può andare e risponde con <see cref="MoveTo"/>.
    /// </summary>
    public event Action<double, bool>? Panned;
    private double _panX = double.NaN, _panFrom;
    private bool _panning;
    private static readonly Cursor CrossCursor = new(StandardCursorType.Cross), PanCursor = new(StandardCursorType.SizeWestEast);
    /// <summary>Hz fra il centro mostrato e quello della storia, meno di mezza colonna.</summary>
    private double _slip;
    private byte[][]? _panRows;                  // righe com'erano all'inizio del trascinamento, quante e di quanto si è spostato
    private long _panCount;
    private int _panPx;

    /// <summary>Clic con Maiusc o con il tasto destro: frequenza di trasmissione.</summary>
    public event Action<double>? TxTuned;

    public WaterfallView()
    {
        ClipToBounds = true;
        Cursor = CrossCursor;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Drain());
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
        Clear();
    }

    /// <summary>Accoda una linea verde orizzontale (FT4: inizio di un periodo).</summary>
    public void PushMark() => PushRow([]);

    /// <summary>Accoda una riga di spettro (dBFS, da −fs/2 a +fs/2; NaN dove non si riceve). Da qualunque thread.</summary>
    public void PushRow(float[] db)
    {
        _queue.Enqueue(db);
        while (_queue.Count > 8) _queue.TryDequeue(out _);   // UI in ritardo: si perdono righe, non memoria
    }

    public void Clear()
    {
        while (_queue.TryDequeue(out _)) { }
        _count = _drawn = 0;
        _markNext = false;
        Array.Fill(_img, Palette[0]);
        _dirty = true;
        _last = [];
        _floor = double.NaN;
        _slip = 0;
        _panRows = null;
        InvalidateVisual();
    }

    /// <summary>Cambia il centro facendo scorrere anche le righe già disegnate, che restano sulla loro frequenza.</summary>
    public void MoveTo(double centerHz)
    {
        if (centerHz == CenterHz) return;
        Drain();                                               // le righe in coda sono del centro di prima
        _slip += centerHz - CenterHz;
        CenterHz = centerHz;
        if (_count == 0 || _pw == 0) _slip = 0;                // niente da spostare (all'avvio il centro era 0)
        double frac = Math.Clamp(_slip / SpanHz, -1, 1);         // oltre, non resta niente da mostrare
        int px = _pw > 0 ? (int)Math.Round(frac * _pw) : 0;
        if (px != 0)
        {
            _slip = Math.Abs(frac) >= 1 ? 0 : _slip - (double)px / _pw * SpanHz;
            if (_panning && _panRows is null) (_panRows, _panCount, _panPx) = ((byte[][])_hist.Clone(), _count, 0);
            _panPx += px;
            for (long i = Math.Max(0, _count - Keep); i < _count; i++)
            {
                // nel trascinamento si riparte dalle righe com'erano all'inizio: tornando indietro ricompaiono intere
                bool kept = _panRows is not null && i < _panCount;
                byte[] h = kept ? _panRows![i % Keep] : _hist[i % Keep];
                int d = (int)Math.Round((double)(kept ? _panPx : px) * h.Length / _pw);
                var moved = d == 0 ? h : new byte[h.Length];
                if (d != 0 && Math.Abs(d) < h.Length) Array.Copy(h, Math.Max(0, d), moved, Math.Max(0, -d), h.Length - Math.Abs(d));
                _hist[i % Keep] = moved;
            }
            for (int r = 0; r < _ph; r++) DrawGroup(_drawn - 1 - r, r);
            _dirty = true;
        }
        InvalidateVisual();
    }

    private void Drain()
    {
        bool any = false;
        while (_queue.TryDequeue(out var row))
        {
            WriteRow(row);
            any = true;
        }
        if (any) InvalidateVisual();
    }

    private void WriteRow(float[] row)
    {
        int n = row.Length;
        if (n == 0)
        {
            _markNext = true;                                      // colora la riga seguente
            return;
        }
        // una colonna per pixel; con più righe FFT per colonna si tiene il massimo, così le portanti strette non spariscono
        int cols = _pw > 0 ? _pw : 1024;
        var v = new float[cols];
        for (int c = 0; c < cols; c++)
        {
            int a = (int)((long)c * n / cols), b = Math.Max(a + 1, (int)((long)(c + 1) * n / cols));
            float m = row[a];
            for (int i = a + 1; i < b; i++) if (row[i] > m) m = row[i];
            v[c] = m;
        }
        // rumore: 20° percentile della riga, media lenta (il livello non "respira" con i segnali)
        // (le colonne fuori dalla banda ricevuta, NaN, non contano e restano nere)
        var tmp = Array.FindAll(v, x => !float.IsNaN(x));
        // e nemmeno quelle dove taglia il filtro della sorgente: il livello si aggancerebbe al buio, saturando il resto
        if (!double.IsNaN(FlatHz))
        {
            double left = CenterHz - SpanHz / 2;
            var flat = v.Where((x, c) => !float.IsNaN(x) && Math.Abs(left + (c + 0.5) / cols * SpanHz - FlatCenterHz) <= FlatHz).ToArray();
            if (flat.Length >= cols / 20) tmp = flat;
        }
        if (tmp.Length < cols / 20) tmp = [double.IsNaN(_floor) ? 0 : (float)_floor];
        Array.Sort(tmp);
        // audio di una radio: il filtro SSB svuota i bordi e il 20° percentile cadrebbe sul suo fianco; si usa la mediana
        double p = tmp[AudioScale ? tmp.Length / 2 : tmp.Length / 5];
        // salto grande (la radio muta mentre trasmette, volume cambiato): il livello segue subito
        bool jump = double.IsNaN(_floor) || AudioScale && Math.Abs(p - _floor) > 12;
        _floor = jump ? p : 0.97 * _floor + 0.03 * p;
        // il rumore sta sempre al 12% della scala, così con poco contrasto non diventa un tappeto chiaro
        double lo = _floor - 0.12 * RangeDb + FloorOffsetDb, k = (Palette.Length - 1) / RangeDb;
        var line = new byte[cols];
        for (int c = 0; c < cols; c++) line[c] = float.IsNaN(v[c]) ? (byte)0 : (byte)Math.Clamp((v[c] - lo) * k, 0, Palette.Length - 1);
        int at = (int)(_count % Keep);
        (_hist[at], _mark[at]) = (line, _markNext);
        _markNext = false;
        _count++;
        _last = row;
        AddGroups();
    }

    /// <summary>Aggiunge in cima all'immagine i gruppi di righe completi, spostando in giù il resto di pixel interi.</summary>
    private void AddGroups()
    {
        if (_ph == 0) return;
        long full = _count / _group;
        int add = (int)Math.Min(full - _drawn, _ph);
        if (add <= 0) return;
        if (add < _ph) Array.Copy(_img, 0, _img, add * _pw, (_ph - add) * _pw);
        for (int r = 0; r < add; r++) DrawGroup(full - 1 - r, r);
        _drawn = full;
        _dirty = true;
    }

    private void DrawGroup(long g, int y)
    {
        var dst = _img.AsSpan(y * _pw, _pw);
        long first = g * _group;
        if (first < 0 || first < _count - Keep) { dst.Fill(Palette[0]); return; }
        Span<int> sum = stackalloc int[Math.Min(_pw, 8192)];
        sum.Clear();
        bool mark = false;
        for (long i = first; i < first + _group; i++)
        {
            byte[] h = _hist[i % Keep];
            mark |= _mark[i % Keep];
            if (h.Length == _pw) for (int c = 0; c < sum.Length; c++) sum[c] += h[c];
            else for (int c = 0; c < sum.Length; c++) sum[c] += h[(int)((long)c * h.Length / _pw)];
        }
        if (mark) { dst.Fill(0xff39ff14u); return; }
        for (int c = 0; c < sum.Length; c++) dst[c] = Palette[sum[c] / _group];
    }

    /// <summary>Immagine della misura giusta in pixel dello schermo; se cambia si ricompone dalla storia.</summary>
    private void SizeImage(int pw, int ph)
    {
        if (pw == _pw && ph == _ph) return;
        (_pw, _ph) = (pw, ph);
        _group = Math.Max(1, (int)Math.Round(Shown / (double)ph));
        _img = new uint[pw * ph];
        _drawn = _count / _group;
        for (int r = 0; r < ph; r++) DrawGroup(_drawn - 1 - r, r);
        _front?.Dispose();
        _back?.Dispose();
        _front = _back = null;
        _dirty = true;
    }

    /// <summary>Copia l'immagine nel buffer nascosto e scambia i due.</summary>
    private WriteableBitmap Present()
    {
        if (!_dirty && _front is not null) return _front;
        var b = _back ?? new WriteableBitmap(new PixelSize(_pw, _ph), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var fb = b.Lock())
            for (int y = 0; y < _ph; y++)
                Marshal.Copy((int[])(object)_img, y * _pw, fb.Address + y * fb.RowBytes, _pw);
        (_back, _front) = (_front, b);
        _dirty = false;
        return b;
    }

    private double XOf(double hz, double w) => (hz - (CenterHz - SpanHz / 2)) / SpanHz * w;

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 20 || h < 40) return;
        double specH = ShowSpectrum ? Math.Round((h - ScaleH - BandH) * 0.32) : 0;
        double bandH = AudioScale ? 0 : BandH;
        double wfY = ScaleH + bandH + specH, wfH = h - wfY;
        ctx.FillRectangle(Face, new Rect(0, 0, w, h));

        // ---- scala delle frequenze (zoom: tacche sugli scostamenti dal centro, non sui valori assoluti)
        if (CenterHz > 0)
        {
            double step = NiceStep(SpanHz / Math.Max(2, w / (AudioScale ? 50 : 90)));
            double origin = RelativeScale ? CenterHz : 0;
            double first = Math.Ceiling((CenterHz - SpanHz / 2 - origin) / step) * step + origin;
            for (double f = first; f <= CenterHz + SpanHz / 2; f += step)
            {
                double x = Math.Round(XOf(f, w)) + 0.5;
                ctx.DrawLine(Tick, new Point(x, ScaleH - 4), new Point(x, ScaleH));
                ctx.DrawLine(Grid, new Point(x, ScaleH), new Point(x, wfY));
                double rel = Math.Round((f - CenterHz) / step) * step;
                string s = AudioScale ? f.ToString("0", It) : RelativeScale
                    ? (rel / 1000).ToString("+0.#;−0.#;0", It)
                    : ScaleText(f, step);
                var ft = new FormattedText(s, It, FlowDirection.LeftToRight, Font, 10, Dim);
                double tx = Math.Clamp(x - ft.Width / 2, 1, w - ft.Width - 1);
                ctx.DrawText(ft, new Point(tx, (ScaleH - 4 - ft.Height) / 2));
            }
        }

        // ---- spettro: livelli a 10 dB, stessa scala della cascata
        if (ShowSpectrum && !double.IsNaN(_floor))
        {
            double lo = _floor - 0.12 * RangeDb + FloorOffsetDb, hi = lo + RangeDb + 12;
            for (double d = Math.Ceiling(lo / 10) * 10; d < hi; d += 10)
            {
                double y = Math.Round(wfY - (d - lo) / (hi - lo) * specH) + 0.5;
                ctx.DrawLine(Grid, new Point(0, y), new Point(w, y));
                var ft = new FormattedText(d.ToString("0", It), It, FlowDirection.LeftToRight, Font, 9, Dim);
                if (y - ft.Height > ScaleH && y < wfY - 6) ctx.DrawText(ft, new Point(2, y - ft.Height));
            }
            if (_last.Length > 0)
            {
                int n = _last.Length, cols = (int)Math.Max(2, w);
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(new Point(0, wfY), true);
                    for (int c = 0; c < cols; c++)
                    {
                        int a = (int)((long)c * n / cols), b = Math.Max(a + 1, (int)((long)(c + 1) * n / cols));
                        float m = _last[a];
                        for (int i = a + 1; i < b; i++) if (_last[i] > m) m = _last[i];
                        if (float.IsNaN(m)) m = (float)lo;
                        double y = wfY - Math.Clamp((m - lo) / (hi - lo), 0, 1) * specH;
                        g.LineTo(new Point(c * w / (cols - 1), Math.Max(ScaleH, y)));
                    }
                    g.LineTo(new Point(w, wfY));
                    g.EndFigure(true);
                }
                ctx.DrawGeometry(TraceFill, null, geo);
                ctx.DrawGeometry(null, Trace, geo);
            }
        }

        // ---- cascata: riga più nuova in alto, un pixel dell'immagine per ogni pixel dello schermo
        double sc = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        int pw = Math.Clamp((int)Math.Round(w * sc), 1, 8192), ph = Math.Max(1, (int)Math.Floor(wfH * sc));
        SizeImage(pw, ph);
        using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            ctx.DrawImage(Present(), new Rect(0, 0, pw, ph), new Rect(0, wfY, pw / sc, ph / sc));
        ctx.DrawLine(Tick, new Point(0, wfY + 0.5), new Point(w, wfY + 0.5));

        // ---- banda passante del transponder: barra sotto la scala e bordi tenui sulla cascata
        if (!AudioScale) ctx.FillRectangle(BandTrack, new Rect(0, ScaleH + 1, w, BandH - 2));
        if (!double.IsNaN(BandLowHz) && !double.IsNaN(BandHighHz))
        {
            double x0 = XOf(BandLowHz, w), x1 = XOf(BandHighHz, w);
            double a = Math.Clamp(Math.Min(x0, x1), 0, w), b = Math.Clamp(Math.Max(x0, x1), 0, w);
            if (b - a >= 1) ctx.FillRectangle(BandBar, new Rect(a, ScaleH + 1, b - a, BandH - 2));
            foreach (double x in new[] { x0, x1 })
                if (x >= 0 && x <= w)
                    ctx.DrawLine(BandEdge, new Point(Math.Round(x) + 0.5, ScaleH + BandH), new Point(Math.Round(x) + 0.5, h));
        }

        foreach (double hz in InViewHz) Triangle(ctx, InView, hz, w, wfY);
        if (!double.IsNaN(NominalHz)) Triangle(ctx, Nominal, NominalHz, w, wfY);      // sopra ai verdi

        if (!double.IsNaN(TxMarkerHz))
        {
            // staffa larga quanto il segnale, in cima alla cascata
            double x0 = Math.Round(XOf(TxMarkerHz, w)), x1 = Math.Round(XOf(TxMarkerHz + Math.Max(0, 2 * MarkerShiftHz), w)), y = ScaleH + 1;
            ctx.DrawLine(TxMarker, new Point(x0 - 1, y + 1), new Point(x1 + 1, y + 1));
            ctx.DrawLine(TxMarker, new Point(x0, y), new Point(x0, y + 9));
            ctx.DrawLine(TxMarker, new Point(x1, y), new Point(x1, y + 9));
        }

        // ---- sintonia: banda passante e linea
        if (!double.IsNaN(MarkerHz))
        {
            double x = XOf(MarkerHz, w);
            if (MarkerWidthHz > 0)
            {
                double bw = Math.Max(2, MarkerWidthHz / SpanHz * w);
                double bx = XOf(MarkerHz + MarkerShiftHz, w);
                ctx.FillRectangle(Band, new Rect(bx - bw / 2, ScaleH, bw, h - ScaleH));
            }
            ctx.DrawLine(Marker, new Point(Math.Round(x) + 0.5, ScaleH), new Point(Math.Round(x) + 0.5, h));
        }
    }

    /// <summary>Triangolo con il vertice sul bordo superiore della cascata.</summary>
    private void Triangle(DrawingContext ctx, IBrush brush, double hz, double w, double y)
    {
        double x = XOf(hz, w);
        if (!(x >= 0 && x <= w)) return;
        x = Math.Round(x) + 0.5;
        var tri = new StreamGeometry();
        using (var g = tri.Open())
        {
            g.BeginFigure(new Point(x, y), true);
            g.LineTo(new Point(x - 6, y - 9));
            g.LineTo(new Point(x + 6, y - 9));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(brush, null, tri);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var b = e.GetCurrentPoint(this).Properties;
        if (Bounds.Width < 20) return;
        double hz = CenterHz - SpanHz / 2 + e.GetPosition(this).X / Bounds.Width * SpanHz;
        if (OnScale(e) && b.IsLeftButtonPressed)
        {
            (_panX, _panFrom, _panning) = (e.GetPosition(this).X, CenterHz, false);
            e.Pointer.Capture(this);
            return;
        }
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (TxTuned is { } tx && (b.IsRightButtonPressed || b.IsLeftButtonPressed && shift)) tx(hz);
        else if (b.IsLeftButtonPressed) Tuned?.Invoke(hz);
    }

    private bool OnScale(PointerEventArgs e) => Panned is not null && e.GetPosition(this).Y < ScaleH + BandH;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        double x = e.GetPosition(this).X;
        if (double.IsNaN(_panX))
        {
            Cursor = OnScale(e) ? PanCursor : CrossCursor;
            return;
        }
        if (!_panning && Math.Abs(x - _panX) < 4) return;
        if (!_panning) _panRows = null;
        _panning = true;
        Panned?.Invoke(PanTarget(x), false);
    }

    /// <summary>La frequenza presa con il mouse resta sotto il mouse: verso destra compaiono quelle più basse.</summary>
    private double PanTarget(double x) => _panFrom - (x - _panX) / Bounds.Width * SpanHz;

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (double.IsNaN(_panX)) return;
        double x = e.GetPosition(this).X;
        bool moved = _panning;
        double to = PanTarget(x);
        _panX = double.NaN;
        e.Pointer.Capture(null);
        if (moved) Panned?.Invoke(to, true);
        else Tuned?.Invoke(CenterHz - SpanHz / 2 + x / Bounds.Width * SpanHz);      // un clic semplice sintonizza, come sulla cascata
        _panning = false;
        _panRows = null;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (double.IsNaN(_panX)) return;
        bool moved = _panning;
        _panX = double.NaN;
        if (moved) Panned?.Invoke(CenterHz, true);
        _panning = false;
        _panRows = null;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        double d = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;      // Maiusc+rotella: Avalonia la rende orizzontale
        if (Wheel is not { } w || d == 0) return;
        w(Math.Sign(d), e.KeyModifiers);
        e.Handled = true;
    }

    /// <summary>Frequenza in MHz con i decimali che servono al passo della scala.</summary>
    internal static string ScaleText(double f, double step) =>
        (f / 1e6).ToString(step % 100_000 == 0 ? "0.0" : step % 10_000 == 0 ? "0.00" : step % 1_000 == 0 ? "0.000" : "0.0000", It);

    internal static double NiceStep(double raw)
    {
        double p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (double m in new[] { 1, 2, 2.5, 5, 10 }) if (m * p >= raw) return m * p;
        return 10 * p;
    }

    /// <summary>Nero → blu → ciano → verde → giallo → rosso → bianco, 256 livelli, BGRA.</summary>
    private static uint[] MakePalette()
    {
        (double t, byte r, byte g, byte b)[] stops =
        [
            (0.00, 0x0d, 0x10, 0x16), (0.20, 0x08, 0x20, 0x70), (0.40, 0x00, 0x80, 0xd0),
            (0.55, 0x20, 0xd0, 0x80), (0.70, 0xe0, 0xe0, 0x20), (0.85, 0xff, 0x60, 0x10), (1.00, 0xff, 0xff, 0xff),
        ];
        var p = new uint[256];
        for (int i = 0; i < 256; i++)
        {
            double t = i / 255.0;
            int s = 0;
            while (s < stops.Length - 2 && t > stops[s + 1].t) s++;
            var (t0, r0, g0, b0) = stops[s];
            var (t1, r1, g1, b1) = stops[s + 1];
            double u = (t - t0) / (t1 - t0);
            byte L(byte x, byte y) => (byte)Math.Round(x + (y - x) * u);
            p[i] = 0xff000000u | (uint)L(r0, r1) << 16 | (uint)L(g0, g1) << 8 | L(b0, b1);
        }
        return p;
    }
}
