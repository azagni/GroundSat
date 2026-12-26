// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Text.Json;

namespace GroundSat.Core.Tracking;

/// <summary>Passaggi ascoltati di un satellite, e in quanti si è visto un segnale.</summary>
public sealed class ListenCount
{
    public int Passes { get; set; }
    public int Heard { get; set; }
    public DateTime? LastHeardUtc { get; set; }
}

/// <summary>Chi si è sentito e chi no nell'ascolto automatico, per satellite: serve a decidere chi escludere.</summary>
public sealed class ListenLog
{
    /// <summary>Un passaggio più basso o più corto di così non dice niente sul satellite.</summary>
    public const double MinElDeg = 10, MinHeardS = 120;
    /// <summary>Dopo tanti passaggi senza segnale il satellite è «muto».</summary>
    public const int MutePasses = 5;

    private readonly string _file;
    private readonly Dictionary<int, ListenCount> _by;

    public ListenLog(string file)
    {
        _file = file;
        try { _by = File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<int, ListenCount>>(File.ReadAllText(file)) ?? [] : []; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { _by = []; }
    }

    public ListenCount? Of(int norad) => _by.GetValueOrDefault(norad);

    public bool IsMute(int norad) => Of(norad) is { Heard: 0, Passes: >= MutePasses };

    /// <summary>Aggiunge un passaggio e salva; false se è troppo basso o corto per contare (un segnale conta sempre).</summary>
    public bool Add(int norad, bool heard, double maxElDeg, double listenedS, DateTime utc)
    {
        if (!heard && (maxElDeg < MinElDeg || listenedS < MinHeardS)) return false;
        if (!_by.TryGetValue(norad, out var c)) _by[norad] = c = new ListenCount();
        c.Passes++;
        if (heard)
        {
            c.Heard++;
            c.LastHeardUtc = utc;
        }
        try
        {
            File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(_by));
            File.Move(_file + ".tmp", _file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // riproverà al prossimo passaggio
        return true;
    }
}
