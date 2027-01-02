// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia.Media;
using Avalonia.Threading;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

/// <summary>Come si scrive lo stato AMSAT di un satellite, nei Passaggi e nell'elenco dei satelliti.</summary>
public static class AmsatText
{
    public static (string Text, IBrush Brush) Short(AmsatSummary s) => s.Kind switch
    {
        AmsatKind.Heard => ($"✓ {s.Count}", Palette.Green),
        AmsatKind.Telemetry => ($"TLM {s.Count}", Palette.Amber),
        AmsatKind.NotHeard => ($"✕ {s.Count}", Palette.Red),
        _ => ("—", Palette.Dim),
    };

    public static string Tip(AmsatSummary s, int hours, bool localTime, DateTime updatedUtc)
    {
        string At(DateTime u) => (localTime ? u.ToLocalTime() : u).ToString("dd/MM HH:mm");
        string head = s.Kind == AmsatKind.None ? $"Nessuna segnalazione ad AMSAT nelle ultime {hours} ore: non vuol dire che è spento"
            : $"Segnalazioni ad AMSAT nelle ultime {hours} ore\n" + string.Join("\n", s.Modes.Select(m =>
                (m.Mode.Length > 0 ? m.Mode + ": " : "") + string.Join(", ", new[]
                {
                    m.Heard > 0 ? $"sentito {m.Heard}" : "", m.Telemetry > 0 ? $"solo telemetria {m.Telemetry}" : "", m.NotHeard > 0 ? $"non sentito {m.NotHeard}" : "",
                }.Where(x => x.Length > 0)) + $" · l'ultima {At(m.LastUtc)}"));
        return head + $"\nDati: AMSAT, status.amsat.org, scaricati {At(updatedUtc)}";
    }
}

// Stato dei satelliti secondo le segnalazioni ad AMSAT: si scarica ogni mezz'ora, un'unica richiesta per tutti.
public partial class MainWindow
{
    private const int AmsatHours = 24;
    private readonly AmsatStatus _amsat = new(Path.Combine(AppSettings.Folder, "amsat.json"));
    private bool _amsatBusy;
    private DateTime _amsatRetry;

    private void InitAmsat()
    {
        _amsat.Load();
        MatchAmsat();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        timer.Tick += (_, _) => _ = UpdateAmsatAsync();
        timer.Start();
        _ = UpdateAmsatAsync();
    }

    private async Task UpdateAmsatAsync()
    {
        var now = DateTime.UtcNow;
        if (_amsatBusy) return;
        if (!_amsat.Due(now) || now < _amsatRetry) { ShowAmsat(); return; }
        _amsatBusy = true;
        try
        {
            await _amsat.DownloadAsync(_http, $"GroundSat/{(VersionText.Text ?? "").TrimStart('v')} (+https://github.com/azagni/GroundSat)");
            MatchAmsat();
        }
        catch (Exception)
        {
            // senza rete, o servizio occupato: si resta con i dati di prima e si riprova più tardi
            _amsatRetry = DateTime.UtcNow + AmsatStatus.Every;
        }
        finally { _amsatBusy = false; }
    }

    /// <summary>Dopo ogni scaricamento, dei dati AMSAT o del catalogo.</summary>
    private void MatchAmsat()
    {
        _amsat.Match(_catalog.Satellites.Where(s => s.NoradId != TestSatellite.NoradId).Select(s => (s.NoradId, s.Name)));
        ShowAmsat();
    }

    private void ShowAmsat()
    {
        foreach (var r in _allPasses) SetAmsat(r);
    }

    private void SetAmsat(PassRow r)
    {
        var now = DateTime.UtcNow;
        int id = r.Pass.Satellite.NoradId;
        // dati vecchi (PC rimasto senza rete): meglio niente che uno stato di ieri
        if (_amsat.UpdatedUtc is not { } u || now - u > TimeSpan.FromHours(6))
            (r.Amsat, r.AmsatBrush, r.AmsatTip) = ("", Palette.Dim, "Lo stato da status.amsat.org non è ancora stato scaricato: serve la rete");
        else if (id == TestSatellite.NoradId)
            (r.Amsat, r.AmsatBrush, r.AmsatTip) = ("", Palette.Dim, "Non è un satellite vero");
        else
        {
            var s = _amsat.For(id, now, AmsatHours);
            (r.Amsat, r.AmsatBrush) = AmsatText.Short(s);
            r.AmsatTip = AmsatText.Tip(s, AmsatHours, _set.UseLocalTime, u);
        }
    }
}
