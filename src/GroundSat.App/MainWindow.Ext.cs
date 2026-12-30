// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace GroundSat.App;

/// <summary>
/// Scheda Passaggi, tasto EXT: cascata alta almeno il doppio. La linea temporale sparisce, la tabella scende in fondo e la colonna
/// di sinistra si allunga nello spazio liberato; a destra non cambia niente. Nelle altre schede tutto torna com'era.
/// </summary>
public partial class MainWindow
{
    private const double TimelineH = 144, TimelineGap = 8;
    private const double SdrChrome = 56;                     // pannello dell'SDR senza la cascata: comandi e margini

    private bool ExtShown => ExtToggle.IsChecked == true && SdrToggle.IsChecked == true && PassesBody.IsVisible && !_multi;

    private void OnExt(object? sender, RoutedEventArgs e)
    {
        bool on = ExtToggle.IsChecked == true;
        if (on)
        {
            DriftToggle.IsChecked = false;                   // nella tabella bassa il grafico non si leggerebbe
            if (SdrToggle.IsChecked != true) SdrToggle.IsChecked = true;      // apre la cascata
        }
        _set.PassesExt = on;
        ShowExt();
    }

    private void ShowExt()
    {
        bool ext = ExtShown;
        double freed = ext ? TimelineH + TimelineGap : 0;
        TimelineBox.IsVisible = !ext;
        PassesBody.RowDefinitions[3].Height = new GridLength(ext ? 0 : TimelineGap);
        PassesBody.RowDefinitions[4].Height = new GridLength(ext ? 0 : _multi ? 100 : TimelineH);
        BottomPanel.Margin = new Thickness(0, freed, 0, 0);
        LeftColumn.Margin = new Thickness(0, 0, 0, -freed);  // scavalca la riga sotto
        KeepWaterfall();
    }
}
