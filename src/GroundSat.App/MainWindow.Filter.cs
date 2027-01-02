// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

/// <summary>Filtro dei passaggi per banda di downlink (tasto FILTRA della scheda Passaggi).</summary>
public partial class MainWindow
{
    private readonly List<(DownlinkBand Band, ToggleButton Button, TextBlock Count)> _bandRows = [];
    private bool _bandUpdating;
    private int _passCount;

    private bool PassFiltered => DownlinkBand.All.Any(b => _set.PassBands.Contains(b.Code));

    private readonly List<PassRow> _allPasses = [];            // tutti quelli calcolati; in tabella ci va _passRows
    private HashSet<int> _passIds = [];
    private int _passShownId = -1;

    /// <summary>SOLO SEL.: la tabella segue il satellite selezionato, la linea temporale resta con tutti.</summary>
    private void OnPassOnly(object? sender, RoutedEventArgs e)
    {
        _set.PassOnlySelected = PassOnlyToggle.IsChecked == true;
        _passShownId = -1;
        if (!_set.PassOnlySelected) FillPassRows();
        UpdatePasses(Now);
    }

    private void FillPassRows()
    {
        int id = _passShownId = _set.SelectedId;
        _updatingLists = true;
        _passRows.Clear();
        foreach (var r in _allPasses)
            if (_set.PassOnlySelected ? r.Pass.Satellite.NoradId == id : !r.Extra) _passRows.Add(r);
        _updatingLists = false;
        _passCount = _passRows.Count;
        FitPassesCaption();
        PassesEmpty.Text = _set.PassOnlySelected ? $"Nessun passaggio di {Selected?.Name} nelle 24 ore."
            : "Nessun passaggio nelle 24 ore dei preferiti che trasmettono nelle bande scelte.";
        PassesEmpty.IsVisible = _passCount == 0 && (PassFiltered || _set.PassOnlySelected);
        foreach (var r in _passRows) { r.Update(Now, id, PassesTight); SetAmsat(r); }
    }

    private void InitPassFilter()
    {
        PassOnlyToggle.IsChecked = _set.PassOnlySelected;
        foreach (var b in DownlinkBand.All)
        {
            var toggle = new ToggleButton { Content = b.Code, Width = 72, HorizontalContentAlignment = HorizontalAlignment.Center };
            toggle.Classes.Add("pill");
            toggle.Classes.Add("small");
            toggle.IsCheckedChanged += (_, _) => OnPassBand(b, toggle.IsChecked == true);
            var range = new TextBlock { Text = b.Range, Margin = new Thickness(12, 0, 0, 0) };
            var count = new TextBlock { HorizontalAlignment = HorizontalAlignment.Right };
            range.Classes.Add("label");
            count.Classes.Add("label");
            Grid.SetColumn(range, 1);
            Grid.SetColumn(count, 2);
            BandRows.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("72,*,76"), Children = { toggle, range, count } });
            _bandRows.Add((b, toggle, count));
        }
        ShowPassFilter();
    }

    private void OnFilterOpened(object? sender, EventArgs e)
    {
        FilterNote.Text = _multi ? "Satelliti del catalogo in vista o in arrivo entro un'ora con un trasmettitore attivo nella banda. Nessuna banda: tutti."
            : "Preferiti con almeno un trasmettitore attivo in una delle bande scelte. Nessuna banda: tutti.";
        var fav = _set.Favorites.Where(id => _catalog.Find(id) is not null).Distinct().ToList();
        foreach (var (band, _, count) in _bandRows)
        {
            int n = _multi ? WatchCount(band.Code) : fav.Count(id => DownlinkBand.Passes([band.Code], _tx.ForSatellite(id)));
            count.Text = n == 1 ? "1 satellite" : $"{n} satelliti";
        }
    }

    private void OnPassBand(DownlinkBand b, bool on)
    {
        if (_bandUpdating) return;
        _set.PassBands.RemoveAll(c => c == b.Code);
        if (on) _set.PassBands.Add(b.Code);
        PassFilterChanged();
    }

    private void OnFilterAll(object? sender, RoutedEventArgs e)
    {
        _set.PassBands.Clear();
        PassFilterChanged();
    }

    private void OnFilterClose(object? sender, RoutedEventArgs e) => FilterButton.Flyout?.Hide();

    private void PassFilterChanged()
    {
        ShowPassFilter();
        _passesDirty = true;
        UpdatePasses(Now);
        UpdateMulti(Now);
    }

    private void ShowPassFilter()
    {
        _bandUpdating = true;
        foreach (var (band, button, _) in _bandRows) button.IsChecked = _set.PassBands.Contains(band.Code);
        _bandUpdating = false;
        FilterButton.Classes.Set("on", PassFiltered);
    }

    /// <summary>
    /// Contatore accanto a FILTRA: per intero se ci sta, altrimenti il solo numero, altrimenti niente. Senza il grafico
    /// DRIFT aperto non deve finire sull'intestazione «Stato» della tabella.
    /// </summary>
    private void FitPassesCaption()
    {
        if (_multi) return;
        const double buttons = 60 + 6 + 60 + 6 + 48 + 12;
        double free = DriftBox.IsVisible ? _driftWidth - buttons
            : PassesBody.Bounds.Width - buttons - (PassesTight ? 584 : 762) - 44;
        PassStateHead.IsVisible = !PassesBody.Classes.Contains("narrow") && (DriftBox.IsVisible || free >= 0);     // se no finirebbe sotto i tasti
        string n = _passCount == 1 ? "1 passaggio" : $"{_passCount} passaggi";
        string bands = string.Join(" ", DownlinkBand.All.Where(b => _set.PassBands.Contains(b.Code)).Select(b => b.Code));
        string full = bands.Length > 0 && !_set.PassOnlySelected ? $"{n} · {bands}" : $"{n} · orari {(_set.UseLocalTime ? "locali" : "UTC")}";
        PassesCaption.IsVisible = true;
        foreach (string text in new[] { full, n })
        {
            PassesCaption.Text = text;
            PassesCaption.Measure(Size.Infinity);
            if (PassesCaption.DesiredSize.Width <= free) return;
        }
        PassesCaption.IsVisible = false;
    }
}
