using System.Runtime.InteropServices;
using RaiNexa.Core.Audio;

namespace RaiNexa.Windows.Platform;

/// <summary>Records what the PC is playing (WASAPI loopback) as 16 kHz mono PCM16, for video lessons.</summary>
internal static class LoopbackRecorder
{
    private const int SampleRate = 16000;
    private const uint Loopback = 0x00020000, AutoConvert = 0x80000000, DefaultQuality = 0x08000000;

    /// <summary>Returns a WAV file, or null when nothing was playing.</summary>
    public static Task<byte[]?> RecordAsync(TimeSpan duration, CancellationToken ct) => Task.Run(() => Record(duration, ct), ct);

    private static byte[]? Record(TimeSpan duration, CancellationToken ct)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0, 1, out var device));
        var clientId = typeof(IAudioClient).GUID;
        Marshal.ThrowExceptionForHR(device!.Activate(ref clientId, 1, IntPtr.Zero, out var clientObject));
        var client = (IAudioClient)clientObject!;
        var format = new WaveFormat { Tag = 1, Channels = 1, Rate = SampleRate, BytesPerSecond = SampleRate * 2, BlockAlign = 2, Bits = 16 };
        Marshal.ThrowExceptionForHR(client.Initialize(0, Loopback | AutoConvert | DefaultQuality, 10_000_000, 0, ref format, IntPtr.Zero));
        var captureId = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(client.GetService(ref captureId, out var captureObject));
        var capture = (IAudioCaptureClient)captureObject!;

        using var pcm = new MemoryStream();
        var heard = false;
        Marshal.ThrowExceptionForHR(client.Start());
        try
        {
            var end = DateTime.UtcNow + duration;
            while (DateTime.UtcNow < end)
            {
                ct.ThrowIfCancellationRequested();
                Thread.Sleep(50);
                while (capture.GetNextPacketSize(out var frames) == 0 && frames > 0)
                {
                    Marshal.ThrowExceptionForHR(capture.GetBuffer(out var data, out frames, out var flags, out _, out _));
                    var chunk = new byte[frames * 2];
                    if ((flags & 2) == 0) Marshal.Copy(data, chunk, 0, chunk.Length); // 2 = silent buffer
                    heard |= chunk.Any(b => b != 0);
                    pcm.Write(chunk);
                    Marshal.ThrowExceptionForHR(capture.ReleaseBuffer(frames));
                }
            }
        }
        finally
        {
            client.Stop();
        }

        return heard ? WavEncoder.Encode(pcm.ToArray(), SampleRate) : null;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag;
        public ushort Channels;
        public uint Rate;
        public uint BytesPerSecond;
        public ushort BlockAlign;
        public ushort Bits;
        public ushort ExtraSize;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject
    {
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? instance);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, ref WaveFormat format, IntPtr sessionId);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong counterPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
