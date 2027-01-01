// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Text;

namespace GroundSat.Core.Decoders;

/// <summary>
/// Registro su disco di quello che si decodifica: un file di testo per tipo, una riga per trama, campi separati da tabulazioni.
/// </summary>
public static class DecodeLog
{
    public const string Header = "Ora UTC\tSatellite\tDecoder\tSNR dB\tTesto\tDati";

    /// <summary>
    /// File del tipo di trama. Gli AX.25 stanno insieme qualunque sia la modulazione; il BPSK 1200 porta anche la
    /// telemetria FUNcube, il cui testo comincia con «[».
    /// </summary>
    public static string FileName(string decoder, string text) => DecoderCatalog.Normalize(decoder) switch
    {
        DecoderCatalog.Ax25Afsk1200 or DecoderCatalog.Ax25G3ruh9600 or DecoderCatalog.AprsTx => "AX25.txt",
        DecoderCatalog.Bpsk1200 => text.StartsWith('[') ? "FUNcube.txt" : "AX25.txt",
        DecoderCatalog.KissAfsk1200 or DecoderCatalog.KissG3ruh9600 => "KISS.txt",
        DecoderCatalog.AfskText => "AFSK-Text.txt",
        DecoderCatalog.Cw => "CW.txt",
        DecoderCatalog.Sstv => "SSTV.txt",
        DecoderCatalog.Ft4 => "FT4.txt",
        _ => "Altri.txt",
    };

    public static string Line(DateTime utc, string satellite, string decoder, double snrDb, string text, string data) => string.Join('\t',
        utc.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture), Clean(satellite), decoder,
        double.IsFinite(snrDb) ? snrDb.ToString("0.0", CultureInfo.InvariantCulture) : "", Clean(text), data);

    private static string Clean(string s) => s.Replace("\r\n", " ").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

    /// <summary>Aggiunge righe a un file; se è nuovo comincia con l'intestazione (e il BOM, per Excel).</summary>
    public static void Append(string folder, string file, IEnumerable<string> lines)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, file);
        var sb = new StringBuilder();
        bool isNew = !File.Exists(path);
        if (isNew) sb.Append(Header).Append("\r\n");
        foreach (string l in lines) sb.Append(l).Append("\r\n");
        if (isNew) File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        else File.AppendAllText(path, sb.ToString());
    }

    /// <summary>
    /// Divide per tipo il vecchio registro (un file al giorno per tutti i decoder). I file vecchi restano dove sono.
    /// Solo se la cartella nuova non c'è ancora. Restituisce le righe copiate.
    /// </summary>
    public static int Import(string oldFolder, string folder)
    {
        if (Directory.Exists(folder) || !Directory.Exists(oldFolder)) return 0;
        var by = new Dictionary<string, List<string>>();
        int n = 0;
        foreach (string f in Directory.GetFiles(oldFolder, "????-??-??.txt").Order(StringComparer.Ordinal))
            foreach (string l in File.ReadLines(f))
            {
                var c = l.Split('\t');
                if (c.Length < 6) continue;
                string file = FileName(c[2], c[4]);
                if (!by.TryGetValue(file, out var list)) by[file] = list = [];
                list.Add(l);
                n++;
            }
        if (n == 0) return 0;
        // prima in una cartella provvisoria: se qualcosa va storto si riprova al prossimo avvio
        string tmp = folder + ".tmp";
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        foreach (var (file, lines) in by) Append(tmp, file, lines);
        Directory.Move(tmp, folder);
        return n;
    }
}
