// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using GroundSat.Core.Sdr;

namespace GroundSat.Core.Decoders;

/// <summary>Trama ricevuta.</summary>
/// <param name="Utc">Ora di ricezione (UTC).</param>
/// <param name="Ok">Esito del controllo (FCS).</param>
/// <param name="Decoder">Nome del decoder.</param>
/// <param name="Bytes">Byte della trama, con la FCS.</param>
/// <param name="Text">Testo leggibile (TNC2 o esadecimale).</param>
/// <param name="SnrDb">SNR dell'occhio del demodulatore durante la trama (dB).</param>
public sealed record DecodedFrame(DateTime Utc, bool Ok, string Decoder, byte[] Bytes, string Text, double SnrDb)
{
    /// <summary>FT4: ritardo (s) e frequenza audio (Hz); NaN per gli altri decoder.</summary>
    public double Dt { get; init; } = double.NaN;
    public double FreqHz { get; init; } = double.NaN;
}

/// <summary>Contatori del decoder (aggiornati dal thread dei campioni, letti dall'interfaccia).</summary>
public sealed class DecoderStats
{
    private int _good, _bad;
    private DateTime _lastGood = DateTime.MinValue, _lastBad = DateTime.MinValue;

    public int GoodFrames => Volatile.Read(ref _good);
    /// <summary>Trame di lunghezza plausibile con la FCS sbagliata, non riprese da nessun altro decisore.</summary>
    public int BadFrames => Volatile.Read(ref _bad);
    /// <summary>Livello RMS dell'ingresso dell'ultimo blocco.</summary>
    public float Level { get; set; }
    /// <summary>Clock agganciato su una sequenza di bit regolare (c'è un segnale dati).</summary>
    public bool Locked { get; set; }
    public DateTime LastFrameUtc { get; private set; } = DateTime.MinValue;

    internal void Good(DateTime now)
    {
        Interlocked.Increment(ref _good);
        LastFrameUtc = now;
        // una trama sbagliata per il decisore centrale ma giusta per un altro non è un errore
        if ((now - _lastBad).TotalSeconds < 0.5 && _bad > 0) { Interlocked.Decrement(ref _bad); _lastBad = DateTime.MinValue; }
        _lastGood = now;
    }

    internal void PendingBad(DateTime now)
    {
        if ((now - _lastGood).TotalSeconds < 0.5) return;
        Interlocked.Increment(ref _bad);
        _lastBad = now;
    }

    public void Reset()
    {
        Volatile.Write(ref _good, 0);
        Volatile.Write(ref _bad, 0);
        LastFrameUtc = DateTime.MinValue;
    }
}

/// <summary>Decoder che lavora sull'audio (uscita di un discriminatore FM o della scheda audio della radio).</summary>
public interface IAudioDecoder
{
    string Name { get; }
    double SampleRate { get; }
    DecoderStats Stats { get; }
    event Action<DecodedFrame>? Frame;
    /// <summary>Elabora un blocco di campioni (chiamato da un solo thread).</summary>
    void Process(ReadOnlySpan<float> audio);
}

/// <summary>
/// Decoder che preferisce il canale complesso dell'SDR (modulazioni di fase: serve la portante, non l'uscita di
/// un discriminatore). Con l'ingresso SDR riceve I,Q interlacciati centrati sul downlink corretto per il Doppler.
/// </summary>
public interface IIqDecoder
{
    void ProcessIq(ReadOnlySpan<float> iq);
}

/// <summary>Decoder disponibili e scelta automatica dal modo del trasmettitore SatNOGS.</summary>
public static class DecoderCatalog
{
    public const string Ax25Afsk1200 = "AX.25 AFSK 1200";
    public const string Ax25G3ruh9600 = "AX.25 G3RUH 9600";
    /// <summary>BPSK 1200: AX.25 (anche con scrambler G3RUH) e telemetria FUNcube (AO-40 FEC) insieme.</summary>
    public const string Bpsk1200 = "BPSK 1200";
    public const string Cw = "CW";
    public const string Sstv = "SSTV";
    public const string Ft4 = "FT4";
    /// <summary>Testo ASCII in AFSK 1200 (toni 1200 e 2400 Hz) senza protocollo: UO-11.</summary>
    public const string AfskText = "AFSK Text";
    /// <summary>Gli stessi modem dell'AX.25, ma con le trame HDLC così come arrivano, qualunque cosa contengano.</summary>
    public const string KissAfsk1200 = "KISS AFSK 1200";
    public const string KissG3ruh9600 = "KISS G3RUH 9600";
    /// <summary>Trame trasmesse dal terminale APRS, nel registro su disco.</summary>
    public const string AprsTx = "APRS TX";
    public static bool IsRaw(string name) => name is KissAfsk1200 or KissG3ruh9600;
    /// <summary>Satelliti che in AFSK 1200 trasmettono testo ASCII e non AX.25: UO-9 e UO-11.</summary>
    public static readonly IReadOnlySet<int> TextSatellites = new HashSet<int> { 12888, 14781 };
    /// <summary>Nome usato nella 0.6.2 e 0.6.3, ancora valido nelle scelte salvate.</summary>
    private const string Bpsk1200Old = "AX.25 BPSK 1200";

    /// <summary>Nome attuale di un decoder salvato con un nome precedente.</summary>
    public static string Normalize(string name) => name == Bpsk1200Old ? Bpsk1200 : name;

    /// <summary>Decoder realizzati (in ordine di menu).</summary>
    public static readonly string[] Available = [Ax25Afsk1200, Ax25G3ruh9600, Bpsk1200, AfskText, KissAfsk1200, KissG3ruh9600, Cw, Sstv, Ft4];

