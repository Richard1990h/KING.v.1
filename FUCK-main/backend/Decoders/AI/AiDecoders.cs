using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

/// <summary>
/// Base class for AI-powered decoders using Emergent LLM
/// </summary>
public abstract class AiDecoderBase : IDecoder
{
    public abstract string Name { get; }
    public abstract string[] FileExtensions { get; }
    public string Category => "AI";
    public virtual bool CanExecute => true;
    public virtual bool CanCompile => false;

    protected static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromMinutes(3) };
    protected static readonly string? _emergentKey = Environment.GetEnvironmentVariable("EMERGENT_LLM_KEY");
    protected static readonly string? _ollamaUrl = Environment.GetEnvironmentVariable("OLLAMA_URL") ?? "http://localhost:11434";
    protected const string EmergentProxyUrl = "https://integrations.emergentagent.com/llm/chat/completions";

    public abstract Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null);
    public abstract Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null);
    
    public virtual Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "AI decoders process at runtime"));

    public virtual ValidationResult Validate(string content) =>
        new ValidationResult(!string.IsNullOrWhiteSpace(content), 
            string.IsNullOrWhiteSpace(content) ? new List<ValidationIssue> { new("AI001", "No content provided") } : new());

    public abstract string GetTemplate(string name);

    protected async Task<string> CallLlmAsync(string prompt, string systemPrompt = "")
    {
        // Try Ollama first
        try
        {
            var ollamaResult = await CallOllamaAsync(prompt, systemPrompt);
            if (!string.IsNullOrEmpty(ollamaResult))
                return ollamaResult;
        }
        catch { }

        // Fallback to Emergent
        if (!string.IsNullOrEmpty(_emergentKey))
        {
            return await CallEmergentAsync(prompt, systemPrompt);
        }

        throw new Exception("No LLM available. Configure OLLAMA_URL or EMERGENT_LLM_KEY.");
    }

    private async Task<string> CallOllamaAsync(string prompt, string systemPrompt)
    {
        var payload = new 
        { 
            model = "llama3", 
            prompt = string.IsNullOrEmpty(systemPrompt) ? prompt : $"{systemPrompt}\n\n{prompt}",
            stream = false 
        };
        var response = await _httpClient.PostAsJsonAsync($"{_ollamaUrl}/api/generate", payload);
        
        if (!response.IsSuccessStatusCode)
            return "";
        
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("response").GetString() ?? "";
    }

    private async Task<string> CallEmergentAsync(string prompt, string systemPrompt)
    {
        var messages = new List<object>();
        if (!string.IsNullOrEmpty(systemPrompt))
            messages.Add(new { role = "system", content = systemPrompt });
        messages.Add(new { role = "user", content = prompt });

        var payload = new
        {
            model = "gpt-4o",
            messages = messages.ToArray(),
            max_tokens = 4096
        };

        var request = new HttpRequestMessage(HttpMethod.Post, EmergentProxyUrl);
        request.Headers.Add("Authorization", $"Bearer {_emergentKey}");
        request.Content = JsonContent.Create(payload);

        var response = await _httpClient.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            throw new Exception($"API error: {response.StatusCode}");

        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }
}

/// <summary>
/// Tokenizer Decoder - Converts between tokens and text
/// </summary>
public class TokenizerDecoder : AiDecoderBase
{
    public override string Name => "Tokenizer";
    public override string[] FileExtensions => new[] { "tokens", "tok" };

    public override Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        // Basic tokenization (word-level and subword approximation)
        var words = Regex.Matches(content, @"\S+").Select(m => m.Value).ToList();
        var subwords = ApproximateSubwordTokenization(content);
        
