using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using OAO.Engine.Interop;

namespace OAO.Engine;

public enum AudioKind { Desktop, Mic, Other }

/// <summary>
/// One row of the audio mixer: an audio source with its volume, mute and a live meter.
/// The meter is fed by libobs on its audio thread; <see cref="Peak"/> is just "the latest values", read whenever.
/// </summary>
public sealed unsafe class AudioChannel : IDisposable
{
    public string Id { get; }
    public string Name { get; }
    public AudioKind Kind { get; }
    internal nint Source { get; }

    private nint _meter;
    private GCHandle _self;
    private float _peakL = float.NegativeInfinity, _peakR = float.NegativeInfinity;

    internal AudioChannel(string id, string name, AudioKind kind, nint source)
    {
        Id = id;
        Name = name;
        Kind = kind;
        Source = source;
        _meter = Obs.obs_volmeter_create(ObsFaderType.Log);
        _self = GCHandle.Alloc(this);
        Obs.obs_volmeter_attach_source(_meter, source);
        Obs.obs_volmeter_add_callback(_meter, &OnLevels, GCHandle.ToIntPtr(_self));
    }

    /// <summary>Fader position in dB (0 = unchanged, −∞ = silent).</summary>
    public float VolumeDb
    {
        get => MulToDb(Obs.obs_source_get_volume(Source));
        set => Obs.obs_source_set_volume(Source, DbToMul(value));
    }

    public bool Muted
    {
        get => Obs.obs_source_muted(Source);
        set => Obs.obs_source_set_muted(Source, value);
    }

    /// <summary>Latest peak level per side in dBFS (−∞ … 0).</summary>
    public (float Left, float Right) Peak => (Volatile.Read(ref _peakL), Volatile.Read(ref _peakR));

    public static float DbToMul(float db) => db <= -96f ? 0f : MathF.Pow(10f, db / 20f);
    public static float MulToDb(float mul) => mul <= 0f ? float.NegativeInfinity : 20f * MathF.Log10(mul);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnLevels(nint param, float* magnitude, float* peak, float* inputPeak)
    {
        try
        {
            if (GCHandle.FromIntPtr(param).Target is not AudioChannel c) return;
            Volatile.Write(ref c._peakL, peak[0]);
            Volatile.Write(ref c._peakR, float.IsNaN(peak[1]) ? peak[0] : peak[1]); // mono sources only fill [0]
        }
        catch { }
    }

    public void Dispose()
    {
        if (_meter == 0) return;
        Obs.obs_volmeter_remove_callback(_meter, &OnLevels, GCHandle.ToIntPtr(_self));
        Obs.obs_volmeter_destroy(_meter);
        _meter = 0;
        _self.Free();
    }
}