    /// <summary>Crea il decoder per il nome (null se non esiste).</summary>
    public static IAudioDecoder? Create(string name, double sampleRate) => Normalize(name) switch
    {
        Ax25Afsk1200 => new Afsk1200Decoder(sampleRate),
        Ax25G3ruh9600 => new G3ruh9600Decoder(sampleRate),
        Bpsk1200 => new Bpsk1200Decoder(sampleRate),
        Cw => new CwDecoder(sampleRate),
        Sstv => new SstvDecoder(sampleRate),
        Ft4 => new Ft4Decoder(sampleRate),
        KissAfsk1200 => new Afsk1200Decoder(sampleRate, KissAfsk1200),
        KissG3ruh9600 => new G3ruh9600Decoder(sampleRate, name: KissG3ruh9600),
        AfskText => new AfskTextDecoder(sampleRate),
        _ => null,
    };

    /// <summary>
    /// Semibanda del passa-basso davanti al discriminatore FM dell'SDR: ±8 kHz per l'AFSK (deviazione
    /// ~3 kHz, toni fino a 2,2 kHz), ±12 kHz per il 9600 (Carson: 2·(3 + 4,8) kHz più margine per l'errore
    /// di frequenza residuo).
    /// </summary>
    public static double ChannelHalfBandHz(string name) => name is Ax25G3ruh9600 or KissG3ruh9600 ? 12000 : 8000;

    /// <summary>
    /// Decoder adatto al modo SatNOGS (e alla velocità, se nota). Restituisce il nome e, se non c'è un
    /// decoder pronto, una spiegazione (nome vuoto).
    /// </summary>
    public static (string Name, string Why) ForMode(string? mode, double? baud, int? noradId = null)
    {
        string m = (mode ?? "").Trim().ToUpperInvariant();
        if (m.Length == 0) return ("", "modo del trasmettitore non noto");
        // APRS è sempre AX.25: a 9600 bit/s in G3RUH, altrimenti AFSK 1200 (la frequenza terrestre, la ISS)
        if (m.StartsWith("APRS")) return (baud is 9600 ? Ax25G3ruh9600 : Ax25Afsk1200, "");
        if (m.StartsWith("AFSK") && (baud is null or 1200)) return (noradId is int id && TextSatellites.Contains(id) ? AfskText : Ax25Afsk1200, "");
        if (m == "FM" && baud is 1200) return (Ax25Afsk1200, "");
        if ((m.Contains("GMSK") || m.Contains("FSK")) && baud is null or 9600) return (Ax25G3ruh9600, "");
        if (m.Contains("GMSK") || m.Contains("FSK")) return ("", $"{mode} {baud} bd: decoder in arrivo");
        if (m == "BPSK" && baud is 1200) return (Bpsk1200, "");
        if (m.Contains("BPSK")) return ("", $"{mode} {baud} bd: decoder in arrivo");
        if (m == "CW") return (Cw, "");
        if (m == "SSTV") return (Sstv, "");
        if (m == "FT4") return (Ft4, "");
        if (m is "FM" or "FMN" or "USB" or "LSB" or "SSB") return ("", $"{mode}: fonia, nessun decoder");
        return ("", $"{mode}: nessun decoder");
    }
}

/// <summary>
/// Discriminatore FM per i decoder: dal canale complesso (già centrato sulla portante) ricava l'audio
/// senza deenfasi, alla stessa frequenza di campionamento. Passa-basso ±<c>halfBandHz</c> prima del
/// discriminatore a quadratura (arg z[n]·z*[n−1]), scalato in modo che 1,0 corrisponda a 5 kHz.
/// </summary>
public sealed class FmDiscriminator
{
    private readonly float[] _taps;
    private readonly float[] _hi, _hq;
    private int _pos;
    private float _li = 1, _lq;
    private float[] _out = [];
    private readonly float _gain;

    public double SampleRate { get; }

    public FmDiscriminator(double sampleRate, double halfBandHz = 8000)
    {
        SampleRate = sampleRate;
        int n = ((int)(sampleRate / halfBandHz * 4)) | 1;
        _taps = Decimator.LowPass(n, halfBandHz / sampleRate);
        _hi = new float[2 * n];
        _hq = new float[2 * n];
        _gain = (float)(sampleRate / (2 * Math.PI * 5000));
    }

    /// <summary>Audio per un blocco I,Q interlacciato (il buffer si riusa).</summary>
    public ReadOnlySpan<float> Process(ReadOnlySpan<float> iq)
    {
        int n = _taps.Length, m = iq.Length / 2;
        if (_out.Length < m) _out = new float[m];
        var taps = new ReadOnlySpan<float>(_taps);
        for (int k = 0; k < m; k++)
        {
            _hi[_pos] = _hi[_pos + n] = iq[2 * k];
            _hq[_pos] = _hq[_pos + n] = iq[2 * k + 1];
            if (++_pos == n) _pos = 0;
            float i = System.Numerics.Tensors.TensorPrimitives.Dot(taps, new ReadOnlySpan<float>(_hi, _pos, n));
            float q = System.Numerics.Tensors.TensorPrimitives.Dot(taps, new ReadOnlySpan<float>(_hq, _pos, n));
            float re = i * _li + q * _lq, im = q * _li - i * _lq;
            _li = i;
            _lq = q;
            _out[k] = MathF.Atan2(im, re) * _gain;
        }
        return new ReadOnlySpan<float>(_out, 0, m);
    }
}
