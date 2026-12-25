using System.Runtime.InteropServices;

namespace RaiNexa.Windows.Platform;

/// <summary>A muted PC gives no lesson to listen to. This turns the sound on, low, and puts it back afterwards.</summary>
internal sealed class SpeakerSound : IDisposable
{
    private const float Low = 0.1f;

    private readonly IAudioEndpointVolume _volume;
    private readonly bool _muted;
    private readonly float _level;

    private SpeakerSound(IAudioEndpointVolume volume, bool muted, float level) => (_volume, _muted, _level) = (volume, muted, level);

    /// <returns>Null when the sound was already on, or when this PC does not let it be changed.</returns>
    public static SpeakerSound? TurnOn()
    {
        try
        {
            var enumerator = (LoopbackRecorder.IMMDeviceEnumerator)new LoopbackRecorder.MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out var device) != 0 || device is null) return null;
            var id = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref id, 1, IntPtr.Zero, out var found) != 0 || found is not IAudioEndpointVolume volume) return null;
            if (volume.GetMute(out var muted) != 0 || volume.GetMasterVolumeLevelScalar(out var level) != 0 || (!muted && level >= 0.01f)) return null;
            var before = new SpeakerSound(volume, muted, level);
            var context = Guid.Empty;
            // The level goes first, so that a PC muted at full volume does not shout.
            _ = volume.SetMasterVolumeLevelScalar(Low, ref context);
            _ = volume.SetMute(false, ref context);
            return before;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { return null; }
    }

    public void Dispose()
    {
        try
        {
            var context = Guid.Empty;
            // Changed by the user meanwhile: then it stays as they left it.
            if (_volume.GetMasterVolumeLevelScalar(out var now) != 0 || Math.Abs(now - Low) > 0.02f) return;
            _ = _volume.SetMute(_muted, ref context);
            _ = _volume.SetMasterVolumeLevelScalar(_level, ref context);
        }
        catch (COMException) { } // The speaker was unplugged.
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float decibels, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float decibels);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float decibels, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float decibels);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}
