// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace GroundSat.App;

/// <summary>Cancella un file mandandolo nel Cestino di Windows, da cui si può ripristinare.</summary>
[SupportedOSPlatform("windows")]
internal static class RecycleBin
{
    private const uint Delete = 3;
    private const ushort Silent = 0x04, NoConfirmation = 0x10, AllowUndo = 0x40, NoErrorUi = 0x400;
    /// <summary>Se il disco non ha Cestino (rete, chiavetta) Windows chiede prima di cancellare per sempre.</summary>
    private const ushort WantNukeWarning = 0x4000;

    // allineamento naturale: giusto a 64 bit, le sole piattaforme per cui si pubblica
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOp
    {
        public nint Hwnd;
        public uint Func;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public nint NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation(ref FileOp op);

    /// <summary>true se il file non c'è più; false se è rimasto (in uso, oppure l'utente ha rinunciato).</summary>
    public static bool Send(string path, nint owner)
    {
        string full = Path.GetFullPath(path);
        if (!File.Exists(full)) return true;
        var op = new FileOp
        {
            Hwnd = owner,
            Func = Delete,
            From = full + "\0",                       // elenco chiuso da due zeri: il secondo lo mette il marshaller
            Flags = Silent | NoConfirmation | AllowUndo | NoErrorUi | WantNukeWarning,
        };
        return SHFileOperation(ref op) == 0 && !op.Aborted && !File.Exists(full);
    }
}
