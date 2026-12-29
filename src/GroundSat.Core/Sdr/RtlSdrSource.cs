// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace GroundSat.Core.Sdr;

/// <summary>Collegamento a librtlsdr (ramo RTL-SDR Blog, licenza GPL-2.0 o successiva): solo le funzioni che servono.</summary>
internal static unsafe partial class RtlSdrNative
{
    private const string Lib = "rtlsdr";

    [LibraryImport(Lib, EntryPoint = "rtlsdr_get_device_count")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial uint GetDeviceCount();
    [LibraryImport(Lib, EntryPoint = "rtlsdr_open")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int Open(out IntPtr device, uint index);
    [LibraryImport(Lib, EntryPoint = "rtlsdr_close")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int Close(IntPtr device);
    /// <summary>Tre stringhe di 256 byte al massimo.</summary>
    [LibraryImport(Lib, EntryPoint = "rtlsdr_get_usb_strings")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int GetUsbStrings(IntPtr device, byte* manufacturer, byte* product, byte* serial);
    [LibraryImport(Lib, EntryPoint = "rtlsdr_get_tuner_type")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int GetTunerType(IntPtr device);
    /// <summary>Guadagni del tuner in decimi di dB; con <paramref name="gains"/> nullo solo quanti sono.</summary>
    [LibraryImport(Lib, EntryPoint = "rtlsdr_get_tuner_gains")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int GetTunerGains(IntPtr device, int* gains);
    [LibraryImport(Lib, EntryPoint = "rtlsdr_set_tuner_gain_mode")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetTunerGainMode(IntPtr device, int manual);
    [LibraryImport(Lib, EntryPoint = "rtlsdr_set_tuner_gain")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetTunerGain(IntPtr device, int tenthsDb);
    [LibraryImport(Lib, EntryPoint = "rtlsdr_set_agc_mode")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetAgcMode(IntPtr device, int on);
    [LibraryImport(Lib, EntryPoint = "rtlsdr_set_sample_rate")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetSampleRate(IntPtr device, uint rate);
    [LibraryImport(Lib, EntryPoint = "rtlsdr_set_center_freq")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetCenterFreq(IntPtr device, uint hz);
    [LibraryImport(Lib, EntryPoint = "rtlsdr_set_bias_tee")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetBiasTee(IntPtr device, int on);
    [LibraryImport(Lib, EntryPoint = "rtlsdr_reset_buffer")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int ResetBuffer(IntPtr device);
    /// <summary>Riceve finché non si chiama <see cref="CancelAsync"/> o la chiavetta sparisce: non ritorna prima.</summary>
    [LibraryImport(Lib, EntryPoint = "rtlsdr_read_async")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int ReadAsync(IntPtr device, delegate* unmanaged[Cdecl]<byte*, uint, IntPtr, void> callback,
                                        IntPtr ctx, uint buffers, uint bufferBytes);
    [LibraryImport(Lib, EntryPoint = "rtlsdr_cancel_async")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int CancelAsync(IntPtr device);

    public static void Check(int r, string what)
    {
        if (r < 0) throw new IOException($"RTL-SDR: {what} (errore {r})");
    }
}

/// <summary>
/// Chiavetta RTL-SDR (RTL2832U con R820T, R828D, E4000…) con librtlsdr: campioni I/Q a 8 bit, guadagno manuale del tuner,
/// AGC dell'RTL2832U spento, bias-tee spento di predefinito. Su Windows serve il driver WinUSB (Zadig).
/// </summary>
public sealed unsafe class RtlSdrSource : ISdrSource
{
    /// <summary>
    /// Velocità offerte (I/Q al secondo): multipli esatti di 48 kS/s. Oltre 2,4 MS/s molte chiavette perdono campioni.
    /// </summary>
    public static IReadOnlyList<int> SampleRates { get; } = [960_000, 1_920_000, 2_400_000];
    public const int DefaultRate = 2_400_000;

    /// <summary>Passi del guadagno di GroundSat, gli stessi dell'Airspy (0…21).</summary>
    public const int GainSteps = 21;

    private const uint BufferBytes = 65536, Buffers = 32;     // 14 ms l'uno a 2,4 MS/s, mezzo secondo in tutto

    private static readonly float[] ToFloat = Enumerable.Range(0, 256).Select(b => (b - 127.5f) / 127.5f).ToArray();
    private static readonly string[] Tuners = ["", "E4000", "FC0012", "FC0013", "FC2580", "R820T", "R828D"];

    private IntPtr _dev;
    private GCHandle _self;
    private IqHandler? _handler;
    private Thread? _thread;
    private float[] _iq = [];
    private readonly int[] _gains;
    private double _ppm;

    public string Name { get; }
    public string Tuner { get; }
    public double SampleRate { get; }
    public long CenterHz { get; private set; }
    /// <summary>Falso anche quando la ricezione è finita da sola, perché la chiavetta è stata tolta.</summary>
    public bool Running => _thread is { IsAlive: true };

    /// <summary>Guadagno del tuner in uso (dB).</summary>
    public double GainDb { get; private set; }

    /// <summary>Chiavette collegate, anche senza il driver giusto.</summary>
    public static int DeviceCount() => (int)RtlSdrNative.GetDeviceCount();

    /// <param name="sampleRate">Campioni I/Q al secondo, uno di <see cref="SampleRates"/>.</param>
    /// <param name="gain">Passo 0…21, distribuito sui guadagni del tuner.</param>
    /// <param name="biasTee">Alimentazione in antenna, sulle chiavette che ce l'hanno (RTL-SDR Blog).</param>
    public RtlSdrSource(int sampleRate = DefaultRate, int gain = 14, bool biasTee = false)
    {
        if (!SampleRates.Contains(sampleRate)) throw new ArgumentException($"RTL-SDR: velocità {sampleRate} non disponibile");
        if (RtlSdrNative.GetDeviceCount() == 0) throw new IOException("RTL-SDR: nessuna chiavetta collegata");
        int r = RtlSdrNative.Open(out _dev, 0);
        if (r < 0)
        {
            _dev = IntPtr.Zero;
            throw new IOException("RTL-SDR: " + OpenError(r));
        }
        try
        {
            RtlSdrNative.Check(RtlSdrNative.SetSampleRate(_dev, (uint)sampleRate), "velocità");
            SampleRate = sampleRate;
            int n = RtlSdrNative.GetTunerGains(_dev, null);
            _gains = new int[Math.Max(0, n)];
            if (n > 0)
                fixed (int* p = _gains) RtlSdrNative.GetTunerGains(_dev, p);
            RtlSdrNative.Check(RtlSdrNative.SetTunerGainMode(_dev, 1), "guadagno manuale");
            RtlSdrNative.Check(RtlSdrNative.SetAgcMode(_dev, 0), "AGC");
            SetGain(gain);
            // se si chiede acceso un errore va detto; spegnerlo dove non c'è non è un problema
            int bias = RtlSdrNative.SetBiasTee(_dev, biasTee ? 1 : 0);
            if (biasTee) RtlSdrNative.Check(bias, "bias-tee");

            int t = RtlSdrNative.GetTunerType(_dev);
            Tuner = t > 0 && t < Tuners.Length ? Tuners[t] : "tuner sconosciuto";
            Name = $"RTL-SDR {ReadSerial()}".TrimEnd();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Errori di libusb all'apertura, detti in modo che si sappia che cosa fare.</summary>
    internal static string OpenError(int code) => code switch
    {
        -3 or -6 => $"chiavetta già in uso da un altro programma (errore {code})",
        -5 or -12 => $"manca il driver WinUSB: installalo con Zadig (errore {code})",
        _ => $"la chiavetta non si apre (errore {code})",
    };

    private string ReadSerial()
    {
        var buf = stackalloc byte[3 * 256];
        new Span<byte>(buf, 3 * 256).Clear();
        if (RtlSdrNative.GetUsbStrings(_dev, buf, buf + 256, buf + 512) < 0) return "";
        var s = new ReadOnlySpan<byte>(buf + 512, 256);
        int end = s.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? s : s[..end]).Trim();
    }

    /// <summary>Guadagno del tuner (decimi di dB) per il passo 0…21: dal minimo al massimo della tabella; 0 se è vuota.</summary>
    internal static int GainFor(IReadOnlyList<int> gains, int step)
    {
        if (gains.Count == 0) return 0;
        double k = Math.Clamp(step, 0, GainSteps) / (double)GainSteps;
        return gains[(int)Math.Round(k * (gains.Count - 1))];
    }

    /// <summary>Campioni a 8 bit senza segno (127,5 = zero) in virgola mobile ±1.</summary>
    internal static void Convert(ReadOnlySpan<byte> raw, Span<float> iq)
    {
        for (int k = 0; k < raw.Length; k++) iq[k] = ToFloat[raw[k]];
    }

    public void SetCenter(long hz)
    {
        RtlSdrNative.Check(RtlSdrNative.SetCenterFreq(_dev, (uint)ClockCorrection.HardwareHz(hz, _ppm)), "frequenza");
        CenterHz = hz;
    }

    /// <summary>Come per l'Airspy: si corregge la sintonia, in frazioni di ppm (librtlsdr accetta solo ppm interi).</summary>
    public double PpmCorrection
    {
        get => _ppm;
        set
        {
            _ppm = value;
            if (CenterHz > 0) SetCenter(CenterHz);
        }
    }

    /// <summary>Spegne l'alimentazione in antenna; sulle chiavette che non ce l'hanno non fa nulla.</summary>
    public void BiasTeeOff() => RtlSdrNative.SetBiasTee(_dev, 0);

    public void SetGain(int step)
    {
        if (_gains.Length == 0) return;
        int g = GainFor(_gains, step);
        RtlSdrNative.Check(RtlSdrNative.SetTunerGain(_dev, g), "guadagno");
        GainDb = g / 10.0;
    }

    public void Start(IqHandler handler)
    {
        if (_thread is not null) return;
        RtlSdrNative.Check(RtlSdrNative.ResetBuffer(_dev), "avvio");
        _handler = handler;
        _self = GCHandle.Alloc(this);
        var (dev, ctx) = (_dev, GCHandle.ToIntPtr(_self));
        _thread = new Thread(() => RtlSdrNative.ReadAsync(dev, &OnSamples, ctx, Buffers, BufferBytes))
        {
            IsBackground = true, Name = "RtlSdr", Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSamples(byte* data, uint length, IntPtr ctx)
    {
        try
        {
            if (GCHandle.FromIntPtr(ctx).Target is not RtlSdrSource src || src._handler is not { } h) return;
            int n = (int)length & ~1;
            if (src._iq.Length < n) src._iq = new float[n];
            Convert(new ReadOnlySpan<byte>(data, n), src._iq);
            h(src._iq.AsSpan(0, n), 0);                      // librtlsdr non dice se si sono persi campioni
        }
        catch
        {
            // un'eccezione non deve mai attraversare il codice nativo
        }
    }

    public void Stop()
    {
        if (_thread is not { } t) return;
        // subito dopo l'avvio la lettura può non essere ancora partita, e allora l'annullamento non vale: si ripete
        do RtlSdrNative.CancelAsync(_dev);
        while (!t.Join(50));
        _thread = null;
        _handler = null;
        if (_self.IsAllocated) _self.Free();
    }

    public void Dispose()
    {
        Stop();
        if (_dev == IntPtr.Zero) return;
        RtlSdrNative.Close(_dev);
        _dev = IntPtr.Zero;
    }
}
