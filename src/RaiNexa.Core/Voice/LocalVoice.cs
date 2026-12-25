using System.Buffers.Binary;
using System.Formats.Tar;
using System.Security.Cryptography;
using RaiNexa.Core.Audio;
using ICSharpCode.SharpZipLib.BZip2;
using SherpaOnnx;

namespace RaiNexa.Core.Voice;

/// <summary>Speech to text on this PC (25 European languages, Portuguese included). Nothing leaves the computer.</summary>
public sealed class LocalEars : IDisposable
{
    public const int SampleRate = 16000;
    private const int FrameBytes = SampleRate / 20 * 2;
    private const int LongestPieceFrames = 20 * 20;
    private readonly OfflineRecognizer _recognizer;
    private readonly float[] _leadIn;
    private readonly Lock _lock = new();
    private bool _disposed;

    /// <param name="words">Names and unusual words to listen for.</param>
    public LocalEars(string folder, IEnumerable<string> words)
    {
        using (var source = typeof(LocalEars).Assembly.GetManifestResourceStream("lead-in.pcm")!)
        using (var copy = new MemoryStream())
        {
            source.CopyTo(copy);
            _leadIn = Samples(copy.ToArray());
        }

        var hotwords = Path.Combine(folder, "palavras.txt");
        File.WriteAllLines(hotwords, words.Select(w => new string(w.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-').ToArray()).Trim()).Where(w => w.Length > 1).Distinct().DefaultIfEmpty("Rainexa"));
        var path = Path.Combine(folder, VoiceModels.Ears.Name);
        var config = new OfflineRecognizerConfig();
        config.ModelConfig.Transducer.Encoder = Path.Combine(path, "encoder.int8.onnx");
        config.ModelConfig.Transducer.Decoder = Path.Combine(path, "decoder.int8.onnx");
        config.ModelConfig.Transducer.Joiner = Path.Combine(path, "joiner.int8.onnx");
        config.ModelConfig.Tokens = Path.Combine(path, "tokens.txt");
        config.ModelConfig.ModelType = "nemo_transducer";
        config.ModelConfig.ModelingUnit = "bpe";
        config.ModelConfig.BpeVocab = Path.Combine(path, "bpe.vocab");
        config.DecodingMethod = "modified_beam_search";
        config.HotwordsFile = hotwords;
        config.HotwordsScore = 3;
        config.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        _recognizer = new OfflineRecognizer(config);
    }

    /// <param name="pcm">16 kHz mono PCM16. Long recordings are cut at quiet points.</param>
    public string Transcribe(ReadOnlySpan<byte> pcm)
    {
        var text = new List<string>();
        while (pcm.Length >= FrameBytes)
        {
            var length = PieceLength(pcm);
            var samples = Samples(pcm[..length]);
            pcm = pcm[length..];
            lock (_lock)
            {
                if (_disposed) return "";
                // The model guesses the language from the sound, and gets short orders wrong. Hearing a sentence
                // in Portuguese first settles it. Sometimes it then takes the talk as finished and writes nothing more.
                var piece = Recognize(samples, _leadIn);
                if (piece.Length == 0) piece = Recognize(samples, []);
                if (piece.Length != 0) text.Add(piece);
            }
        }

        return string.Join(' ', text);
    }

    /// <param name="leadIn">Heard first, then cut from the result by its time.</param>
    private string Recognize(float[] samples, float[] leadIn)
    {
        using var stream = _recognizer.CreateStream();
        stream.AcceptWaveform(SampleRate, [.. leadIn, .. samples]);
        _recognizer.Decode(stream);
        var result = stream.Result;
        if (result.Tokens is not { Length: > 0 } || result.Timestamps is null) return ""; // Null when there are no words.
        var own = result.Tokens.Zip(result.Timestamps).Where(t => t.Second >= ((float)leadIn.Length / SampleRate) - 0.1f).Select(t => t.First);
        return string.Concat(own).Trim(' ', '.', '?', '!', ',');
    }

    private static float[] Samples(ReadOnlySpan<byte> pcm)
    {
        var samples = new float[pcm.Length / 2];
        for (var i = 0; i < samples.Length; i++) samples[i] = BinaryPrimitives.ReadInt16LittleEndian(pcm[(i * 2)..]) / 32768f;
        return samples;
    }

    private static int PieceLength(ReadOnlySpan<byte> pcm)
    {
        if (pcm.Length <= LongestPieceFrames * FrameBytes) return pcm.Length & ~1;
        var quietest = LongestPieceFrames;
        var level = float.MaxValue;
        for (var frame = LongestPieceFrames - 100; frame < LongestPieceFrames; frame++)
        {
            var rms = WavEncoder.Rms(pcm.Slice(frame * FrameBytes, FrameBytes).ToArray());
            if (rms >= level) continue;
            level = rms;
            quietest = frame;
        }

        return (quietest * FrameBytes) + (FrameBytes / 2);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _recognizer.Dispose();
        }
    }
}

/// <summary>The speech models, downloaded once from their public release page and checked against a fixed digest.</summary>
public static class VoiceModels
{
    public sealed record Package(string Name, string Url, string Sha256, long Size);

    /// <summary>The share of the progress at which the download is over and unpacking begins.</summary>
    public const double Unpacking = 0.7;

    private const string Releases = "https://github.com/k2-fsa/sherpa-onnx/releases/download/";

    public static Package Ears { get; } = new("sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8",
        Releases + "asr-models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8.tar.bz2", "daf34ca320386195087cf4a8fe1080b50cc3da2a5648a6a06291f69be5ca18e8", 488343609);

    public static bool Installed(string folder, Package package) => Directory.Exists(Path.Combine(folder, package.Name));

    /// <summary>Downloads what is missing. An interrupted download continues where it stopped.</summary>
    /// <param name="progress">0 to 1 over all packages.</param>
    public static async Task InstallAsync(string folder, IReadOnlyList<Package> packages, HttpClient http, IProgress<double>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var total = (double)packages.Sum(p => p.Size);
        var before = 0L;
        foreach (var package in packages)
        {
            if (!Installed(folder, package))
            {
                var start = before;
                await InstallAsync(folder, package, http, bytes => progress?.Report((start + bytes) / total), ct).ConfigureAwait(false);
            }

            before += package.Size;
            progress?.Report(before / total);
        }
    }

    private static async Task InstallAsync(string folder, Package package, HttpClient http, Action<long> progress, CancellationToken ct)
    {
        var file = Path.Combine(folder, package.Name + ".part");
        await DownloadAsync(package, file, http, bytes => progress((long)(bytes * Unpacking)), ct).ConfigureAwait(false);
        await using (var check = File.OpenRead(file))
        {
            var digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(check, ct).ConfigureAwait(false));
            if (digest != package.Sha256)
            {
                check.Close();
                File.Delete(file);
                throw new InvalidDataException("O arquivo de voz chegou corrompido. Tente de novo.");
            }
        }

        // Unpacked aside and renamed at the end, so a half-unpacked model is never used.
        var staging = Path.Combine(folder, package.Name + ".tmp");
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        await using (var packed = File.OpenRead(file))
        await using (var tar = new BZip2InputStream(packed))
        {
            // This takes minutes on a slow PC, so it is shown as well.
            var unpacking = Task.Run(() => TarFile.ExtractToDirectory(tar, staging, overwriteFiles: true), ct);
            while (await Task.WhenAny(unpacking, Task.Delay(500, CancellationToken.None)).ConfigureAwait(false) != unpacking)
            {
                progress((long)((package.Size * Unpacking) + (packed.Position * (1 - Unpacking))));
            }

            await unpacking.ConfigureAwait(false);
        }

        Directory.Move(Path.Combine(staging, package.Name), Path.Combine(folder, package.Name));
        Directory.Delete(staging, recursive: true);
        File.Delete(file);
    }

    private static async Task DownloadAsync(Package package, string file, HttpClient http, Action<long> progress, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var have = File.Exists(file) ? new FileInfo(file).Length : 0;
                if (have >= package.Size) return;
                using var request = new HttpRequestMessage(HttpMethod.Get, package.Url);
                if (have > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var resumed = response.StatusCode == System.Net.HttpStatusCode.PartialContent;
                await using var target = new FileStream(file, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None);
                await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                var buffer = new byte[1 << 17];
                var written = resumed ? have : 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct).AsTask().WaitAsync(TimeSpan.FromSeconds(60), ct).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    written += read;
                    progress(written);
                }

                if (written >= package.Size) return;
                throw new IOException("A conexão caiu durante o download.");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException && attempt < 6)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt * 3), ct).ConfigureAwait(false);
            }
        }
    }
}