        var result = new Dictionary<string, object>
        {
            ["originalText"] = content,
            ["wordTokens"] = words,
            ["wordTokenCount"] = words.Count,
            ["approximateSubwordTokens"] = subwords,
            ["approximateSubwordCount"] = subwords.Count,
            ["characterCount"] = content.Length,
            ["estimatedGpt4Tokens"] = EstimateGptTokens(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public override async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var action = options?.Arguments?.FirstOrDefault() ?? "tokenize";

        return action.ToLower() switch
        {
            "tokenize" => new ExecuteResult(true, TokenizeDetailed(content)),
            "detokenize" => new ExecuteResult(true, DetokenizeFromJson(content)),
            "count" => new ExecuteResult(true, $"Estimated tokens: {EstimateGptTokens(content)}"),
            "analyze" => new ExecuteResult(true, await AnalyzeTokensWithLlm(content)),
            _ => new ExecuteResult(false, "", $"Unknown action: {action}")
        };
    }

    public override string GetTemplate(string name) => name.ToLower() switch
    {
        "bpe" => "BPE (Byte-Pair Encoding) tokenization:\nInput: 'Hello world!'\nTokens: ['Hello', ' world', '!']\nIDs: [15496, 995, 0]",
        "wordpiece" => "WordPiece tokenization:\nInput: 'unbelievable'\nTokens: ['un', '##believ', '##able']",
        _ => "Enter text to tokenize and analyze token structure"
    };

    private List<string> ApproximateSubwordTokenization(string text)
    {
        // Simplified BPE-like tokenization approximation
        var tokens = new List<string>();
        var words = Regex.Split(text, @"(\s+)");
        
        foreach (var word in words)
        {
            if (string.IsNullOrEmpty(word)) continue;
            if (Regex.IsMatch(word, @"^\s+$"))
            {
                tokens.Add(word);
                continue;
            }
            
            // Split long words into chunks (approximating subword tokenization)
            if (word.Length > 4)
            {
                var remaining = word;
                while (remaining.Length > 0)
                {
                    var chunkSize = Math.Min(4, remaining.Length);
                    tokens.Add(remaining.Substring(0, chunkSize));
                    remaining = remaining.Substring(chunkSize);
                }
            }
            else
            {
                tokens.Add(word);
            }
        }
        
        return tokens;
    }

    private int EstimateGptTokens(string text)
    {
        // Rough estimation: ~4 characters per token for English
        // This is a simplification; actual tokenization varies
        return (int)Math.Ceiling(text.Length / 4.0);
    }

    private string TokenizeDetailed(string content)
    {
        var words = Regex.Matches(content, @"\S+").Select(m => m.Value).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("Tokenization Results:");
        sb.AppendLine($"Original text length: {content.Length} characters");
        sb.AppendLine($"Word tokens: {words.Count}");
        sb.AppendLine($"Estimated GPT tokens: {EstimateGptTokens(content)}");
        sb.AppendLine();
        sb.AppendLine("Word tokens:");
        for (int i = 0; i < Math.Min(words.Count, 50); i++)
        {
            sb.AppendLine($"  [{i}] '{words[i]}'");
        }
        if (words.Count > 50)
            sb.AppendLine($"  ... and {words.Count - 50} more");
        return sb.ToString();
    }

    private string DetokenizeFromJson(string content)
    {
        try
        {
            var tokens = JsonSerializer.Deserialize<string[]>(content);
            return tokens != null ? string.Join("", tokens) : "Invalid token array";
        }
        catch
        {
            return "Invalid JSON array of tokens";
        }
    }

    private async Task<string> AnalyzeTokensWithLlm(string content)
    {
        var prompt = $"Analyze how the following text would be tokenized by a modern language model like GPT-4. Explain the tokenization strategy and identify any interesting patterns:\n\n{content}";
        return await CallLlmAsync(prompt, "You are an expert in NLP tokenization.");
    }
}

/// <summary>
/// Embedding Decoder - Vector embedding analysis
/// </summary>
public class EmbeddingDecoder : AiDecoderBase
{
    public override string Name => "Embedding";
    public override string[] FileExtensions => new[] { "embedding", "vec", "npy" };

    public override Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["format"] = "Vector Embedding",
            ["description"] = "Dense vector representation of semantic meaning"
        };

