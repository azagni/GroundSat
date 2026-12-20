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
/// Colonna delle app esterne: sei pulsanti che aprono i programmi scelti in Impostazioni › App
/// (FT4, telemetria, Deep CW, SSTV, AX.25, CubeSat 10 GHz). Se il programma aperto da GroundSat è
/// ancora in esecuzione il pulsante è verde e un clic ne porta avanti la finestra invece di aprirne
/// un'altra copia. Un pulsante senza programma apre la scheda App delle impostazioni.
/// </summary>
public partial class MainWindow
{
    private readonly Process?[] _appProcs = new Process?[AppButton.Count];
    private Button[] AppButtons => [App0, App1, App2, App3, App4, App5];

    /// <summary>Testo dei pulsanti e suggerimenti, dopo l'avvio e dopo le impostazioni.</summary>
    private void ShowApps()
    {
        var buttons = AppButtons;
        for (int i = 0; i < buttons.Length; i++)
        {
            var a = _set.Apps[i];
            string name = a.Name.Trim().Length > 0 ? a.Name.Trim() : $"App {i + 1}";
            // «10 GHz» non va spezzato fra numero e unità
            name = System.Text.RegularExpressions.Regex.Replace(name, @"(\d) ([kMG]?Hz|bps|baud)\b", "$1\u00A0$2");
            string prog = AppCommand.ShortName(a.Command);
            bool empty = prog.Length == 0;
            buttons[i].Content = new StackPanel
            {
                Spacing = 2,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = name, Classes = { "appname" }, FontSize = 13, FontWeight = Avalonia.Media.FontWeight.SemiBold,
                        TextAlignment = Avalonia.Media.TextAlignment.Center, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    },
                    new TextBlock
                    {
                        Text = empty ? "da configurare" : prog, FontSize = 10,
                        Foreground = (Avalonia.Media.IBrush)this.FindResource("GsDim")!,
                        TextAlignment = Avalonia.Media.TextAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
                    },
                },
            };
            buttons[i].Classes.Set("empty", empty);
            ToolTip.SetTip(buttons[i], empty
                ? $"{name}: nessun programma. Clic per sceglierlo (Impostazioni › App)"
                : $"{name}: {a.Command.Trim()}");
        }
        ShowAppsRunning();
    }

    /// <summary>Verde finché il programma aperto da GroundSat è in esecuzione (ogni 500 ms, dal Tick).</summary>
    private void ShowAppsRunning()
    {
        var buttons = AppButtons;
        for (int i = 0; i < buttons.Length; i++)
            buttons[i].Classes.Set("running", IsRunning(_appProcs[i]));
    }

    private static bool IsRunning(Process? p)
    {
        try { return p is not null && !p.HasExited; }
        catch (Exception) { return false; }
    }

    private async void OnApp(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out int i) || i < 0 || i >= AppButton.Count) return;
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
            ShowAppsRunning();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"{app.Name}: {ex.Message}";
        }
    }

    /// <summary>Valori dei segnaposto: satellite e trasmettitore selezionati (frequenza nominale di downlink).</summary>
    private Dictionary<string, string> AppValues()
    {
        var v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["sat"] = "", ["norad"] = "", ["freq"] = "", ["modo"] = "",
        };
        if (Selected is { } sat)
        {
            v["sat"] = sat.Name;
            v["norad"] = sat.NoradId.ToString(CultureInfo.InvariantCulture);
        }
        if ((TxCombo.SelectedItem as TxItem)?.Tx is { } tx)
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
