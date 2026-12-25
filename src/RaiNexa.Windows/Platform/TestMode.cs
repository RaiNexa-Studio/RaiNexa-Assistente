using RaiNexa.Core.Audio;

namespace RaiNexa.Windows.Platform;

/// <summary>
/// Switches used only by the automated end-to-end test (tests/RaiNexa.E2E). Nothing here
/// is active unless the RAINEXA_E2E environment variable is exactly "1".
/// - RAINEXA_DATA_DIR: use this folder instead of %APPDATA%\RaiNexa.
/// - RAINEXA_TEST_AUDIO: a 16 kHz mono PCM16 WAV played back instead of the microphone.
/// </summary>
internal static class TestMode
{
    public static bool IsEnabled { get; } = Environment.GetEnvironmentVariable("RAINEXA_E2E") == "1";

    public static string? DataDirectory =>
        IsEnabled && Environment.GetEnvironmentVariable("RAINEXA_DATA_DIR") is { Length: > 0 } dir ? dir : null;

    public static byte[]? LoadAudioPcm()
    {
        if (!IsEnabled || Environment.GetEnvironmentVariable("RAINEXA_TEST_AUDIO") is not { Length: > 0 } path) return null;
        return WavDecoder.ReadPcm16Mono(File.ReadAllBytes(path), AudioRecorder.SampleRate)
            ?? throw new InvalidDataException("RAINEXA_TEST_AUDIO must be a 16 kHz mono 16-bit PCM WAV file.");
    }
}
