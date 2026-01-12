using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace CodeGenApi.Decoders;

/// <summary>
/// Base class for Video Decoders using FFmpeg/FFprobe
/// </summary>
public abstract class VideoDecoderBase : IDecoder
{
    public abstract string Name { get; }
    public abstract string[] FileExtensions { get; }
    public string Category => "MediaVideo";
    public bool CanExecute => true;
    public bool CanCompile => true; // Can transcode
    
    protected abstract string CodecName { get; }
    protected abstract string MimeType { get; }

    public virtual async Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var filePath = content.Trim();
        
        if (!File.Exists(filePath))
        {
            return new DecodeResult(true, content, null, new Dictionary<string, object>
            {
                ["codec"] = CodecName,
                ["mimeType"] = MimeType,
                ["note"] = "Provide file path for full analysis"
            });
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
            "thumbnail" => await GenerateThumbnailAsync(filePath, options?.Arguments?.Skip(1).FirstOrDefault()),
            "frames" => new ExecuteResult(true, await GetFrameInfoAsync(filePath)),
            "keyframes" => new ExecuteResult(true, await GetKeyframeInfoAsync(filePath)),
            _ => new ExecuteResult(false, "", $"Unknown action: {action}")
        };
    }

    public virtual async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var inputPath = content.Trim();
        if (!File.Exists(inputPath))
            return new CompileResult(false, "", "Input file not found");

        var outputFormat = options?.Configuration ?? "mp4";
        var outputPath = Path.Combine(Path.GetTempPath(), $"converted_{Guid.NewGuid():N}.{outputFormat}");

        try
        {
            var codec = outputFormat == "mp4" ? "-c:v libx264 -c:a aac" : "";
            var args = $"-i \"{inputPath}\" {codec} -y \"{outputPath}\"";
            var result = await RunFFmpegAsync(args, 300);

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
            issues.Add(new ValidationIssue("VID001", "No video data provided"));
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public virtual string GetTemplate(string name) => $"Provide path to {CodecName} video file";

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
                }

                if (json.RootElement.TryGetProperty("streams", out var streams))
                {
                    foreach (var stream in streams.EnumerateArray())
                    {
                        if (stream.TryGetProperty("codec_type", out var ct))
                        {
                            var codecType = ct.GetString();
                            if (codecType == "video")
                            {
                                if (stream.TryGetProperty("width", out var w))
                                    metadata["width"] = w.GetInt32();
                                if (stream.TryGetProperty("height", out var h))
                                    metadata["height"] = h.GetInt32();
                                if (stream.TryGetProperty("codec_name", out var vcn))
                                    metadata["videoCodec"] = vcn.GetString();
                                if (stream.TryGetProperty("r_frame_rate", out var fr))
                                    metadata["frameRate"] = fr.GetString();
                                if (stream.TryGetProperty("pix_fmt", out var pf))
                                    metadata["pixelFormat"] = pf.GetString();
                            }
                            else if (codecType == "audio")
                            {
                                if (stream.TryGetProperty("codec_name", out var acn))
                                    metadata["audioCodec"] = acn.GetString();
                                if (stream.TryGetProperty("sample_rate", out var sr))
                                    metadata["sampleRate"] = sr.GetString();
                                if (stream.TryGetProperty("channels", out var ch))
                                    metadata["audioChannels"] = ch.GetInt32();
                            }
                        }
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

    protected async Task<ExecuteResult> GenerateThumbnailAsync(string filePath, string? timestamp)
    {
        var time = timestamp ?? "00:00:01";
        var outputPath = Path.Combine(Path.GetTempPath(), $"thumb_{Guid.NewGuid():N}.jpg");

        try
        {
            var result = await RunFFmpegAsync($"-i \"{filePath}\" -ss {time} -vframes 1 -y \"{outputPath}\"");
            
            if (result.ExitCode == 0 && File.Exists(outputPath))
            {
                var bytes = await File.ReadAllBytesAsync(outputPath);
                return new ExecuteResult(true, Convert.ToBase64String(bytes));
            }

            return new ExecuteResult(false, "", result.Error);
        }
        finally
        {
            try { File.Delete(outputPath); } catch { }
        }
    }

    protected async Task<string> GetFrameInfoAsync(string filePath)
    {
        var result = await RunFFprobeAsync($"-v quiet -count_frames -select_streams v:0 -show_entries stream=nb_read_frames -print_format json \"{filePath}\"");
        return result.Output;
    }

    protected async Task<string> GetKeyframeInfoAsync(string filePath)
    {
        var result = await RunFFprobeAsync($"-v quiet -select_streams v:0 -show_entries frame=pict_type,pts_time -of csv \"{filePath}\" | grep I | head -20");
        return result.Output;
    }

    protected async Task<(int ExitCode, string Output, string Error)> RunFFmpegAsync(string arguments, int timeoutSeconds = 120)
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
/// H.264/AVC Video Decoder
/// </summary>
public class H264Decoder : VideoDecoderBase
{
    public override string Name => "H264";
    public override string[] FileExtensions => new[] { "h264", "264", "avc" };
    protected override string CodecName => "H.264/AVC";
    protected override string MimeType => "video/h264";

    public override string GetTemplate(string name) => "H.264 (Advanced Video Coding):\n- Most widely used video codec\n- Good compression efficiency\n- Hardware acceleration support\n- Used in Blu-ray, streaming, etc.";
}

/// <summary>
/// H.265/HEVC Video Decoder
/// </summary>
public class H265Decoder : VideoDecoderBase
{
    public override string Name => "H265";
    public override string[] FileExtensions => new[] { "h265", "265", "hevc" };
    protected override string CodecName => "H.265/HEVC";
    protected override string MimeType => "video/hevc";

    public override string GetTemplate(string name) => "H.265 (High Efficiency Video Coding):\n- ~50% better compression than H.264\n- 4K/8K video support\n- Higher computational requirements\n- Used in 4K streaming, UHD Blu-ray";
}

/// <summary>
/// VP9 Video Decoder (Google)
/// </summary>
public class Vp9Decoder : VideoDecoderBase
{
    public override string Name => "Vp9";
    public override string[] FileExtensions => new[] { "vp9", "webm" };
    protected override string CodecName => "VP9";
    protected override string MimeType => "video/webm";

    public override string GetTemplate(string name) => "VP9 (Google):\n- Open and royalty-free\n- Similar efficiency to H.265\n- Used by YouTube\n- WebM container support";
}

/// <summary>
/// AV1 Video Decoder (Alliance for Open Media)
/// </summary>
public class Av1Decoder : VideoDecoderBase
{
    public override string Name => "Av1";
    public override string[] FileExtensions => new[] { "av1", "avif" };
    protected override string CodecName => "AV1";
    protected override string MimeType => "video/av1";

    public override string GetTemplate(string name) => "AV1 (AOMedia Video 1):\n- Royalty-free, open standard\n- ~30% better than H.265/VP9\n- Used by Netflix, YouTube, etc.\n- Growing hardware support";
}
