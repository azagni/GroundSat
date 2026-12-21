// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;

namespace GroundSat.Core.Decoders;

/// <summary>
/// Sequenza di un QSO FT4, con i sei messaggi classici di WSJT-X: 1 locatore, 2 rapporto, 3 R+rapporto, 4 RR73, 5 73, 6 CQ.
/// Avanza da sola con i messaggi ricevuti dal corrispondente. Non trasmette: dice solo che cosa mandare.
/// Si può usare da più thread.
/// </summary>
public sealed class Ft4Sequencer
{
    /// <summary>Trasmissioni di fila dello stesso messaggio senza risposta prima di fermarsi (CQ: 5 minuti; altri: 2).</summary>
    public const int MaxCq = 20, MaxRepeat = 8;

    private readonly object _l = new();
    private int _next = 6, _repeats;
    private bool _done, _logged = true;
    private string _dx = "", _dxGrid = "", _rcvd = "";
    private int? _sent;
    private DateTime _start;

    public string MyCall { get; }
    public string MyGrid { get; }

    /// <summary>Da trasmettere non c'è più nulla: motivo (QSO finito, nessuna risposta…).</summary>
    public event Action<string>? Stopped;

    public Ft4Sequencer(string myCall, string myGrid)
    {
        MyCall = myCall.Trim().ToUpperInvariant();
        MyGrid = myGrid.Trim().ToUpperInvariant();
        if (MyGrid.Length > 4) MyGrid = MyGrid[..4];
    }

    /// <summary>Nominativo e locatore si possono mandare in un messaggio standard.</summary>
    public static bool ValidStation(string call, string grid) =>
        call.Length >= 3 && FtxMessage.IsStandardCall(call) && FtxMessage.Encode($"CQ {call} {grid}") is { } b && b[74..77].SequenceEqual(new byte[] { 0, 0, 1 });

    public string DxCall { get { lock (_l) return _dx; } }
    public string DxGrid { get { lock (_l) return _dxGrid; } }
    /// <summary>Messaggio previsto, da 1 a 6.</summary>
    public int Next { get { lock (_l) return _next; } }
    public string ReportSent { get { lock (_l) return _sent is { } s ? Rpt(s) : ""; } }
    public string ReportReceived { get { lock (_l) return _rcvd; } }
    public DateTime StartUtc { get { lock (_l) return _start; } }
    /// <summary>I rapporti sono stati scambiati: il QSO si può mettere a log.</summary>
    public bool CanLog { get { lock (_l) return !_logged && _dx.Length > 0 && _sent is not null && _rcvd.Length > 0; } }
    public void MarkLogged() { lock (_l) _logged = true; }

    private static string Rpt(int db) => (db < 0 ? "-" : "+") + Math.Abs(db).ToString("00", CultureInfo.InvariantCulture);

    /// <summary>I sei messaggi; vuoti quelli che non si possono ancora comporre.</summary>
    public string[] Messages() { lock (_l) return Enumerable.Range(1, 6).Select(Text).ToArray(); }

    private string Text(int n)
    {
        if (n == 6) return $"CQ {MyCall} {MyGrid}";
        if (_dx.Length == 0) return "";
        bool std = FtxMessage.IsStandardCall(_dx);
        string to = (std ? _dx : $"<{_dx}>") + " " + MyCall;
        string rpt = Rpt(_sent ?? -10);
        return n switch { 1 => $"{to} {MyGrid}", 2 => $"{to} {rpt}", 3 => $"{to} R{rpt}", 4 => $"{to} RR73", _ => $"{to} 73" };
    }

    /// <summary>Messaggio da trasmettere adesso; null se non c'è nulla da mandare.</summary>
    public string? Current { get { lock (_l) return _done || Text(_next).Length == 0 ? null : Text(_next); } }

    /// <summary>Scelta a mano del messaggio (1…6); il 6 lascia il corrispondente e torna a chiamare CQ.</summary>
    public void Select(int n)
    {
        lock (_l)
        {
            if (n is < 1 or > 6 || Text(n).Length == 0) return;
            if (n == 6) Clear();
            _next = n;
            _repeats = 0;
            _done = false;
        }
    }

    private void Clear()
    {
        _dx = _dxGrid = _rcvd = "";
        _sent = null;
        _logged = true;
    }

    /// <summary>Il conto delle ripetizioni riparte (l'operatore ha premuto ENABLE TX).</summary>
    public void Rearm() { lock (_l) { _repeats = 0; if (_done) { Clear(); _done = false; _next = 6; } } }

    /// <summary>Doppio clic su un messaggio: il corrispondente è chi lo ha trasmesso. Falso se non si può rispondere.</summary>
    public bool Answer(string text, double snr, DateTime utc)
    {
        if (Parse(text) is not { } m || m.From == MyCall) return false;
        lock (_l)
        {
            if (_dx != m.From) { Clear(); _dx = m.From; _start = utc; _logged = false; }
            if (m.Grid.Length > 0) _dxGrid = m.Grid;
            _sent ??= Clamp(snr);
            _done = false;
            _repeats = 0;
            _next = 1;
            if (m.To == MyCall) Advance(m, snr);
            return true;
        }
    }