        // Try to parse as JSON vector
        try
        {
            var vector = JsonSerializer.Deserialize<double[]>(content);
            if (vector != null)
            {
                result["dimensions"] = vector.Length;
                result["magnitude"] = Math.Sqrt(vector.Sum(x => x * x));
                result["min"] = vector.Min();
                result["max"] = vector.Max();
                result["mean"] = vector.Average();
                result["variance"] = vector.Select(x => Math.Pow(x - vector.Average(), 2)).Average();
            }
        }
        catch
        {
            result["note"] = "Provide JSON array of numbers or text for embedding";
        }
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public override async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var action = options?.Arguments?.FirstOrDefault() ?? "analyze";

        return action.ToLower() switch
        {
            "analyze" => new ExecuteResult(true, AnalyzeVector(content)),
            "similarity" => await ComputeSimilarity(content, options?.Input),
            "explain" => new ExecuteResult(true, await ExplainEmbedding(content)),
            _ => new ExecuteResult(false, "", $"Unknown action: {action}")
        };
    }

    public override string GetTemplate(string name) => "Embedding vectors represent semantic meaning:\n\nExample 768-dimensional vector (truncated):\n[0.023, -0.156, 0.089, ..., 0.045]\n\nCommon dimensions:\n- BERT: 768\n- GPT-3 Ada: 1536\n- OpenAI text-embedding-3: 1536/3072\n\nProvide JSON array or text for analysis.";

    private string AnalyzeVector(string content)
    {
        try
        {
            var vector = JsonSerializer.Deserialize<double[]>(content);
            if (vector == null) return "Invalid vector data";

            var sb = new StringBuilder();
            sb.AppendLine("Embedding Vector Analysis:");
            sb.AppendLine($"Dimensions: {vector.Length}");
            sb.AppendLine($"Magnitude (L2 norm): {Math.Sqrt(vector.Sum(x => x * x)):F6}");
            sb.AppendLine($"Min value: {vector.Min():F6}");
            sb.AppendLine($"Max value: {vector.Max():F6}");
            sb.AppendLine($"Mean: {vector.Average():F6}");
            sb.AppendLine($"Std Dev: {Math.Sqrt(vector.Select(x => Math.Pow(x - vector.Average(), 2)).Average()):F6}");
            sb.AppendLine();
            sb.AppendLine("First 10 dimensions:");
            for (int i = 0; i < Math.Min(10, vector.Length); i++)
                sb.AppendLine($"  [{i}]: {vector[i]:F6}");
            
            return sb.ToString();
        }
        catch
        {
            return "Could not parse vector. Provide JSON array of numbers.";
        }
    }

    private async Task<ExecuteResult> ComputeSimilarity(string content, string? other)
    {
        if (string.IsNullOrEmpty(other))
            return new ExecuteResult(false, "", "Provide second vector as input for similarity comparison");

        try
        {
            var vec1 = JsonSerializer.Deserialize<double[]>(content);
            var vec2 = JsonSerializer.Deserialize<double[]>(other);

            if (vec1 == null || vec2 == null)
                return new ExecuteResult(false, "", "Invalid vector format");

            if (vec1.Length != vec2.Length)
                return new ExecuteResult(false, "", $"Dimension mismatch: {vec1.Length} vs {vec2.Length}");

            // Cosine similarity
            var dotProduct = vec1.Zip(vec2, (a, b) => a * b).Sum();
            var mag1 = Math.Sqrt(vec1.Sum(x => x * x));
            var mag2 = Math.Sqrt(vec2.Sum(x => x * x));
            var cosineSim = dotProduct / (mag1 * mag2);

            // Euclidean distance
            var euclidean = Math.Sqrt(vec1.Zip(vec2, (a, b) => Math.Pow(a - b, 2)).Sum());

            var sb = new StringBuilder();
            sb.AppendLine("Vector Similarity Analysis:");
            sb.AppendLine($"Cosine Similarity: {cosineSim:F6}");
            sb.AppendLine($"Euclidean Distance: {euclidean:F6}");
            sb.AppendLine($"Interpretation: {InterpretSimilarity(cosineSim)}");

            return new ExecuteResult(true, sb.ToString());
        }
        catch (Exception ex)
        {
            return new ExecuteResult(false, "", ex.Message);
        }
    }

    private string InterpretSimilarity(double cosineSim)
    {
        return cosineSim switch
        {
            > 0.9 => "Very similar (likely same topic/meaning)",
            > 0.7 => "Similar (related concepts)",
            > 0.5 => "Somewhat related",
            > 0.3 => "Weakly related",
            _ => "Unrelated or opposite meaning"
        };
    }

    private async Task<string> ExplainEmbedding(string content)
    {
        var prompt = $"Explain what vector embeddings are and how they capture semantic meaning. Then analyze what kind of content might produce the following embedding pattern (just describe the statistical properties):\n\nVector sample: {content.Substring(0, Math.Min(200, content.Length))}...";
        return await CallLlmAsync(prompt, "You are an expert in machine learning and NLP embeddings.");
    }
}

