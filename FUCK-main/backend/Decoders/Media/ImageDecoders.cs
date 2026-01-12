using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

/// <summary>
/// Base class for Image Decoders
/// </summary>
public abstract class ImageDecoderBase : IDecoder
{
    public abstract string Name { get; }
    public abstract string[] FileExtensions { get; }
    public string Category => "MediaImage";
    public bool CanExecute => true;
    public bool CanCompile => true; // Can convert formats
    
    protected abstract string CodecName { get; }
    protected abstract string MimeType { get; }
    protected abstract bool IsLossless { get; }

    public virtual async Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var filePath = content.Trim();
        
        // Check if it's base64 encoded
        if (IsBase64(content))
        {
            var tempFile = Path.Combine(Path.GetTempPath(), $"img_{Guid.NewGuid():N}.{FileExtensions[0]}");
            try
            {
                var bytes = Convert.FromBase64String(content);
                await File.WriteAllBytesAsync(tempFile, bytes);
                filePath = tempFile;
            }
            catch
            {
                return new DecodeResult(false, "", "Invalid base64 image data");
            }
        }
        
        if (!File.Exists(filePath))
        {
            return new DecodeResult(true, content, null, new Dictionary<string, object>
            {
                ["codec"] = CodecName,
                ["mimeType"] = MimeType,
                ["lossless"] = IsLossless,
                ["note"] = "Provide file path or base64 data for full analysis"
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
            "histogram" => await GenerateHistogramAsync(filePath),
            "resize" => await ResizeImageAsync(filePath, options?.Arguments?.Skip(1).FirstOrDefault() ?? "50%"),
            "colors" => await ExtractColorsAsync(filePath),
            _ => new ExecuteResult(false, "", $"Unknown action: {action}")
        };
    }

    public virtual async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var inputPath = content.Trim();
        if (!File.Exists(inputPath))
            return new CompileResult(false, "", "Input file not found");

        var outputFormat = options?.Configuration ?? "png";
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
            issues.Add(new ValidationIssue("IMG001", "No image data provided"));
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public virtual string GetTemplate(string name) => $"Provide path to {CodecName} image file or base64 encoded data";

    protected async Task<Dictionary<string, object>> ExtractMetadataAsync(string filePath)
    {
        var metadata = new Dictionary<string, object>
        {
            ["codec"] = CodecName,
            ["mimeType"] = MimeType,
            ["lossless"] = IsLossless,
            ["filePath"] = filePath
        };

        // Get file info
        var fileInfo = new FileInfo(filePath);
        metadata["fileSize"] = fileInfo.Length;
        metadata["lastModified"] = fileInfo.LastWriteTimeUtc;

        // Use FFprobe to get image dimensions and format
        var result = await RunFFprobeAsync($"-v quiet -print_format json -show_format -show_streams \"{filePath}\"");
        
        if (result.ExitCode == 0 && !string.IsNullOrEmpty(result.Output))
        {
            try
            {
                var json = JsonDocument.Parse(result.Output);
                
                if (json.RootElement.TryGetProperty("streams", out var streams))
                {
                    var videoStream = streams.EnumerateArray().FirstOrDefault();
                    if (videoStream.ValueKind != JsonValueKind.Undefined)
                    {
                        if (videoStream.TryGetProperty("width", out var w))
                            metadata["width"] = w.GetInt32();
                        if (videoStream.TryGetProperty("height", out var h))
                            metadata["height"] = h.GetInt32();
                        if (videoStream.TryGetProperty("pix_fmt", out var pf))
                            metadata["pixelFormat"] = pf.GetString();
                        if (videoStream.TryGetProperty("codec_name", out var cn))
                            metadata["detectedCodec"] = cn.GetString();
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

    protected async Task<ExecuteResult> GenerateHistogramAsync(string filePath)
    {
        var outputPath = Path.Combine(Path.GetTempPath(), $"hist_{Guid.NewGuid():N}.png");
        try
        {
            var result = await RunFFmpegAsync($"-i \"{filePath}\" -vf \"histogram\" -y \"{outputPath}\"");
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

    protected async Task<ExecuteResult> ResizeImageAsync(string filePath, string size)
    {
        var outputPath = Path.Combine(Path.GetTempPath(), $"resized_{Guid.NewGuid():N}.png");
        try
        {
            var scaleArg = size.Contains("%") 
                ? $"scale=iw*{int.Parse(size.Replace("%", ""))}/100:-1"
                : $"scale={size}";
            
            var result = await RunFFmpegAsync($"-i \"{filePath}\" -vf \"{scaleArg}\" -y \"{outputPath}\"");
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

    protected async Task<ExecuteResult> ExtractColorsAsync(string filePath)
    {
        // Extract dominant colors using FFmpeg palette generation
        var outputPath = Path.Combine(Path.GetTempPath(), $"palette_{Guid.NewGuid():N}.png");
        try
        {
            var result = await RunFFmpegAsync($"-i \"{filePath}\" -vf \"palettegen=max_colors=16\" -y \"{outputPath}\"");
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

    protected bool IsBase64(string content)
    {
        if (string.IsNullOrEmpty(content) || content.Length < 100)
            return false;
        content = content.Trim();
        if (content.Length % 4 != 0)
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
/// PNG Image Decoder (Lossless)
/// </summary>
public class PngDecoder : ImageDecoderBase
{
    public override string Name => "Png";
    public override string[] FileExtensions => new[] { "png" };
    protected override string CodecName => "Portable Network Graphics";
    protected override string MimeType => "image/png";
    protected override bool IsLossless => true;

    public override string GetTemplate(string name) => "PNG (Portable Network Graphics):\n- Lossless compression\n- Alpha channel (transparency) support\n- Good for graphics, screenshots, logos\n- Larger file sizes than JPEG";
}

/// <summary>
/// JPEG Image Decoder (Lossy)
/// </summary>
public class JpegDecoder : ImageDecoderBase
{
    public override string Name => "Jpeg";
    public override string[] FileExtensions => new[] { "jpg", "jpeg", "jpe" };
    protected override string CodecName => "Joint Photographic Experts Group";
    protected override string MimeType => "image/jpeg";
    protected override bool IsLossless => false;

    public override string GetTemplate(string name) => "JPEG (Joint Photographic Experts Group):\n- Lossy compression\n- Smaller file sizes\n- No transparency support\n- Best for photographs";
}

/// <summary>
/// GIF Image Decoder (Animated)
/// </summary>
public class GifDecoder : ImageDecoderBase
{
    public override string Name => "Gif";
    public override string[] FileExtensions => new[] { "gif" };
    protected override string CodecName => "Graphics Interchange Format";
    protected override string MimeType => "image/gif";
    protected override bool IsLossless => true;

    public override async Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var baseResult = await base.DecodeAsync(content, options);
        
        // Check for animation
        if (baseResult.Metadata != null)
        {
            baseResult.Metadata["supportsAnimation"] = true;
            baseResult.Metadata["maxColors"] = 256;
        }
        
        return baseResult;
    }

    public override string GetTemplate(string name) => "GIF (Graphics Interchange Format):\n- Supports animation\n- Limited to 256 colors\n- Transparency support (1-bit)\n- Good for simple animations, icons";
}

/// <summary>
/// WebP Image Decoder (Modern format)
/// </summary>
public class WebPDecoder : ImageDecoderBase
{
    public override string Name => "WebP";
    public override string[] FileExtensions => new[] { "webp" };
    protected override string CodecName => "WebP";
    protected override string MimeType => "image/webp";
    protected override bool IsLossless => false; // Supports both lossy and lossless

    public override async Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var baseResult = await base.DecodeAsync(content, options);
        
        if (baseResult.Metadata != null)
        {
            baseResult.Metadata["supportsAnimation"] = true;
            baseResult.Metadata["supportsTransparency"] = true;
            baseResult.Metadata["supportsLossless"] = true;
            baseResult.Metadata["supportsLossy"] = true;
        }
        
        return baseResult;
    }

    public override string GetTemplate(string name) => "WebP (Google):\n- Supports lossy and lossless compression\n- ~25-34% smaller than JPEG/PNG\n- Animation support\n- Transparency support\n- Wide browser support";
}
