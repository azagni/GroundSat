// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia.Interactivity;
using GroundSat.Core.Measure;

namespace GroundSat.App;

/// <summary>Finestra grande della scheda Misure: si apre da sola quando c'è da cercare il massimo, o con il tasto GRANDE.</summary>
public partial class MainWindow
{
    private BigReadingWindow? _big;
    private int _bigStep = -1;                                   // passo per cui è già stata aperta: chiusa a mano, non si riapre

    private void OnBig(object? sender, RoutedEventArgs e) => OpenBig();

    private void OpenBig()
    {
        if (_big is not null || _noise is null) return;
        var w = new BigReadingWindow();
        _big = w;
        w.Confirmed += () => OnGuideConfirm(null, new RoutedEventArgs());
        w.Closed += (_, _) => { if (_big == w) _big = null; };
        w.Show(this);
        UpdateBig();
    }

    private void CloseBig()
    {
        _big?.Close();
        _big = null;
        _bigStep = -1;
    }

    /// <summary>A ogni lettura, dieci volte al secondo.</summary>
    private void UpdateBig()
    {
        if (_guide is { State: GuideState.Waiting, Target: NoiseTarget.Source } s && _bigStep != s.Step)
        {
            _bigStep = s.Step;
            OpenBig();                                           // UpdateBig si ripete da lì
        }
        if (_big is not { } w) return;
        bool has = _noiseTrace.HasLevel;
        int trend = _noiseTrace.Trend;
        double below = _noiseTrace.MaxDb - _noiseTrace.LevelDb;
        // «sul massimo»: per la Luna, che vale pochi decimi, la soglia è più stretta
        bool moon = _guide is not null && GuideMoon;
        double near = moon ? 0.03 : 0.1, scale = moon ? 0.3 : 3;
        bool risen = has && _noiseTrace.MaxDb - _noiseTrace.ZeroDb > 3 * near;
        string number = !has ? "…" : Signed(_noiseTrace.DeltaDb, 2);
        var color = trend > 0 ? Palette.Green : trend < 0 ? Palette.Red : Palette.Text;
        string arrow = trend > 0 ? "▲ sale" : trend < 0 ? "▼ scende" : "fermo";
        string peak = !has ? _level is not null ? "regolo il livello dell'SDR…" : "imparo la forma della banda…"
            : $"{arrow} · massimo {Signed(_noiseTrace.MaxDb - _noiseTrace.ZeroDb, 2)} · mancano {Math.Max(0, below).ToString("0.00", It)} dB";
        double fill = has ? 1 - below / scale : 0;

        if (_guide is not { } g)
        {
            w.Update(new("NOISE METER", number, color, peak, fill, risen && below <= near, "", false));
            return;
        }
        if (g.State == GuideState.Measuring)
        {
            w.Update(new("NON TOCCARE LA PARABOLA", $"{Math.Ceiling(g.LeftS):0} s", Palette.Amber, "misuro…", double.NaN, false, "", false));
            return;
        }
        var body = BodyNow(GuideMoon);
        var cold = ColdNow();
        string unsteady = g.Unsteady ? "Il livello si è mosso: forse era da ripetere. " : "";
        w.Update(g.Target switch
        {
            NoiseTarget.Source => new(GuideMoon ? "CERCA IL MASSIMO SULLA LUNA" : "CERCA IL MASSIMO SUL SOLE", number, color, peak, fill, risen && below <= near, "CONFERMA", has),
            NoiseTarget.Cold => new("PUNTA IL CIELO FREDDO", number, color, $"{unsteady}{AzEl(cold.Az, cold.El)}", double.NaN, false, "CONFERMA", has),
            NoiseTarget.Ground => new("PUNTA LA TERRA", number, color, unsteady + "prato, bosco o muro vicino", double.NaN, false, "CONFERMA", has),
            _ => new("STACCA LA IF (facoltativo)", number, color, "o CHIUDI, e poi SALTA", double.NaN, false, "CONFERMA", has),
        });
    }
}