/// <summary>
/// Speech-to-Text Decoder - Audio transcription
/// </summary>
public class SpeechToTextDecoder : AiDecoderBase
{
    public override string Name => "SpeechToText";
    public override string[] FileExtensions => new[] { "stt", "transcript" };
    public override bool CanCompile => true;

    public override async Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var filePath = content.Trim();
        var result = new Dictionary<string, object>
        {
            ["service"] = "Speech-to-Text",
            ["description"] = "Converts audio to text transcription"
        };

        if (File.Exists(filePath))
        {
            result["inputFile"] = filePath;
            result["fileSize"] = new FileInfo(filePath).Length;
            
            // Get audio duration using FFprobe
            var durationResult = await RunProcessAsync("ffprobe", 
                $"-v error -show_entries format=duration -of default=noprint_wrappers=1:nokey=1 \"{filePath}\"", 30);
            if (double.TryParse(durationResult.Output.Trim(), out var duration))
                result["durationSeconds"] = duration;
        }
        else
        {
            result["note"] = "Provide audio file path for transcription";
        }
        
        return new DecodeResult(true, content, null, result);
    }

    public override async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var filePath = content.Trim();
        
        if (!File.Exists(filePath))
        {
            // If not a file, treat as already transcribed text and analyze it
            var analysis = await AnalyzeTranscription(content);
            return new ExecuteResult(true, analysis);
        }

        // Try to transcribe using whisper (if available)
        var result = await RunProcessAsync("whisper", $"\"{filePath}\" --output_format txt", 300);
        
        if (result.ExitCode == 0)
        {
            return new ExecuteResult(true, $"Transcription:\n{result.Output}");
        }
        
        // Fallback: describe what would happen
        return new ExecuteResult(true, "Speech-to-Text Processing:\nTo transcribe audio:\n1. Install OpenAI Whisper: pip install openai-whisper\n2. Run: whisper audio.mp3 --model base\n\nSupported formats: mp3, wav, m4a, webm, mp4\nAvailable models: tiny, base, small, medium, large");
    }

    public override async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        // "Compile" = generate timestamps/subtitles
        var filePath = content.Trim();
        if (!File.Exists(filePath))
            return new CompileResult(false, "", "Provide audio file for subtitle generation");

        var result = await RunProcessAsync("whisper", $"\"{filePath}\" --output_format srt", 300);
        
        return result.ExitCode == 0
            ? new CompileResult(true, "Subtitles generated", null, Encoding.UTF8.GetBytes(result.Output))
            : new CompileResult(false, "", "Whisper not available. Install with: pip install openai-whisper");
    }

    public override string GetTemplate(string name) => "Speech-to-Text Decoder:\n- Transcribes audio to text\n- Supports MP3, WAV, M4A, WebM\n- Can generate timestamps/subtitles\n\nProvide audio file path for transcription:\n  /path/to/audio.mp3\n\nOr provide transcribed text for analysis.";

    private async Task<string> AnalyzeTranscription(string text)
    {
        var prompt = $"Analyze this transcription. Identify speakers if possible, summarize the content, and note any interesting patterns:\n\n{text}";
        return await CallLlmAsync(prompt, "You are an expert transcription analyst.");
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
            await Task.Run(() => process.WaitForExit(timeoutSeconds * 1000));
            return (process.ExitCode, output.ToString(), error.ToString());
        }
        catch (Exception ex)
        {
            return (-1, "", ex.Message);
        }
    }
}

