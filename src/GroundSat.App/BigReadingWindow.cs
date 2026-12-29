// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace GroundSat.App;

/// <summary>Che cosa mostrare nella finestra grande.</summary>
/// <param name="Title">Che cosa fare adesso.</param>
/// <param name="Number">Il numero, grande quanto lo schermo permette.</param>
/// <param name="Fill">Quanto si è vicini al massimo (0…1); NaN senza barra.</param>
/// <param name="AtPeak">Sul massimo: il fondo diventa verde.</param>
/// <param name="Confirm">Testo del tasto; vuoto = niente tasto.</param>
public sealed record BigReading(string Title, string Number, IBrush Color, string Detail, double Fill, bool AtPeak, string Confirm, bool CanConfirm);

/// <summary>
/// Lettura a schermo intero, da vedere a qualche metro di distanza mentre si muove la parabola. I tasti sono grandi perché si
/// possano toccare con le dita; Invio conferma, Esc chiude.
/// </summary>
public sealed class BigReadingWindow : Window
{
    private static readonly IBrush Plain = new SolidColorBrush(Color.Parse("#050608"));
    private static readonly IBrush Peak = new SolidColorBrush(Color.Parse("#0b4a12"));
    private static readonly IBrush Track = new SolidColorBrush(Color.Parse("#26323c"));

    private readonly TextBlock _title = new() { FontSize = 44, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Palette.Text };
    private readonly TextBlock _number = new() { FontSize = 100, FontWeight = FontWeight.Bold, FontFeatures = FontFeatureCollection.Parse("+tnum"), TextAlignment = TextAlignment.Center };
    private readonly TextBlock _detail = new() { FontSize = 44, FontFeatures = FontFeatureCollection.Parse("+tnum"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Palette.Text };
    private readonly Border _fill = new() { Background = Palette.Green, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border _bar;
    private readonly Button _confirm, _close;

    public event Action? Confirmed;

    public BigReadingWindow()
    {
        Title = "GroundSat · lettura";
        WindowState = WindowState.FullScreen;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Plain;

        _bar = new Border { Height = 34, CornerRadius = new CornerRadius(12), Background = Track, Child = _fill, Margin = new Thickness(40, 6) };
        _confirm = Pill("CONFERMA", true);
        _close = Pill("CHIUDI", false);
        _confirm.Click += (_, _) => Confirmed?.Invoke();
        _close.Click += (_, _) => Close();
        var buttons = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("3*,16,*"), Margin = new Thickness(40, 10, 40, 24) };
        Grid.SetColumn(_close, 2);
        buttons.Children.Add(_confirm);
        buttons.Children.Add(_close);

        var root = new Grid { RowDefinitions = RowDefinitions.Parse("Auto,*,Auto,Auto,Auto") };
        _title.Margin = new Thickness(24, 20, 24, 0);
        _detail.Margin = new Thickness(24, 0, 24, 4);
        // il riquadro trasparente tiene la larghezza: la grandezza delle cifre non cambia da una lettura all'altra
        var box = new Viewbox { Stretch = Stretch.Uniform, Margin = new Thickness(24, 0), Child = new Panel { MinWidth = 300, Children = { _number } } };
        Control[] rows = [_title, box, _bar, _detail, buttons];
        for (int i = 0; i < rows.Length; i++)
        {
            Grid.SetRow(rows[i], i);
            root.Children.Add(rows[i]);
        }
        Content = root;
    }

    private static Button Pill(string text, bool green) => new()
    {
        Content = text, FontSize = 34, FontWeight = FontWeight.Bold, Height = 92, CornerRadius = new CornerRadius(46),
        HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
        VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(3), Focusable = false,
        Background = green ? Peak : Plain, BorderBrush = green ? Palette.Green : Palette.Dim, Foreground = Palette.Text,
    };

    public void Update(BigReading r)
    {
        _title.Text = r.Title;
        _number.Text = r.Number;
        _number.Foreground = r.Color;
        _detail.Text = r.Detail;
        Background = r.AtPeak ? Peak : Plain;
        _bar.IsVisible = double.IsFinite(r.Fill);
        if (_bar.IsVisible) _fill.Width = Math.Max(0, _bar.Bounds.Width * Math.Clamp(r.Fill, 0, 1));
        _confirm.IsVisible = r.Confirm.Length > 0;
        _confirm.Content = r.Confirm;
        _confirm.IsEnabled = r.CanConfirm;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else if (e.Key is Key.Enter or Key.Space && _confirm is { IsVisible: true, IsEnabled: true }) Confirmed?.Invoke();
        else { base.OnKeyDown(e); return; }
        e.Handled = true;
    }
}
