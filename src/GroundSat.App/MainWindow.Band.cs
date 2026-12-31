// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia.Interactivity;
using GroundSat.Core.Sdr;

namespace GroundSat.App;

/// <summary>
/// Scheda Auto, FINESTRA: MISURA BANDA. Una dozzina di secondi con l'SDR fermo, al guadagno di lavoro e poi al minimo; da lì la banda
/// utile (<see cref="UsableBand"/>), che vale per quella sorgente a quella velocità finché non si rifà.
/// </summary>
public partial class MainWindow
{
    private bool _bandTest;
    private string _bandNote = "";

    private string BandKey => $"{_set.SdrSource}@{(int)AutoRate}";

    /// <summary>L'Airspy R2 è già misurato a queste velocità: <see cref="GroundSat.Core.Tracking.FixedWindow.Usable"/>.</summary>
    private bool BandKnown => _set.SdrSource == "Airspy" && AutoRate is 2.5e6 or 10e6;

    private (double Below, double Above)? MeasuredBand() =>
        !BandKnown && _set.SdrUsable.TryGetValue(BandKey, out var u) && u is [> 0.05 and <= 0.45, > 0.05 and <= 0.45] ? (u[0], u[1]) : null;

    private void ShowBand()
    {
        string Mhz(double hz) => (hz / 1e6).ToString("0.00", It);
        var (below, above) = MeasuredBand() ?? GroundSat.Core.Tracking.FixedWindow.Usable(AutoRate);
        string width = $"Banda utile: {Mhz((below + above) * AutoRate)} MHz";
        AutoUsableText.Text = _bandNote.Length > 0 ? _bandNote
            : MeasuredBand() is not null ? $"{width}, misurata: da −{Mhz(below * AutoRate)} a +{Mhz(above * AutoRate)} dal centro"
            : BandKnown ? $"{width}, già misurata" : $"{width}, prudente: non è ancora misurata";
        AutoBandTest.IsVisible = !BandKnown && _set.SdrSource != "Sim";
        AutoBandTest.IsEnabled = !_bandTest;
    }

    private async void OnBandTest(object? sender, RoutedEventArgs e)
    {
        if (_bandTest) return;
        if (AutoBusy() is { } why) { Note("Non adesso: " + why); return; }
        _bandTest = true;                                    // da qui nessun altro prende o sposta l'SDR
        SdrReceiver? rx = null;
        string key = "", result;
        try
        {
            EndAuto("misura della banda");
            if (_sdr is null)
            {
                if (SdrToggle.IsChecked != true) SdrToggle.IsChecked = true;
                if (_sdr is null) StartSdr();
            }
            rx = _sdr ?? throw new InvalidOperationException(StatusText.Text is { Length: > 0 } s ? s : "l'SDR non parte");
            key = BandKey;
            rx.Source.SetCenter(_autoWindow?.CentreHz ?? 436_500_000);
            rx.Wide.RequestSize(8192);
            Note("Misuro il rumore dell'antenna… (1 di 2)");
            var noise = await Listen(rx, _set.SdrGain);
            Note("Misuro il fondo della chiavetta… (2 di 2)");
            var floor = await Listen(rx, 0);
            if (UsableBand.Evaluate(noise, floor) is { } u)
            {
                _set.SdrUsable[key] = [u.Below, u.Above];
                result = _set.Save() is string err ? "Misura fatta ma non salvata: " + err : "";
            }
            else result = $"Rumore troppo vicino al fondo con RF {_set.SdrGain}: collega l'antenna o alza RF, e ripeti";
        }
        catch (Exception ex) { result = "Misura non riuscita: " + ex.Message; }
        finally
        {
            try { if (rx is not null && _sdr == rx) rx.Source.SetGain(_set.SdrGain); }
            catch (Exception ex) { StatusText.Text = "SDR: " + ex.Message; }
            _bandTest = false;
        }
        _sdrNominal = double.NaN;                            // il centro si ricalcola
        _sdrRetuned = DateTime.UtcNow;
        Waterfall.Clear();
        _autoDone.Clear();                                   // i passaggi interrotti riprendono
        AutoChanged();
        Tick();
        OnAutoWindowOpened(null, EventArgs.Empty);
        Note(result);
        if (result.Length == 0) StatusText.Text = AutoUsableText.Text;

        void Note(string text)
        {
            _bandNote = text;
            ShowBand();
        }
    }

    /// <summary>Profilo medio di cinque secondi, dopo che il guadagno si è assestato.</summary>
    private async Task<double[]> Listen(SdrReceiver rx, int gain)
    {
        rx.Source.SetGain(gain);
        await Task.Delay(1000);
        var band = new UsableBand();
        rx.Wide.Row += band.Add;
        try { await Task.Delay(5000); }
        finally { rx.Wide.Row -= band.Add; }
        if (_sdr != rx) throw new InvalidOperationException("l'SDR è stato fermato");
        if (band.Rows < 40) throw new InvalidOperationException("dall'SDR non arrivano campioni: stacca e riattacca la chiavetta");
        return band.Profile();
    }
}
