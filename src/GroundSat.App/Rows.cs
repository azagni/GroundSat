// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using GroundSat.Core.Tracking;

namespace GroundSat.App;

/// <summary>Pennelli della palette, usati anche dal codice.</summary>
public static class Palette
{
    public static readonly IBrush Text = new SolidColorBrush(Color.Parse("#e8e8e8"));
    public static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8796a5"));
    public static readonly IBrush Green = new SolidColorBrush(Color.Parse("#39ff14"));
    public static readonly IBrush Amber = new SolidColorBrush(Color.Parse("#ff9500"));
    public static readonly IBrush Red = new SolidColorBrush(Color.Parse("#ff1744"));
    public static readonly IBrush Cyan = new SolidColorBrush(Color.Parse("#00d9ff"));
}

public abstract class Notifier : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>Riga dell'elenco satelliti.</summary>
public sealed class SatRow(TrackedSatellite sat, bool favorite, Action<SatRow> favoriteChanged) : Notifier
{
    public TrackedSatellite Sat { get; } = sat;
    public string Name => Sat.Name;
    public string Norad => Sat.NoradId.ToString();
    /// <summary>Con il nome d'uso fra i radioamatori, se quello del catalogo non lo dice: RADFXSAT (FOX-1B) · AO-91.</summary>
    public string Label { get; } = RecommendedSatellites.Alias(sat.NoradId, sat.Name) is { Length: > 0 } a ? $"{sat.Name} · {a}" : sat.Name;

    /// <summary>Segnalazioni ad AMSAT negli ultimi tre giorni.</summary>
    public string Amsat { get; init; } = "";
    public string? AmsatTip { get; init; }
    public IBrush AmsatBrush { get; init; } = Palette.Dim;
    public bool AmsatActive { get; init; }

    private bool _isFavorite = favorite;
    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value) return;
            Set(ref _isFavorite, value);
            favoriteChanged(this);
        }
    }

    private string _elevation = "";
    public string Elevation { get => _elevation; set => Set(ref _elevation, value); }

    private IBrush _nameBrush = Palette.Text;
    public IBrush NameBrush { get => _nameBrush; set => Set(ref _nameBrush, value); }
}

/// <summary>Riga del registro del decoder.</summary>
public sealed class PacketRow(GroundSat.Core.Decoders.DecodedFrame f, bool localTime)
{
    public string Time { get; } = (localTime ? f.Utc.ToLocalTime() : f.Utc).ToString("HH:mm:ss");
    public string Check { get; } = !f.Ok ? "CRC" : f.Decoder == GroundSat.Core.Decoders.DecoderCatalog.AfskText && f.Text.Contains(GroundSat.Core.Decoders.AsciiFramer.BadChar) ? "~" : "OK";
    public IBrush CheckBrush { get; } = f.Ok ? Palette.Green : Palette.Red;
    public string Snr { get; } = double.IsFinite(f.SnrDb) ? $"{Math.Round(f.SnrDb):0} dB" : "";
    public string Text { get; } = f.Text;
    public string Tip { get; } = f.Decoder == GroundSat.Core.Decoders.DecoderCatalog.AfskText
        ? f.Text + "\nTesto senza controllo d'errore, solo la parità: · è un carattere sbagliato\ndB: SNR all'occhio del decisore"
        : GroundSat.Core.Decoders.DecoderCatalog.IsRaw(f.Decoder)
        ? f.Text + "\n" + GroundSat.Core.Decoders.Ax25.Hex(f.Bytes.AsSpan(0, Math.Max(0, f.Bytes.Length - 2)))
          + $"\n{f.Bytes.Length - 2} byte di dati, FCS corretta · {f.Decoder}\ndB: SNR all'occhio del decisore"
        : f.Decoder == GroundSat.Core.Decoders.DecoderCatalog.Sstv
        ? f.Text + $"\nimmagine PNG, {f.Bytes.Length / 1024} kB · clic: apri l'immagine"
          + "\ndB: SNR video, escursione nero-bianco (800 Hz) sul rumore di frequenza nei sincronismi"
        : (GroundSat.Core.Decoders.FuncubeTlm.Parse(f.Bytes)?.Details() ?? f.Text) + "\n" + GroundSat.Core.Decoders.Ax25.Hex(f.Bytes) + $"\n{f.Bytes.Length} byte{(f.Text.StartsWith('[') ? " di dati" : " con la FCS")} · {f.Decoder}"
          + "\ndB: SNR all'occhio del decisore (con segnale pulito: circa 20 dB in AFSK 1200 e BPSK 1200, 13–15 dB in G3RUH 9600)";
    public GroundSat.Core.Decoders.DecodedFrame Frame { get; } = f;
}