/// <summary>
/// OCR Decoder - Optical Character Recognition
/// </summary>
public class OcrDecoder : AiDecoderBase
{
    public override string Name => "Ocr";
    public override string[] FileExtensions => new[] { "ocr" };

    public override async Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var filePath = content.Trim();
        var result = new Dictionary<string, object>
        {
            ["service"] = "Optical Character Recognition",
            ["description"] = "Extracts text from images"
        };

        if (File.Exists(filePath))
        {
            result["inputFile"] = filePath;
            result["fileSize"] = new FileInfo(filePath).Length;
            
            // Get image dimensions
            var probeResult = await RunProcessAsync("ffprobe", 
                $"-v error -select_streams v:0 -show_entries stream=width,height -of csv=s=x:p=0 \"{filePath}\"", 30);
            if (!string.IsNullOrEmpty(probeResult.Output))
                result["dimensions"] = probeResult.Output.Trim();
        }
        
        return new DecodeResult(true, content, null, result);
    }

    public override async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var filePath = content.Trim();
        
        if (!File.Exists(filePath))
        {
            return new ExecuteResult(false, "", "Provide image file path for OCR");
        }

        // Try tesseract OCR
        var result = await RunProcessAsync("tesseract", $"\"{filePath}\" stdout", 60);
        
        if (result.ExitCode == 0 && !string.IsNullOrEmpty(result.Output))
        {
            var sb = new StringBuilder();
            sb.AppendLine("OCR Results:");
            sb.AppendLine("============");
            sb.AppendLine(result.Output);
            return new ExecuteResult(true, sb.ToString());
        }
        
        // If tesseract fails, try using LLM vision (if available with emergent key)
        if (!string.IsNullOrEmpty(_emergentKey))
        {
            try
            {
                var imageBytes = await File.ReadAllBytesAsync(filePath);
                var base64 = Convert.ToBase64String(imageBytes);
                var ext = Path.GetExtension(filePath).ToLower().TrimStart('.');
                var mimeType = ext switch { "png" => "image/png", "jpg" or "jpeg" => "image/jpeg", _ => "image/png" };
                
                var analysis = await CallVisionLlm(base64, mimeType, "Extract all text from this image. Preserve the layout as much as possible.");
                return new ExecuteResult(true, $"OCR Results (Vision AI):\n{analysis}");
            }
            catch (Exception ex)
            {
                return new ExecuteResult(false, "", $"Vision OCR failed: {ex.Message}");
            }
        }
        
        return new ExecuteResult(false, "", "OCR failed. Install Tesseract: apt-get install tesseract-ocr");
    }

    public override string GetTemplate(string name) => "OCR (Optical Character Recognition):\n- Extracts text from images\n- Supports PNG, JPG, TIFF, PDF\n- Multiple language support\n\nProvide image file path:\n  /path/to/image.png\n\nRequires: Tesseract OCR or Emergent LLM Key for vision AI";

    private async Task<string> CallVisionLlm(string base64Image, string mimeType, string prompt)
    {
        var payload = new
        {
            model = "gpt-4o",
            messages = new object[]
            {
                new 
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = prompt },
                        new { type = "image_url", image_url = new { url = $"data:{mimeType};base64,{base64Image}" } }
                    }
                }
            },
            max_tokens = 4096
        };

        var request = new HttpRequestMessage(HttpMethod.Post, EmergentProxyUrl);
        request.Headers.Add("Authorization", $"Bearer {_emergentKey}");
        request.Content = JsonContent.Create(payload);

        var response = await _httpClient.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            throw new Exception($"Vision API error: {response.StatusCode}");

        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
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
            await Task.Run(() => process.WaitForExit(timeoutSeconds * 1000));
            return (process.ExitCode, output.ToString(), error.ToString());
        }
        catch (Exception ex)
        {
            return (-1, "", ex.Message);
        }
    }
}

