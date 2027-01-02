// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia;

namespace GroundSat.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // un errore non previsto chiude la finestra senza dire nulla: almeno resta scritto perché
        AppDomain.CurrentDomain.UnhandledException += (_, e) => WriteCrash(e.ExceptionObject);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static string CrashFile => Path.Combine(AppSettings.Folder, "errore.txt");

    private static void WriteCrash(object error)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Folder);
            var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            File.WriteAllText(CrashFile, $"GroundSat {v}, {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z, {Environment.OSVersion}\r\n{error}\r\n");
        }
        catch (Exception) { }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
