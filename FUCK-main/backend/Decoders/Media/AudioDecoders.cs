using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

/// <summary>
/// Base class for Audio Decoders using FFmpeg/FFprobe
/// </summary>
public abstract class AudioDecoderBase : IDecoder
{
    public abstract string Name { get; }
    public abstract string[] FileExtensions { get; }
    public string Category => "MediaAudio";
    public bool CanExecute => true; // Can play/convert
    public bool CanCompile => true; // Can transcode
    
    protected abstract string CodecName { get; }
    protected abstract string MimeType { get; }

    public virtual async Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        // Content is expected to be a file path or base64 encoded audio
        var filePath = content.Trim();
        
        if (!File.Exists(filePath))
        {
            // Try to decode as base64
            if (IsBase64(content))
            {
                var tempFile = Path.Combine(Path.GetTempPath(), $"audio_{Guid.NewGuid():N}.{FileExtensions[0]}");
                try
                {
                    var bytes = Convert.FromBase64String(content);
                    await File.WriteAllBytesAsync(tempFile, bytes);
                    filePath = tempFile;
                }
                catch
                {
                    return new DecodeResult(false, "", "Invalid base64 audio data");
                }
            }
            else
            {
                return new DecodeResult(true, content, null, new Dictionary<string, object>
                {
                    ["codec"] = CodecName,
                    ["mimeType"] = MimeType,
                    ["note"] = "Provide file path or base64 data for full analysis"
                });
            }
        }

        var metadata = await ExtractMetadataAsync(filePath);
        return new DecodeResult(true, filePath, null, metadata);
    }

    public virtual async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var filePath = content.Trim();
        var action = options?.Arguments?.FirstOrDefault() ?? "info";

        return action.ToLower() switch
        {
            "info" => new ExecuteResult(true, await GetDetailedInfoAsync(filePath)),
            "waveform" => new ExecuteResult(true, await GenerateWaveformDataAsync(filePath)),
            "spectrum" => new ExecuteResult(true, await GenerateSpectrumDataAsync(filePath)),
            _ => new ExecuteResult(false, "", $"Unknown action: {action}")
        };
    }

    public virtual async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var inputPath = content.Trim();
        if (!File.Exists(inputPath))
            return new CompileResult(false, "", "Input file not found");

        var outputFormat = options?.Configuration ?? "wav";
        var outputPath = Path.Combine(Path.GetTempPath(), $"converted_{Guid.NewGuid():N}.{outputFormat}");

        try
        {
            var args = $"-i \"{inputPath}\" -y \"{outputPath}\"";
            var result = await RunFFmpegAsync(args);

            if (result.ExitCode == 0 && File.Exists(outputPath))
            {
                var binary = await File.ReadAllBytesAsync(outputPath);
                return new CompileResult(true, $"Converted to {outputFormat}", Binary: binary);
            }

            return new CompileResult(false, result.Output, result.Error);
        }
        finally
        {
            try { File.Delete(outputPath); } catch { }
        }
    }

    public virtual ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        if (string.IsNullOrWhiteSpace(content))
            issues.Add(new ValidationIssue("AUD001", "No audio data provided"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public virtual string GetTemplate(string name) => $"Provide path to {CodecName} audio file or base64 encoded data";

    protected async Task<Dictionary<string, object>> ExtractMetadataAsync(string filePath)
    {
        var result = await RunFFprobeAsync($"-v quiet -print_format json -show_format -show_streams \"{filePath}\"");
        
        var metadata = new Dictionary<string, object>
        {
            ["codec"] = CodecName,
            ["mimeType"] = MimeType,
            ["filePath"] = filePath
        };

        if (result.ExitCode == 0 && !string.IsNullOrEmpty(result.Output))
        {
            try
            {
                var json = JsonDocument.Parse(result.Output);
                
                if (json.RootElement.TryGetProperty("format", out var format))
                {
                    if (format.TryGetProperty("duration", out var dur))
                        metadata["duration"] = dur.GetString();
                    if (format.TryGetProperty("size", out var size))
                        metadata["fileSize"] = size.GetString();
                    if (format.TryGetProperty("bit_rate", out var br))
                        metadata["bitRate"] = br.GetString();
                    if (format.TryGetProperty("tags", out var tags))
                    {
                        var tagDict = new Dictionary<string, string>();
                        foreach (var tag in tags.EnumerateObject())
                            tagDict[tag.Name] = tag.Value.GetString() ?? "";
                        metadata["tags"] = tagDict;
                    }
                }

                if (json.RootElement.TryGetProperty("streams", out var streams))
                {
                    var audioStream = streams.EnumerateArray()
                        .FirstOrDefault(s => s.TryGetProperty("codec_type", out var ct) && ct.GetString() == "audio");
                    
                    if (audioStream.ValueKind != JsonValueKind.Undefined)
                    {
                        if (audioStream.TryGetProperty("codec_name", out var cn))
                            metadata["audioCodec"] = cn.GetString();
                        if (audioStream.TryGetProperty("sample_rate", out var sr))
                            metadata["sampleRate"] = sr.GetString();
                        if (audioStream.TryGetProperty("channels", out var ch))
                            metadata["channels"] = ch.GetInt32();
                        if (audioStream.TryGetProperty("channel_layout", out var cl))
                            metadata["channelLayout"] = cl.GetString();
                    }
                }
            }
            catch { }
        }

        return metadata;
    }

    protected async Task<string> GetDetailedInfoAsync(string filePath)
    {
        var result = await RunFFprobeAsync($"-v quiet -print_format json -show_format -show_streams \"{filePath}\"");
        return result.ExitCode == 0 ? result.Output : $"Error: {result.Error}";
    }

    protected async Task<string> GenerateWaveformDataAsync(string filePath)
    {
        // Generate waveform data using FFmpeg
        var result = await RunFFmpegAsync($"-i \"{filePath}\" -filter_complex \"showwavespic=s=640x120:colors=blue\" -frames:v 1 -f image2 pipe:1");
        if (result.ExitCode == 0)
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(result.Output));
        return $"Waveform generation failed: {result.Error}";
    }

    protected async Task<string> GenerateSpectrumDataAsync(string filePath)
    {
        var result = await RunFFmpegAsync($"-i \"{filePath}\" -lavfi showspectrumpic=s=640x480 -frames:v 1 -f image2 pipe:1");
        if (result.ExitCode == 0)
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(result.Output));
        return $"Spectrum generation failed: {result.Error}";
    }

    protected bool IsBase64(string content)
    {
        if (string.IsNullOrEmpty(content) || content.Length % 4 != 0)
            return false;
        return Regex.IsMatch(content, @"^[A-Za-z0-9+/]*={0,2}$");
    }

    protected async Task<(int ExitCode, string Output, string Error)> RunFFmpegAsync(string arguments, int timeoutSeconds = 60)
    {
        return await RunProcessAsync("ffmpeg", arguments, timeoutSeconds);
    }

    protected async Task<(int ExitCode, string Output, string Error)> RunFFprobeAsync(string arguments, int timeoutSeconds = 30)
    {
        return await RunProcessAsync("ffprobe", arguments, timeoutSeconds);
    }

    private async Task<(int ExitCode, string Output, string Error)> RunProcessAsync(string fileName, string arguments, int timeoutSeconds)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        var output = new StringBuilder();
        var error = new StringBuilder();

        process.OutputDataReceived += (s, e) => { if (e.Data != null) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (s, e) => { if (e.Data != null) error.AppendLine(e.Data); };

        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            if (!await Task.Run(() => process.WaitForExit(timeoutSeconds * 1000)))
            {
                process.Kill();
                return (-1, output.ToString(), "Process timed out");
            }

            return (process.ExitCode, output.ToString(), error.ToString());
        }
        catch (Exception ex)
        {
            return (-1, "", $"Failed to run {fileName}: {ex.Message}");
        }
    }
}

