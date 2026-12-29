// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GroundSat.Core.Sdr;

/// <summary>Collegamento a libairspy (airspyone_host, licenza BSD): solo le funzioni che servono.</summary>
internal static unsafe partial class AirspyNative
{
    private const string Lib = "airspy";

    public const int Success = 0;
    public const int SampleFloat32Iq = 0;

    [StructLayout(LayoutKind.Sequential)]
    public struct Transfer
    {
        public IntPtr Device;
        public IntPtr Ctx;
        public float* Samples;
        public int SampleCount;
        public ulong DroppedSamples;
        public int SampleType;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct LibVersion { public uint Major, Minor, Revision; }

    [StructLayout(LayoutKind.Sequential)]
    public struct PartIdSerial
    {
        public uint PartId0, PartId1;
        public uint Serial0, Serial1, Serial2, Serial3;
    }

    [LibraryImport(Lib, EntryPoint = "airspy_lib_version")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void LibVersionGet(out LibVersion v);
    [LibraryImport(Lib, EntryPoint = "airspy_init")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int Init();
    [LibraryImport(Lib, EntryPoint = "airspy_exit")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int Exit();
    [LibraryImport(Lib, EntryPoint = "airspy_open")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int Open(out IntPtr device);
    [LibraryImport(Lib, EntryPoint = "airspy_close")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int Close(IntPtr device);
    [LibraryImport(Lib, EntryPoint = "airspy_get_samplerates")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int GetSampleRates(IntPtr device, uint* buffer, uint len);
    [LibraryImport(Lib, EntryPoint = "airspy_set_samplerate")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetSampleRate(IntPtr device, uint rate);
    [LibraryImport(Lib, EntryPoint = "airspy_set_sample_type")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetSampleType(IntPtr device, int type);
    [LibraryImport(Lib, EntryPoint = "airspy_set_freq")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetFreq(IntPtr device, uint hz);
    [LibraryImport(Lib, EntryPoint = "airspy_set_linearity_gain")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetLinearityGain(IntPtr device, byte value);
    [LibraryImport(Lib, EntryPoint = "airspy_set_sensitivity_gain")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetSensitivityGain(IntPtr device, byte value);
    [LibraryImport(Lib, EntryPoint = "airspy_set_rf_bias")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetRfBias(IntPtr device, byte value);
    [LibraryImport(Lib, EntryPoint = "airspy_set_packing")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SetPacking(IntPtr device, byte value);
    [LibraryImport(Lib, EntryPoint = "airspy_start_rx")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int StartRx(IntPtr device, delegate* unmanaged[Cdecl]<Transfer*, int> callback, IntPtr ctx);
    [LibraryImport(Lib, EntryPoint = "airspy_stop_rx")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int StopRx(IntPtr device);
    [LibraryImport(Lib, EntryPoint = "airspy_board_partid_serialno_read")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int ReadSerial(IntPtr device, out PartIdSerial s);
    [LibraryImport(Lib, EntryPoint = "airspy_error_name")] [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr ErrorName(int code);

    public static void Check(int r, string what)
    {
        if (r == Success) return;
        string name = Marshal.PtrToStringAnsi(ErrorName(r)) ?? r.ToString();
        throw new IOException($"Airspy: {what} ({name})");
    }
}

/// <summary>Preset di guadagno dell'Airspy, come in SDR#.</summary>
public enum AirspyGainMode { Linearity, Sensitivity }

/// <summary>
/// Airspy R2 / Mini con libairspy: I/Q float32 alla frequenza scelta (R2: 2,5 o 10 MS/s),
/// campioni a 12 bit impacchettati sulla USB, guadagno a preset 0…21, bias-tee spento di predefinito.
/// </summary>
public sealed unsafe class AirspySource : ISdrSource
{
    private static readonly object InitLock = new();
    private static int _initCount;

    private IntPtr _dev;
    private GCHandle _self;
    private IqHandler? _handler;
    private AirspyGainMode _gainMode;
    private int _gain;

    public string Name { get; }
    public double SampleRate { get; }
    public long CenterHz { get; private set; }
    public bool Running { get; private set; }
    public string Serial { get; }

    /// <summary>Velocità disponibili (I/Q al secondo) del primo Airspy collegato.</summary>
    public IReadOnlyList<uint> SampleRates { get; }

    public static string LibraryVersion()
    {
        AirspyNative.LibVersionGet(out var v);
        return $"{v.Major}.{v.Minor}.{v.Revision}";
    }

    /// <param name="sampleRate">Campioni I/Q al secondo (0 = la più bassa disponibile).</param>
    /// <param name="gainMode">Preset di guadagno.</param>
    /// <param name="gain">Passo 0…21.</param>
    /// <param name="biasTee">Alimentazione in antenna (spenta se non c'è un LNA da alimentare).</param>
    public AirspySource(uint sampleRate = 0, AirspyGainMode gainMode = AirspyGainMode.Linearity, int gain = 12, bool biasTee = false)
    {
        lock (InitLock)
        {
            if (_initCount++ == 0) AirspyNative.Check(AirspyNative.Init(), "inizializzazione");
        }
        try
        {
            AirspyNative.Check(AirspyNative.Open(out _dev), "nessun Airspy collegato o già in uso");
            uint n;
            AirspyNative.Check(AirspyNative.GetSampleRates(_dev, &n, 0), "lettura velocità");
            var rates = new uint[n];
            fixed (uint* p = rates) AirspyNative.Check(AirspyNative.GetSampleRates(_dev, p, n), "lettura velocità");
            SampleRates = rates.OrderBy(r => r).ToArray();
            uint rate = sampleRate == 0 ? SampleRates[0] : sampleRate;
            if (!SampleRates.Contains(rate)) throw new ArgumentException($"Airspy: velocità {rate} non disponibile");
            AirspyNative.Check(AirspyNative.SetSampleType(_dev, AirspyNative.SampleFloat32Iq), "tipo campioni");
            AirspyNative.Check(AirspyNative.SetSampleRate(_dev, rate), "velocità");
            AirspyNative.Check(AirspyNative.SetPacking(_dev, 1), "impacchettamento");
            AirspyNative.Check(AirspyNative.SetRfBias(_dev, (byte)(biasTee ? 1 : 0)), "bias-tee");
            SampleRate = rate;
            _gainMode = gainMode;
            SetGain(gain);
            Serial = AirspyNative.ReadSerial(_dev, out var s) == AirspyNative.Success ? $"{s.Serial2:X8}{s.Serial3:X8}" : "?";
            Name = $"Airspy {Serial[^8..]}";
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void SetCenter(long hz)
    {
        AirspyNative.Check(AirspyNative.SetFreq(_dev, (uint)ClockCorrection.HardwareHz(hz, _ppm)), "frequenza");
        CenterHz = hz;
    }

    private double _ppm;
    public double PpmCorrection
    {
        get => _ppm;
        set
        {
            _ppm = value;
            if (CenterHz > 0) SetCenter(CenterHz);
        }
    }

    /// <summary>Guadagno fisso: tutti e due i preset di libairspy spengono gli AGC di LNA e mixer.</summary>
    public void SetGain(int step)
    {
        _gain = Math.Clamp(step, 0, 21);
        AirspyNative.Check(_gainMode == AirspyGainMode.Linearity
            ? AirspyNative.SetLinearityGain(_dev, (byte)_gain)
            : AirspyNative.SetSensitivityGain(_dev, (byte)_gain), "guadagno");
    }

    public void SetGainMode(AirspyGainMode mode)
    {
        _gainMode = mode;
        SetGain(_gain);
    }

    public void SetBiasTee(bool on) => AirspyNative.Check(AirspyNative.SetRfBias(_dev, (byte)(on ? 1 : 0)), "bias-tee");

    public void Start(IqHandler handler)
    {
        if (Running) return;
        _handler = handler;
        _self = GCHandle.Alloc(this);
        AirspyNative.Check(AirspyNative.StartRx(_dev, &OnSamples, GCHandle.ToIntPtr(_self)), "avvio");
        Running = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnSamples(AirspyNative.Transfer* t)
    {
        try
        {
            if (GCHandle.FromIntPtr(t->Ctx).Target is AirspySource src && src._handler is { } h)
                h(new ReadOnlySpan<float>(t->Samples, t->SampleCount * 2), (long)t->DroppedSamples);
        }
        catch
        {
            // un'eccezione non deve mai attraversare il codice nativo
        }
        return 0;
    }

    public void Stop()
    {
        if (!Running) return;
        AirspyNative.StopRx(_dev);
        Running = false;
        if (_self.IsAllocated) _self.Free();
    }

    public void Dispose()
    {
        Stop();
        if (_dev != IntPtr.Zero) { AirspyNative.Close(_dev); _dev = IntPtr.Zero; }
        lock (InitLock)
        {
            if (_initCount > 0 && --_initCount == 0) AirspyNative.Exit();
        }
    }
}