/// <summary>
/// Vision Decoder - Image understanding and analysis
/// </summary>
public class VisionDecoder : AiDecoderBase
{
    public override string Name => "Vision";
    public override string[] FileExtensions => new[] { "vision" };

    public override async Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var filePath = content.Trim();
        var result = new Dictionary<string, object>
        {
            ["service"] = "Computer Vision",
            ["description"] = "AI-powered image understanding and analysis"
        };

        if (File.Exists(filePath))
        {
            result["inputFile"] = filePath;
            result["fileSize"] = new FileInfo(filePath).Length;
            
            var probeResult = await RunProcessAsync("ffprobe", 
                $"-v error -select_streams v:0 -show_entries stream=width,height -of csv=s=x:p=0 \"{filePath}\"", 30);
            if (!string.IsNullOrEmpty(probeResult.Output))
                result["dimensions"] = probeResult.Output.Trim();
        }
        
        return new DecodeResult(true, content, null, result);
    }

    public override async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var filePath = content.Trim();
        var action = options?.Arguments?.FirstOrDefault() ?? "describe";
        
        if (!File.Exists(filePath))
        {
            return new ExecuteResult(false, "", "Provide image file path for vision analysis");
        }

        if (string.IsNullOrEmpty(_emergentKey))
        {
            return new ExecuteResult(false, "", "Vision analysis requires EMERGENT_LLM_KEY");
        }

        try
        {
            var imageBytes = await File.ReadAllBytesAsync(filePath);
            var base64 = Convert.ToBase64String(imageBytes);
            var ext = Path.GetExtension(filePath).ToLower().TrimStart('.');
            var mimeType = ext switch { "png" => "image/png", "jpg" or "jpeg" => "image/jpeg", "gif" => "image/gif", "webp" => "image/webp", _ => "image/png" };

            var prompt = action.ToLower() switch
            {
                "describe" => "Describe this image in detail. Include objects, people, colors, composition, and any text visible.",
                "objects" => "List all objects visible in this image with their approximate locations.",
                "text" => "Extract and list all text visible in this image.",
                "colors" => "Analyze the color palette of this image. List dominant colors and their approximate percentages.",
                "sentiment" => "Analyze the mood, emotion, or sentiment conveyed by this image.",
                "technical" => "Provide a technical analysis of this image: composition, lighting, focus, and quality.",
                _ => options?.Input ?? "Describe this image in detail."
            };

            var analysis = await CallVisionLlm(base64, mimeType, prompt);
            return new ExecuteResult(true, $"Vision Analysis ({action}):\n\n{analysis}");
        }
        catch (Exception ex)
        {
            return new ExecuteResult(false, "", $"Vision analysis failed: {ex.Message}");
        }
    }

    public override string GetTemplate(string name) => "Vision Decoder - AI Image Analysis:\n\nActions:\n- describe: Detailed image description\n- objects: Object detection and listing\n- text: OCR text extraction\n- colors: Color palette analysis\n- sentiment: Mood/emotion analysis\n- technical: Photography/composition analysis\n\nProvide image file path:\n  /path/to/image.jpg\n\nRequires: EMERGENT_LLM_KEY for vision AI";

    private async Task<string> CallVisionLlm(string base64Image, string mimeType, string prompt)
    {
        var payload = new
        {
            model = "gpt-4o",
            messages = new object[]
            {
                new 
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = prompt },
                        new { type = "image_url", image_url = new { url = $"data:{mimeType};base64,{base64Image}" } }
                    }
                }
            },
            max_tokens = 4096
        };

        var request = new HttpRequestMessage(HttpMethod.Post, EmergentProxyUrl);
        request.Headers.Add("Authorization", $"Bearer {_emergentKey}");
        request.Content = JsonContent.Create(payload);

        var response = await _httpClient.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            throw new Exception($"Vision API error: {response.StatusCode}");

        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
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
            await Task.Run(() => process.WaitForExit(timeoutSeconds * 1000));
            return (process.ExitCode, output.ToString(), error.ToString());
        }
        catch (Exception ex)
        {
            return (-1, "", ex.Message);
        }
    }
}