public enum ApKind { Other, Cq, ToMe, Tx, Digi }

/// <summary>Riga del terminale APRS.</summary>
public sealed class AprsRow
{
    public string Time { get; }
    public string Tag { get; }
    public string From { get; }
    public string To { get; }
    public string Text { get; }
    public string Tip { get; }
    public IBrush Brush { get; }
    public ApKind Kind { get; }
    public GroundSat.Core.Decoders.AprsMessage? Message { get; }

    /// <param name="delayS">Per le proprie trame ripetute: secondi dalla fine della trasmissione.</param>
    public AprsRow(GroundSat.Core.Decoders.DecodedFrame f, GroundSat.Core.Decoders.AprsMessage? m, ApKind kind, double delayS, bool localTime)
    {
        var it = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
        (Kind, Message) = (kind, m);
        Time = (localTime ? f.Utc.ToLocalTime() : f.Utc).ToString("HH:mm:ss");
        (Tag, Brush) = kind switch
        {
            ApKind.ToMe => ("A ME", Palette.Red),
            ApKind.Cq => ("CQ", Palette.Green),
            ApKind.Tx => ("TX", Palette.Amber),
            ApKind.Digi => (double.IsNaN(delayS) ? "DIGI" : $"DIGI {delayS.ToString("0.0", it)}", Palette.Cyan),
            _ => ("", Palette.Text),
        };
        From = m?.From ?? "";
        To = m?.To ?? "";
        Text = m?.Text ?? f.Text;
        Tip = f.Text + (kind == ApKind.Digi ? "\nLa propria trama ripetuta dal satellite" + (double.IsNaN(delayS) ? "" : $", {delayS.ToString("0.0", it)} s dopo la fine della trasmissione") : "")
              + (double.IsFinite(f.SnrDb) ? $"\nSNR {Math.Round(f.SnrDb):0} dB" : "") + (m is { Id.Length: > 0 } ? $"\nmessaggio n. {m.Id}" : "");
    }
}

/// <summary>
/// Riga dell'FT4 come in WSJT-X: ora del periodo, dB, DT, frequenza audio, messaggio. CQ in verde, le chiamate al
/// proprio nominativo in rosso. Senza messaggio è la riga di separazione fra un periodo e l'altro.
/// </summary>
public sealed class FtRow
{
    public string Time { get; } = "";
    public string Snr { get; } = "";
    public string Dt { get; } = "";
    public string Freq { get; } = "";
    public string Text { get; } = "";
    public IBrush Brush { get; } = Palette.Text;
    public bool IsSeparator => Frame is null;
    public GroundSat.Core.Decoders.DecodedFrame? Frame { get; }

    public FtRow() { }

    public FtRow(GroundSat.Core.Decoders.DecodedFrame f, bool localTime, string myCall)
    {
        var it = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
        Frame = f;
        Time = (localTime ? f.Utc.ToLocalTime() : f.Utc).ToString("HH:mm:ss");
        Snr = f.SnrDb.ToString("+0;−0;0", it);
        Dt = f.Dt.ToString("+0.0;−0.0;0.0", it);
        Freq = f.FreqHz.ToString("0", it);
        Text = f.Text;
        if (f.Decoder != GroundSat.Core.Decoders.DecoderCatalog.Ft4) { (Snr, Dt, Brush) = ("TX", "", Palette.Amber); return; }
        if (IsMine(f.Text, myCall)) Brush = Palette.Red;
        else if (IsCq(f.Text)) Brush = Palette.Green;
    }

    public static bool IsCq(string text) => text.StartsWith("CQ ", StringComparison.Ordinal);

