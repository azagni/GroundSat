// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text;

namespace GroundSat.Core.Apps;

/// <summary>
/// Riga di comando di un programma esterno, scritta come nei collegamenti di Windows:
/// <c>"C:\Programmi\Prog\prog.exe" argomenti</c> (virgolette facoltative se il percorso non ha spazi
/// o termina in .exe/.bat/.cmd/.py/.pyw). Negli argomenti i segnaposto <c>{sat}</c>, <c>{norad}</c>,
/// <c>{freq}</c> (Hz) e <c>{modo}</c> diventano il satellite e il trasmettitore selezionati.
/// </summary>
public static class AppCommand
{
    private static readonly string[] Extensions = [".exe", ".bat", ".cmd", ".pyw", ".py", ".lnk"];

    /// <summary>Divide la riga in programma e argomenti.</summary>
    public static (string Exe, string Args) Split(string? command)
    {
        string c = (command ?? "").Trim();
        if (c.Length == 0) return ("", "");
        if (c[0] == '"')
        {
            int end = c.IndexOf('"', 1);
            return end < 0 ? (c[1..].Trim(), "") : (c[1..end].Trim(), c[(end + 1)..].Trim());
        }
        // senza virgolette: fino alla prima estensione eseguibile seguita da spazio o fine riga
        foreach (var ext in Extensions)
        {
            int i = c.IndexOf(ext, StringComparison.OrdinalIgnoreCase);
            while (i >= 0)
            {
                int after = i + ext.Length;
                if (after == c.Length) return (c, "");
                if (c[after] == ' ') return (c[..after], c[(after + 1)..].Trim());
                i = c.IndexOf(ext, after, StringComparison.OrdinalIgnoreCase);
            }
        }
        int sp = c.IndexOf(' ');
        return sp < 0 ? (c, "") : (c[..sp], c[(sp + 1)..].Trim());
    }

    /// <summary>Sostituisce i segnaposto (maiuscole o minuscole); quelli sconosciuti restano come sono.</summary>
    public static string Expand(string args, IReadOnlyDictionary<string, string> values)
    {
        if (args.IndexOf('{') < 0) return args;
        var sb = new StringBuilder(args.Length + 16);
        int i = 0;
        while (i < args.Length)
        {
            int open = args.IndexOf('{', i);
            int close = open < 0 ? -1 : args.IndexOf('}', open + 1);
            if (close < 0) { sb.Append(args, i, args.Length - i); break; }
            sb.Append(args, i, open - i);
            string key = args[(open + 1)..close];
            var hit = values.FirstOrDefault(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            sb.Append(hit.Key is null ? args[open..(close + 1)] : hit.Value);
            i = close + 1;
        }
        return sb.ToString();
    }

    /// <summary>Nome breve del programma, per il pulsante: «wsjtx», «MMSSTV»…</summary>
    public static string ShortName(string? command)
    {
        string exe = Split(command).Exe;
        if (exe.Length == 0) return "";
        string n = Path.GetFileNameWithoutExtension(exe.TrimEnd('\\', '/'));
        // per i lanciatori (.bat, .py) dice di più la cartella
        string ext = Path.GetExtension(exe).ToLowerInvariant();
        if (ext is ".bat" or ".cmd" && n.StartsWith("avvia", StringComparison.OrdinalIgnoreCase) && n.Length > 6)
            n = n[6..].TrimStart('_', ' ', '-');
        return n;
    }

    /// <summary>Programmi noti, cercati nelle cartelle d'installazione abituali (il primo che esiste).</summary>
    public static string? Detect(string what, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string[] paths = what switch
        {
            "FT4" =>
            [
                Path.Combine(pf, "wsjtx", "bin", "wsjtx.exe"), Path.Combine(pf86, "wsjtx", "bin", "wsjtx.exe"),
                @"C:\WSJT\wsjtx\bin\wsjtx.exe", @"C:\wsjtx\bin\wsjtx.exe", @"C:\MSHV\MSHV_WIN64.exe",
            ],
            "SSTV" =>
            [
                @"C:\Ham\MMSSTV\MMSSTV.EXE", Path.Combine(pf86, "MMSSTV", "MMSSTV.EXE"), Path.Combine(pf, "MMSSTV", "MMSSTV.EXE"),
                Path.Combine(pf86, "RX-SSTV", "rxsstv.exe"),
            ],
            "AX.25" =>
            [
                Path.Combine(pf, "direwolf", "direwolf.exe"), @"C:\direwolf\direwolf.exe",
                Path.Combine(pf86, "SoundModem", "soundmodem.exe"), @"C:\SoundModem\soundmodem.exe",
            ],
            _ => [],
        };
        return paths.FirstOrDefault(exists);
    }
}