/// <summary>
/// MP3 Audio Decoder
/// </summary>
public class Mp3Decoder : AudioDecoderBase
{
    public override string Name => "Mp3";
    public override string[] FileExtensions => new[] { "mp3" };
    protected override string CodecName => "MPEG Audio Layer III";
    protected override string MimeType => "audio/mpeg";

    public override string GetTemplate(string name) => name.ToLower() switch
    {
        "metadata" => "MP3 files can contain ID3 tags with artist, album, title, etc.",
        _ => base.GetTemplate(name)
    };
}

/// <summary>
/// AAC Audio Decoder
/// </summary>
public class AacDecoder : AudioDecoderBase
{
    public override string Name => "Aac";
    public override string[] FileExtensions => new[] { "aac", "m4a" };
    protected override string CodecName => "Advanced Audio Coding";
    protected override string MimeType => "audio/aac";
}

/// <summary>
/// FLAC Audio Decoder (Lossless)
/// </summary>
public class FlacDecoder : AudioDecoderBase
{
    public override string Name => "Flac";
    public override string[] FileExtensions => new[] { "flac" };
    protected override string CodecName => "Free Lossless Audio Codec";
    protected override string MimeType => "audio/flac";

    public override string GetTemplate(string name) => "FLAC is a lossless audio codec providing:\n- Perfect audio quality preservation\n- ~50-60% compression ratio\n- Fast decoding\n- Embedded metadata support";
}

/// <summary>
/// WAV Audio Decoder (Uncompressed)
/// </summary>
public class WavDecoder : AudioDecoderBase
{
    public override string Name => "Wav";
    public override string[] FileExtensions => new[] { "wav", "wave" };
    protected override string CodecName => "Waveform Audio";
    protected override string MimeType => "audio/wav";

    public override async Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var baseResult = await base.DecodeAsync(content, options);
        
        // Add WAV-specific header parsing
        if (baseResult.Metadata != null)
        {
            baseResult.Metadata["format"] = "PCM";
            baseResult.Metadata["lossless"] = true;
        }
        
        return baseResult;
    }

    public override string GetTemplate(string name) => "WAV format:\n- Uncompressed PCM audio\n- Perfect quality\n- Large file sizes\n- Universal compatibility";
}
