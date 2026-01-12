using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

/// <summary>
/// Base class for Natural Language Decoders with LLM integration
/// </summary>
public abstract class NaturalLanguageDecoderBase : IDecoder
{
    public abstract string Name { get; }
    public abstract string[] FileExtensions { get; }
    public string Category => "NaturalLanguage";
    public bool CanExecute => true; // Can analyze text
    public bool CanCompile => false;
    
    protected abstract string LanguageCode { get; }
    protected abstract string LanguageName { get; }

    private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromMinutes(2) };
    private static readonly string? _emergentKey = Environment.GetEnvironmentVariable("EMERGENT_LLM_KEY");
    private static readonly string? _ollamaUrl = Environment.GetEnvironmentVariable("OLLAMA_URL") ?? "http://localhost:11434";
    private const string EmergentProxyUrl = "https://integrations.emergentagent.com/llm/chat/completions";

    public virtual Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["language"] = LanguageName,
            ["languageCode"] = LanguageCode,
            ["characterCount"] = content.Length,
            ["wordCount"] = CountWords(content),
            ["sentenceCount"] = CountSentences(content),
            ["paragraphCount"] = CountParagraphs(content),
            ["tokens"] = Tokenize(content),
            ["uniqueWords"] = GetUniqueWords(content),
            ["averageWordLength"] = GetAverageWordLength(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public virtual async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var analysisType = options?.Arguments?.FirstOrDefault() ?? "analyze";
        
        try
        {
            var result = analysisType.ToLower() switch
            {
                "sentiment" => await AnalyzeSentimentAsync(content),
                "summary" => await SummarizeAsync(content),
                "translate" => await TranslateAsync(content, options?.Arguments?.Skip(1).FirstOrDefault() ?? "en"),
                "grammar" => await CheckGrammarAsync(content),
                "entities" => await ExtractEntitiesAsync(content),
                "keywords" => await ExtractKeywordsAsync(content),
                _ => await AnalyzeAsync(content)
            };
            
            return new ExecuteResult(true, result);
        }
        catch (Exception ex)
        {
            return new ExecuteResult(false, "", $"Analysis failed: {ex.Message}");
        }
    }

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "Natural language does not require compilation"));

    public virtual ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        if (string.IsNullOrWhiteSpace(content))
            issues.Add(new ValidationIssue("NL001", "Empty content"));
        
        if (content.Length > 100000)
            issues.Add(new ValidationIssue("NL002", "Content exceeds maximum length", Severity: "warning"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public virtual string GetTemplate(string name) => $"Enter {LanguageName} text here for analysis...";

    // Basic NLP methods
    protected virtual List<string> Tokenize(string content)
    {
        return Regex.Matches(content, @"\b\w+\b")
            .Select(m => m.Value.ToLower())
            .ToList();
    }

    protected int CountWords(string content) =>
        Regex.Matches(content, @"\b\w+\b").Count;

    protected int CountSentences(string content) =>
        Regex.Matches(content, @"[.!?]+").Count;

    protected int CountParagraphs(string content) =>
        content.Split(new[] { "\n\n", "\r\n\r\n" }, StringSplitOptions.RemoveEmptyEntries).Length;

    protected List<string> GetUniqueWords(string content) =>
        Tokenize(content).Distinct().OrderBy(w => w).Take(100).ToList();

    protected double GetAverageWordLength(string content)
    {
        var words = Tokenize(content);
        return words.Count > 0 ? words.Average(w => w.Length) : 0;
    }

    // LLM-powered analysis methods
    protected async Task<string> AnalyzeAsync(string content)
    {
        var prompt = $"Analyze this {LanguageName} text and provide insights about its structure, tone, and key themes:\n\n{content}";
        return await CallLlmAsync(prompt);
    }

    protected async Task<string> AnalyzeSentimentAsync(string content)
    {
        var prompt = $"Analyze the sentiment of this {LanguageName} text. Classify as positive, negative, or neutral and explain why:\n\n{content}";
        return await CallLlmAsync(prompt);
    }

    protected async Task<string> SummarizeAsync(string content)
    {
        var prompt = $"Summarize this {LanguageName} text in 2-3 sentences:\n\n{content}";
        return await CallLlmAsync(prompt);
    }

    protected async Task<string> TranslateAsync(string content, string targetLang)
    {
        var prompt = $"Translate this {LanguageName} text to {targetLang}:\n\n{content}";
        return await CallLlmAsync(prompt);
    }

    protected async Task<string> CheckGrammarAsync(string content)
    {
        var prompt = $"Check this {LanguageName} text for grammar and spelling errors. List any issues found:\n\n{content}";
        return await CallLlmAsync(prompt);
    }

    protected async Task<string> ExtractEntitiesAsync(string content)
    {
        var prompt = $"Extract named entities (people, places, organizations, dates) from this {LanguageName} text:\n\n{content}";
        return await CallLlmAsync(prompt);
    }

    protected async Task<string> ExtractKeywordsAsync(string content)
    {
        var prompt = $"Extract the main keywords and key phrases from this {LanguageName} text:\n\n{content}";
        return await CallLlmAsync(prompt);
    }

    protected async Task<string> CallLlmAsync(string prompt)
    {
        // Try Ollama first
        try
        {
            var ollamaResult = await CallOllamaAsync(prompt);
            if (!string.IsNullOrEmpty(ollamaResult))
                return ollamaResult;
        }
        catch { }

        // Fallback to Emergent
        if (!string.IsNullOrEmpty(_emergentKey))
        {
            return await CallEmergentAsync(prompt);
        }

        return "LLM analysis unavailable. Please configure OLLAMA_URL or EMERGENT_LLM_KEY.";
    }

    private async Task<string> CallOllamaAsync(string prompt)
    {
        var payload = new { model = "llama3", prompt, stream = false };
        var response = await _httpClient.PostAsJsonAsync($"{_ollamaUrl}/api/generate", payload);
        
        if (!response.IsSuccessStatusCode)
            return "";
        
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("response").GetString() ?? "";
    }

    private async Task<string> CallEmergentAsync(string prompt)
    {
        var payload = new
        {
            model = "gpt-4o",
            messages = new object[]
            {
                new { role = "system", content = $"You are a {LanguageName} language expert." },
                new { role = "user", content = prompt }
            },
            max_tokens = 2048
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
/// English Language Decoder
/// </summary>
public class EnglishDecoder : NaturalLanguageDecoderBase
{
    public override string Name => "English";
    public override string[] FileExtensions => new[] { "txt", "en.txt" };
    protected override string LanguageCode => "en";
    protected override string LanguageName => "English";

    public override string GetTemplate(string name) => name.ToLower() switch
    {
        "formal" => "Dear Sir/Madam,\n\nI am writing to inform you that...",
        "informal" => "Hey! How's it going? Just wanted to let you know...",
        "business" => "Please find attached the quarterly report for your review.",
        _ => "Enter English text here for analysis..."
    };
}

/// <summary>
/// Spanish Language Decoder
/// </summary>
public class SpanishDecoder : NaturalLanguageDecoderBase
{
    public override string Name => "Spanish";
    public override string[] FileExtensions => new[] { "es.txt", "spa.txt" };
    protected override string LanguageCode => "es";
    protected override string LanguageName => "Spanish";

    public override string GetTemplate(string name) => "Escriba el texto en español aquí para análisis...";
}

/// <summary>
/// French Language Decoder
/// </summary>
public class FrenchDecoder : NaturalLanguageDecoderBase
{
    public override string Name => "French";
    public override string[] FileExtensions => new[] { "fr.txt", "fra.txt" };
    protected override string LanguageCode => "fr";
    protected override string LanguageName => "French";

    public override string GetTemplate(string name) => "Entrez le texte français ici pour l'analyse...";
}

/// <summary>
/// German Language Decoder
/// </summary>
public class GermanDecoder : NaturalLanguageDecoderBase
{
    public override string Name => "German";
    public override string[] FileExtensions => new[] { "de.txt", "deu.txt" };
    protected override string LanguageCode => "de";
    protected override string LanguageName => "German";

    public override string GetTemplate(string name) => "Geben Sie hier deutschen Text zur Analyse ein...";
}

/// <summary>
/// Chinese Language Decoder
/// </summary>
public class ChineseDecoder : NaturalLanguageDecoderBase
{
    public override string Name => "Chinese";
    public override string[] FileExtensions => new[] { "zh.txt", "cn.txt" };
    protected override string LanguageCode => "zh";
    protected override string LanguageName => "Chinese";

    protected override List<string> Tokenize(string content)
    {
        // Chinese character segmentation (each character as token)
        return content.Where(c => !char.IsWhiteSpace(c) && !char.IsPunctuation(c))
            .Select(c => c.ToString())
            .ToList();
    }

    public override string GetTemplate(string name) => "在此输入中文文本进行分析...";
}

/// <summary>
/// Japanese Language Decoder
/// </summary>
public class JapaneseDecoder : NaturalLanguageDecoderBase
{
    public override string Name => "Japanese";
    public override string[] FileExtensions => new[] { "ja.txt", "jpn.txt" };
    protected override string LanguageCode => "ja";
    protected override string LanguageName => "Japanese";

    protected override List<string> Tokenize(string content)
    {
        // Japanese character segmentation
        return content.Where(c => !char.IsWhiteSpace(c) && !char.IsPunctuation(c))
            .Select(c => c.ToString())
            .ToList();
    }

    public override string GetTemplate(string name) => "分析のために日本語のテキストをここに入力してください...";
}

/// <summary>
/// Arabic Language Decoder
/// </summary>
public class ArabicDecoder : NaturalLanguageDecoderBase
{
    public override string Name => "Arabic";
    public override string[] FileExtensions => new[] { "ar.txt", "ara.txt" };
    protected override string LanguageCode => "ar";
    protected override string LanguageName => "Arabic";

    protected override List<string> Tokenize(string content)
    {
        // Arabic tokenization with root extraction awareness
        return Regex.Matches(content, @"[\u0600-\u06FF]+")
            .Select(m => m.Value)
            .ToList();
    }

    public override string GetTemplate(string name) => "أدخل النص العربي هنا للتحليل...";
}

/// <summary>
/// Hindi Language Decoder
/// </summary>
public class HindiDecoder : NaturalLanguageDecoderBase
{
    public override string Name => "Hindi";
    public override string[] FileExtensions => new[] { "hi.txt", "hin.txt" };
    protected override string LanguageCode => "hi";
    protected override string LanguageName => "Hindi";

    protected override List<string> Tokenize(string content)
    {
        // Devanagari script tokenization
        return Regex.Matches(content, @"[\u0900-\u097F]+")
            .Select(m => m.Value)
            .ToList();
    }

    public override string GetTemplate(string name) => "विश्लेषण के लिए यहाँ हिंदी पाठ दर्ज करें...";
}

/// <summary>
/// Multilingual NLP Decoder - Handles multiple languages with auto-detection
/// </summary>
public class MultilingualDecoder : NaturalLanguageDecoderBase
{
    public override string Name => "Multilingual";
    public override string[] FileExtensions => new[] { "txt", "text" };
    protected override string LanguageCode => "multi";
    protected override string LanguageName => "Multilingual";

    private static readonly Dictionary<string, (string Name, string Pattern)> LanguagePatterns = new()
    {
        ["zh"] = ("Chinese", @"[\u4e00-\u9fff]"),
        ["ja"] = ("Japanese", @"[\u3040-\u309f\u30a0-\u30ff]"),
        ["ko"] = ("Korean", @"[\uac00-\ud7af]"),
        ["ar"] = ("Arabic", @"[\u0600-\u06ff]"),
        ["hi"] = ("Hindi", @"[\u0900-\u097f]"),
        ["ru"] = ("Russian", @"[\u0400-\u04ff]"),
        ["el"] = ("Greek", @"[\u0370-\u03ff]"),
        ["he"] = ("Hebrew", @"[\u0590-\u05ff]")
    };

    public override Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var detectedLanguages = DetectLanguages(content);
        var primaryLanguage = detectedLanguages.FirstOrDefault().Key ?? "en";
        
        var result = new Dictionary<string, object>
        {
            ["detectedLanguages"] = detectedLanguages,
            ["primaryLanguage"] = primaryLanguage,
            ["characterCount"] = content.Length,
            ["wordCount"] = CountWords(content),
            ["sentenceCount"] = CountSentences(content),
            ["paragraphCount"] = CountParagraphs(content),
            ["scriptAnalysis"] = AnalyzeScripts(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    private Dictionary<string, double> DetectLanguages(string content)
    {
        var results = new Dictionary<string, int>();
        var total = content.Length;

        foreach (var (code, (name, pattern)) in LanguagePatterns)
        {
            var matches = Regex.Matches(content, pattern).Count;
            if (matches > 0)
                results[name] = matches;
        }

        // Check for Latin script (English/Spanish/French/German etc.)
        var latinMatches = Regex.Matches(content, @"[a-zA-Z]").Count;
        if (latinMatches > 0)
            results["Latin (en/es/fr/de)"] = latinMatches;

        return results
            .OrderByDescending(kv => kv.Value)
            .ToDictionary(kv => kv.Key, kv => total > 0 ? (double)kv.Value / total * 100 : 0);
    }

    private Dictionary<string, int> AnalyzeScripts(string content)
    {
        var scripts = new Dictionary<string, int>
        {
            ["Latin"] = Regex.Matches(content, @"[a-zA-Z]").Count,
            ["CJK"] = Regex.Matches(content, @"[\u4e00-\u9fff\u3040-\u309f\u30a0-\u30ff\uac00-\ud7af]").Count,
            ["Arabic"] = Regex.Matches(content, @"[\u0600-\u06ff]").Count,
            ["Devanagari"] = Regex.Matches(content, @"[\u0900-\u097f]").Count,
            ["Cyrillic"] = Regex.Matches(content, @"[\u0400-\u04ff]").Count,
            ["Greek"] = Regex.Matches(content, @"[\u0370-\u03ff]").Count,
            ["Numbers"] = Regex.Matches(content, @"[0-9]").Count,
            ["Punctuation"] = Regex.Matches(content, @"[\p{P}]").Count
        };

        return scripts.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    public override string GetTemplate(string name) => "This decoder supports multiple languages:\n- English: Hello, World!\n- Spanish: ¡Hola, Mundo!\n- French: Bonjour le monde!\n- German: Hallo Welt!\n- Chinese: 你好世界！\n- Japanese: こんにちは世界！\n- Arabic: مرحبا بالعالم!\n- Hindi: नमस्ते दुनिया!";
}