    public static bool IsMine(string text, string myCall) =>
        myCall.Trim().Length >= 3 && text.Split(' ').Any(w => string.Equals(w.Trim('<', '>'), myCall.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Riga della tabella dei passaggi.</summary>
public sealed class PassRow : Notifier
{
    public SatPass Pass { get; }
    /// <summary>Del satellite selezionato ma fuori dai preferiti filtrati: si vede solo con SOLO SEL.</summary>
    public bool Extra { get; init; }
    public string Name => Pass.Satellite.Name;
    public string Date { get; }
    public string Aos { get; }
    public string Los { get; }
    public string Duration { get; }
    public string MaxEl { get; }
    public string Azimuths { get; }
    public IBrush ElBrush { get; }
    /// <summary>Pieno al Sole, vuoto in ombra, come sulla mappa; con l'ora in cui cambia, se cambia.</summary>
    public string Light { get; }
    public string LightTip { get; }
    public IBrush LightBrush { get; }

    private string _amsat = "", _amsatTip = "";
    private IBrush _amsatBrush = Palette.Dim;
    /// <summary>Segnalazioni ad AMSAT nelle ultime 24 ore.</summary>
    public string Amsat { get => _amsat; set => Set(ref _amsat, value); }
    public string AmsatTip { get => _amsatTip; set => Set(ref _amsatTip, value); }
    public IBrush AmsatBrush { get => _amsatBrush; set => Set(ref _amsatBrush, value); }

    private string _status = "";
    public string Status { get => _status; set => Set(ref _status, value); }

    private IBrush _brush = Palette.Text;
    public IBrush Brush { get => _brush; set => Set(ref _brush, value); }

    /// <summary>Colore del nome: verde per il satellite selezionato, bianco per gli altri.</summary>
    private IBrush _nameBrush = Palette.Text;
    public IBrush NameBrush { get => _nameBrush; set => Set(ref _nameBrush, value); }

    private FontWeight _nameWeight = FontWeight.Normal;
    public FontWeight NameWeight { get => _nameWeight; set => Set(ref _nameWeight, value); }

    public PassRow(SatPass p, bool localTime, PassLight light, bool sunOnly)
    {
        Pass = p;
        DateTime aos = localTime ? p.Aos.ToLocalTime() : p.Aos;
        DateTime los = localTime ? p.Los.ToLocalTime() : p.Los;
        Date = aos.ToString("dd/MM");
        Aos = aos.ToString("HH:mm:ss");
        Los = los.ToString("HH:mm:ss");
        Duration = $"{(int)p.Duration.TotalMinutes:0}:{p.Duration.Seconds:00}";
        MaxEl = $"{p.MaxElDeg:0}°";
        Azimuths = $"{p.AosAzDeg,3:0}° → {p.LosAzDeg,3:0}°";
        var change = light.Change(p);
        string at = change is { } c ? (localTime ? c.ToLocalTime() : c).ToString("HH:mm") : "";
        Light = (light.DarkAtAos ? "○" : "●") + (at.Length > 0 ? " " + at : "");
        LightTip = (light.DarkAtAos ? at.Length > 0 ? $"In ombra fino alle {at}, poi al Sole" : "Tutto il passaggio in ombra"
                                    : at.Length > 0 ? $"Al Sole fino alle {at}, poi in ombra" : "Tutto il passaggio al Sole")
                   + (sunOnly ? "\nQuesto satellite ha le batterie guaste: trasmette solo al Sole" : "");
        bool dead = sunOnly && light.DarkAtAos && at.Length == 0;
        LightBrush = dead ? Palette.Red : light.DarkAtAos && at.Length == 0 ? Palette.Dim : Palette.Amber;
        ElBrush = p.MaxElDeg >= 45 ? Palette.Green : p.MaxElDeg >= 20 ? Palette.Text : Palette.Dim;
    }

    /// <summary>Aggiorna lo stato rispetto all'istante corrente.</summary>
    public void Update(DateTime utc, int selectedId, bool tight = false)
    {
        bool sel = Pass.Satellite.NoradId == selectedId;
        NameBrush = sel ? Palette.Green : Palette.Text;
        NameWeight = sel ? FontWeight.Bold : FontWeight.Normal;

        if (Pass.IsActive(utc))
        {
            var left = Pass.Los - utc;
            Status = (tight ? "" : "IN CORSO · ") + $"LOS fra {(int)left.TotalMinutes}:{left.Seconds:00}";
            Brush = Palette.Green;
        }
        else
        {
            var wait = Pass.Aos - utc;
            if (wait.TotalMinutes < 30)
            {
                Status = $"fra {(int)wait.TotalMinutes}:{wait.Seconds:00}";
                Brush = Palette.Amber;
            }
            else
            {
                Status = wait.TotalHours < 1 ? $"fra {(int)wait.TotalMinutes} min" : $"fra {(int)wait.TotalHours} h {wait.Minutes:00} min";
                Brush = Palette.Text;
            }
        }
    }
}

/// <summary>Voce del menu dei trasmettitori: i non attivi in grigio.</summary>
public sealed class TxItem(Transmitter tx)
{
    public Transmitter Tx { get; } = tx;
    public string Label => Tx.Label;
    public IBrush Brush => Tx.IsActive ? (Tx.IsTransponder ? Palette.Green : Palette.Text) : Palette.Dim;
    public override string ToString() => Label;
}
