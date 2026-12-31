// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Tracking;

namespace GroundSat.App;

/// <summary>
/// Scheda Candidati, esplorazione: l'SDR sta fermo sulla banda del filtro, con cascata e nomi sullo stesso asse, e non insegue il
/// satellite selezionato. Sotto è TERRA, con la vista larga della banda. Finisce scegliendo un candidato, spegnendo TERRA o tornando
/// ai Passaggi; frequenza di TERRA e Span di prima si rimettono a posto.
/// </summary>
public partial class MainWindow
{
    private bool _explore;                                   // esplorazione in corso
    private bool _exploreOn;                                 // voluta: parte appena l'SDR è libero
    private bool _picked;                                    // in Candidati è stato scelto un satellite: si segue quello
    private (bool Terra, double Hz) _beforeExplore;
    private int? _followSpan;                                // Span da rimettere tornando ai Passaggi
    private double _exploreHz = double.NaN;                  // ultima frequenza ascoltata esplorando

    /// <summary>Le schede che decidono: Candidati esplora; Passaggi, Auto e Misure no; le altre lasciano com'è.</summary>
    private void ExploreTab(int tab)
    {
        if (tab == 4) _exploreOn = !_picked;
        else if (tab is 0 or 5 or 6)
        {
            _exploreOn = _picked = false;
            if (_followSpan is int span)
            {
                _followSpan = null;
                SetSpan(span);
            }
        }
    }

    private List<DownlinkBand> ExploreBands() =>
        DownlinkBand.All.Where(b => b.LowHz < 1e9 && (_set.PassBands.Count == 0 || _set.PassBands.Contains(b.Code))).ToList();

    private bool CanExplore() =>
        _sdr is not null && SdrPanel.IsVisible && !_set.AutoListen && _auto is null && _autoRun is null && _replay is null && _rec is null
        && _noise is null && !_idOn && ExploreBands().Count > 0;

    /// <summary>A ogni giro: comincia, finisce o cambia banda quando si può. Una registrazione in corso non si disturba.</summary>
    private void SyncExplore()
    {
        if (_explore)
        {
            if (_replay is not null || _rec is not null || _auto is not null) return;
            if (!_exploreOn || _set.AutoListen) EndExplore();
            else if (_multi && _set.PassBands.Count > 0 && ExploreBands() is { Count: > 0 } bands && !bands.Any(b => b.Holds(_set.SdrTerraHz)))
                SetTerraHz(ExploreStart(null), true);        // il filtro è cambiato
        }
        else if (_exploreOn && _multi && CanExplore())
        {
            BeginExplore();
            SetTerra(true);
        }
    }

    /// <summary>Da dove si comincia: il satellite selezionato se sta nel filtro, poi l'ultima esplorazione, poi dove ce ne sono di più.</summary>
    private double ExploreStart(double? satHz)
    {
        var bands = ExploreBands();
        foreach (double hz in new[] { satHz ?? double.NaN, _exploreHz })
            if (bands.Any(b => b.InView(hz))) return Math.Round(hz / 10) * 10;
        return (bands.FirstOrDefault(b => b.Code == "UHF") ?? bands[0]).HomeHz;
    }

    /// <summary>Prepara TERRA; la accende chi chiama.</summary>
    private void BeginExplore()
    {
        double hz = ExploreStart(_set.SdrTerra ? _set.SdrTerraHz : ChosenTargetNow()?.RxHz);
        _beforeExplore = (_set.SdrTerra, _set.SdrTerraHz);
        _explore = true;                                     // da qui i giri annidati non ripassano
        _sdrRetuned = DateTime.UtcNow;                       // una sola risintonia, quando tutto è a posto
        _set.SdrTerraHz = hz;
        _panNominal = null;
        _followSpan ??= _set.SdrSpanIndex;
        SetSpan((int)SdrSpanSlider.Maximum);
    }

    private void EndExplore()
    {
        ForgetExplore();
        SetTerra(_beforeExplore.Terra);
    }

    private void ForgetExplore()
    {
        _explore = false;
        _exploreHz = _set.SdrTerraHz;
        _set.SdrTerraHz = _beforeExplore.Hz;
        _panNominal = null;
    }

    /// <summary>TERRA premuto a mano, o spento scegliendo un satellite: decide fra banda e satellite.</summary>
    private void ExploreTerra(bool on)
    {
        if (_replay is not null) return;
        if (!on && _explore)
        {
            _picked = true;
            _exploreOn = false;
            ForgetExplore();
        }
        else if (on && _multi && !_explore && CanExplore())
        {
            _picked = false;
            _exploreOn = true;
            BeginExplore();
        }
    }

    /// <summary>Alla chiusura si salvano le impostazioni dell'operatore, non quelle dell'esplorazione.</summary>
    private void CloseExplore()
    {
        if (_explore) (_set.SdrTerra, _set.SdrTerraHz) = _beforeExplore;
        if (_followSpan is int span) _set.SdrSpanIndex = span;
    }

    private void SetSpan(int index)
    {
        _set.SdrSpanIndex = index;
        FitSpans();
        ShowSpan();
        Waterfall.Clear();
    }
}
