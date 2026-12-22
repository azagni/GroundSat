// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using GroundSat.Core.Apps;

namespace GroundSat.App;

/// <summary>
/// Programmi esterni (Impostazioni › App): compaiono nel selettore della scheda Decoder come
/// «Esterno · nome» e il tasto APRI li avvia. Se il programma aperto da GroundSat è ancora in
/// esecuzione, APRI ne porta avanti la finestra invece di aprirne un'altra copia.
/// </summary>
public partial class MainWindow
{
    private readonly Process?[] _appProcs = new Process?[AppButton.Count];

    private static bool IsRunning(Process? p)
    {
        try { return p is not null && !p.HasExited; }
        catch (Exception) { return false; }
    }

    private async Task LaunchApp(int i)
    {
        if (i < 0 || i >= AppButton.Count) return;
        var app = _set.Apps[i];
        var (exe, args) = AppCommand.Split(app.Command);
        if (exe.Length == 0)
        {
            await OpenSettings(openApps: true);
            return;
        }
        if (IsRunning(_appProcs[i]))
        {
            if (BringToFront(_appProcs[i]!)) return;
        }
        if (!File.Exists(exe))
        {
            StatusText.Text = $"{app.Name}: programma non trovato ({exe}). Correggi in Impostazioni › App.";
            return;
        }
        try
        {
            string ext = Path.GetExtension(exe).ToLowerInvariant();
            var psi = new ProcessStartInfo(exe, AppCommand.Expand(args, AppValues()))
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
                // un .bat che lancia il programma vero non deve lasciare una console in primo piano
                WindowStyle = ext is ".bat" or ".cmd" ? ProcessWindowStyle.Minimized : ProcessWindowStyle.Normal,
            };
            _appProcs[i]?.Dispose();
            _appProcs[i] = Process.Start(psi);
            StatusText.Text = $"Aperto {app.Name} ({AppCommand.ShortName(app.Command)}).";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"{app.Name}: {ex.Message}";
        }
    }

    /// <summary>Valori dei segnaposto: satellite e trasmettitore selezionati (frequenza nominale di downlink); con TERRA solo frequenza e modo.</summary>
    private Dictionary<string, string> AppValues()
    {
        var v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["sat"] = "", ["norad"] = "", ["freq"] = "", ["modo"] = "",
        };
        if (!_set.SdrTerra && Selected is { } sat)
        {
            v["sat"] = sat.Name;
            v["norad"] = sat.NoradId.ToString(CultureInfo.InvariantCulture);
        }
        if (CurrentTx is { } tx)
        {
            if (tx.DownlinkHz is double hz) v["freq"] = Math.Round(hz).ToString("0", CultureInfo.InvariantCulture);
            v["modo"] = tx.Mode ?? "";
        }
        return v;
    }

    private static bool BringToFront(Process p)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            p.Refresh();
            nint h = p.MainWindowHandle;
            if (h == 0) return false;
            if (IsIconic(h)) ShowWindow(h, 9);   // SW_RESTORE
            return SetForegroundWindow(h);
        }
        catch (Exception) { return false; }
    }

    private void DisposeApps()
    {
        // i programmi aperti restano aperti: GroundSat ne rilascia solo il riferimento
        for (int i = 0; i < _appProcs.Length; i++) { _appProcs[i]?.Dispose(); _appProcs[i] = null; }
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hWnd);
}
