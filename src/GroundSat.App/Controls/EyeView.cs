// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GroundSat.App.Controls;

/// <summary>
/// Diagramma a occhio del decoder: l'uscita del decisore sovrapposta bit per bit, con l'istante di
/// lettura del clock al centro (linea tratteggiata). Occhio aperto = bit leggibili; chiuso = rumore.
/// Si disegnano due periodi di bit, come all'oscilloscopio.
/// </summary>
public sealed class EyeView : Control
{
    private static readonly IBrush Face = new SolidColorBrush(Color.Parse("#0d1016"));
    private static readonly IPen Frame = new Pen(new SolidColorBrush(Color.Parse("#3a4a55")), 1);
    private static readonly IPen Mid = new Pen(new SolidColorBrush(Color.Parse("#3a4a55")), 1, new DashStyle([3, 3], 0));
    private static readonly IPen Trace = new Pen(new SolidColorBrush(Color.Parse("#6039ff14")), 1);
    private static readonly IPen TraceIdle = new Pen(new SolidColorBrush(Color.Parse("#408796a5")), 1);

    private float[] _v = [], _p = [];
    private bool _locked, _scope;

    /// <summary>Valori del decisore e fase del clock (0…1, lettura a 0) dal più vecchio; <paramref name="locked"/>: tracce verdi.</summary>
    public void SetData(float[] value, float[] phase, bool locked)
    {
        _v = value;
        _p = phase;
        _locked = locked;
        _scope = false;
        InvalidateVisual();
    }

    /// <summary>
    /// Modo oscilloscopio (decoder CW): l'inviluppo nel tempo da sinistra (più vecchio) a destra, con la soglia
    /// sulla linea orizzontale.
    /// </summary>
    public void SetScope(float[] value, bool locked)
    {
        _v = value;
        _p = new float[value.Length];
        for (int i = 0; i < _p.Length; i++) _p[i] = (float)i / Math.Max(1, _p.Length - 1);
        _locked = locked;
        _scope = true;
        InvalidateVisual();
    }

    public void Clear() => SetData([], [], false);

    public override void Render(DrawingContext ctx)
    {
        var r = new Rect(Bounds.Size);
        // all'avvio, prima dell'impaginazione, può essere grande zero; un errore qui chiuderebbe il programma
        if (r.Width < 20 || r.Height < 20) return;
        ctx.DrawRectangle(Face, Frame, r.Deflate(0.5), 4, 4);
        double w = r.Width, h = r.Height, cy = h / 2;
        if (!_scope) ctx.DrawLine(Mid, new Point(w / 2, 3), new Point(w / 2, h - 3));
        ctx.DrawLine(Mid, new Point(3, cy), new Point(w - 3, cy));
        int n = Math.Min(_v.Length, _p.Length);
        if (n < 2) return;

        // scala: 95° percentile di |v| a 40% dell'altezza
        var abs = new float[n];
        for (int i = 0; i < n; i++) abs[i] = MathF.Abs(_v[i]);
        Array.Sort(abs);
        double scale = Math.Max(1e-6, abs[(int)(0.95 * (n - 1))]) / (0.4 * h);

        // ascissa: due bit, lettura a 1/4 e 3/4... si usa la fase spostata di mezzo bit, così la lettura
        // (fase 0) cade al centro; ogni bit si disegna due volte, a sinistra e a destra (t e t+1)
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            for (int copy = 0; copy < (_scope ? 1 : 2); copy++)
            {
                bool open = false;
                double lastX = 0;
                for (int i = 0; i < n; i++)
                {
                    double ph = _p[i] + 0.5;
                    if (ph >= 1) ph -= 1;
                    double x = _scope ? _p[i] * w : (ph + copy) / 2 * w;
                    double y = cy - _v[i] / scale;
                    y = Math.Clamp(y, 1, h - 1);
                    if (!open || x < lastX)
                    {
                        if (open) g.EndFigure(false);
                        g.BeginFigure(new Point(x, y), false);
                        open = true;
                    }
                    else g.LineTo(new Point(x, y));
                    lastX = x;
                }
                if (open) g.EndFigure(false);
            }
        }
        using (ctx.PushClip(r.Deflate(1)))
            ctx.DrawGeometry(null, _locked ? Trace : TraceIdle, geo);
    }
}