    /// <summary>Un messaggio decodificato: se riguarda il QSO in corso, o risponde al CQ, avanza.</summary>
    public void Received(string text, double snr, DateTime utc)
    {
        if (Parse(text) is not { } m || m.From == MyCall) return;
        string? stop = null;
        lock (_l)
        {
            if (m.To == MyCall)
            {
                if (_next == 6 && !_done)
                {
                    if (m.Tail is "73" or "RR73" or "RRR") return;       // coda di un QSO precedente
                    Clear();
                    _dx = m.From;
                    _start = utc;
                    _logged = false;
                }
                if (m.From != _dx) return;
                if (m.Grid.Length > 0) _dxGrid = m.Grid;
                stop = Advance(m, snr);
            }
            else if (m.From == _dx && m.To != "CQ" && !_done && _next <= 2)
            {
                _done = true;
                stop = $"{_dx} risponde a {m.To}";
            }
        }
        if (stop is not null) Stopped?.Invoke(stop);
    }

    private static int Clamp(double snr) => (int)Math.Clamp(Math.Round(snr), -30, 49);

    private string? Advance(Msg m, double snr)
    {
        int before = _next;
        bool wasDone = _done;
        if (m.Tail.Length == 0 || m.Grid.Length > 0)
        {
            if (wasDone) return null;
            _sent = Clamp(snr);
            _next = 2;
        }
        else if (m.Tail is "RRR" or "RR73")
        {
            if (wasDone && _next == 5) _repeats = 0;                     // non ha sentito il 73: si ripete
            _next = 5;
            _done = false;
        }
        else if (m.Tail == "73")
        {
            if (wasDone) return null;
            _done = true;
            return $"QSO con {_dx} completato";
        }
        else if (m.Tail.StartsWith('R'))
        {
            _rcvd = m.Tail[1..];
            _sent ??= Clamp(snr);
            _next = 4;                                                   // anche se il nostro RR73 era già partito
            _done = false;
        }
        else
        {
            _rcvd = m.Tail;
            _sent ??= Clamp(snr);
            _next = 3;
            _done = false;
        }
        if (_next != before) _repeats = 0;
        return null;
    }

    /// <summary>Un messaggio è stato trasmesso fino in fondo.</summary>
    public void Sent(string text)
    {
        string? stop = null;
        lock (_l)
        {
            if (text != Text(_next)) return;
            _repeats++;
            if (_next == 5) { _done = true; stop = $"QSO con {_dx} completato"; }
            else if (_next == 4) _done = true;                           // si aspetta un periodo: se ripete l'R, si rimanda
            else if (_repeats >= (_next == 6 ? MaxCq : MaxRepeat))
            {
                _done = true;
                stop = _next == 6 ? "nessuna risposta al CQ in 5 minuti" : $"nessuna risposta da {_dx}";
            }
        }
        if (stop is not null) Stopped?.Invoke(stop);
    }

    /// <summary>Finita la decodifica di un periodo di ascolto: dopo il nostro RR73, senza ripetizioni, il QSO è chiuso.</summary>
    public void ListenDone()
    {
        string dx;
        lock (_l)
        {
            if (!_done || _next != 4) return;
            _next = 6;                                                   // il corrispondente resta, per il log
            dx = _dx;
        }
        Stopped?.Invoke($"QSO con {dx} completato");
    }

    // ---- lettura di un messaggio

    private sealed record Msg(string To, string From, string Tail, string Grid);

    private static Msg? Parse(string text)
    {
        var w = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim('<', '>')).ToList();
        if (w.Count < 2 || text.StartsWith('[')) return null;
        if (w[0] == "CQ" && w.Count >= 3 && !IsCall(w[1]) ) w.RemoveAt(1);         // CQ DX, CQ 040, CQ TEST
        if (w[0] != "CQ" && !IsCall(w[0]) || !IsCall(w[1])) return null;
        string tail = w.Count > 2 ? w[^1] : "";
        bool grid = tail != "RR73" && tail.Length == 4 && tail[0] is >= 'A' and <= 'R' && tail[1] is >= 'A' and <= 'R'
                    && char.IsAsciiDigit(tail[2]) && char.IsAsciiDigit(tail[3]);
        bool rpt = (tail.StartsWith('R') ? tail[1..] : tail) is { Length: 3 } r && r[0] is '+' or '-';
        if (tail.Length > 0 && !grid && !rpt && tail is not ("RRR" or "RR73" or "73")) return null;
        return new Msg(w[0], w[1], tail, grid ? tail : "");
    }

    private static bool IsCall(string s) => s.Length >= 3 && s != "..." && s.Any(char.IsAsciiDigit) && s.Any(char.IsAsciiLetterUpper)
                                            && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '/');
}
