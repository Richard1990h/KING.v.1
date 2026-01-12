namespace CodeGenApi.Decoders;

/// <summary>
/// Registry for all available decoders
/// </summary>
public class DecoderRegistry
{
    private readonly Dictionary<string, IDecoder> _decoders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IDecoder> _extensionMap = new(StringComparer.OrdinalIgnoreCase);

    public DecoderRegistry()
    {
        // ========== PROGRAMMING LANGUAGES (15) ==========
        Register(new CSharpDecoder());
        Register(new PythonDecoder());
        Register(new JavaScriptDecoder());
        Register(new TypeScriptDecoder());
        Register(new JavaDecoder());
        Register(new CppDecoder());
        Register(new GoDecoder());
        Register(new RustDecoder());
        Register(new PhpDecoder());
        Register(new RubyDecoder());
        Register(new SwiftDecoder());
        Register(new KotlinDecoder());
        Register(new LuaDecoder());
        Register(new DartDecoder());
        Register(new RLangDecoder());
        
        // ========== MARKUP & DOCUMENTS (5) ==========
        Register(new HtmlDecoder());
        Register(new CssDecoder());
        Register(new MarkdownDecoder());
        Register(new XmlDecoder());
        Register(new LatexDecoder());
        
        // ========== DATA FORMATS (9) ==========
        Register(new JsonDecoder());
        Register(new YamlDecoder());
        Register(new TomlDecoder());
        Register(new CsvDecoder());
        Register(new ProtobufDecoder());
        // Advanced Data Formats
        Register(new AvroDecoder());
        Register(new MessagePackDecoder());
        Register(new ParquetDecoder());
        Register(new BsonDecoder());
        
        // ========== QUERY & RULE LANGUAGES (6) ==========
        Register(new SqlDecoder());
        Register(new GraphQlDecoder());
        Register(new RegexDecoder());
        // Advanced Query Languages
        Register(new XPathDecoder());
        Register(new JsonPathDecoder());
        Register(new RuleEngineDecoder());
        
        // ========== LOW-LEVEL & BINARY (6) ==========
        Register(new AssemblyDecoder());
        Register(new WasmDecoder());
        Register(new HexDecoder());
        // Advanced Low-Level
        Register(new BytecodeDecoder());
        Register(new ElfDecoder());
        Register(new PeDecoder());
        
        // ========== NATURAL LANGUAGE (9) ==========
        Register(new EnglishDecoder());
        Register(new SpanishDecoder());
        Register(new FrenchDecoder());
        Register(new GermanDecoder());
        Register(new ChineseDecoder());
        Register(new JapaneseDecoder());
        Register(new ArabicDecoder());
        Register(new HindiDecoder());
        Register(new MultilingualDecoder());
        
        // ========== MEDIA - AUDIO (4) ==========
        Register(new Mp3Decoder());
        Register(new AacDecoder());
        Register(new FlacDecoder());
        Register(new WavDecoder());
        
        // ========== MEDIA - VIDEO (4) ==========
        Register(new H264Decoder());
        Register(new H265Decoder());
        Register(new Vp9Decoder());
        Register(new Av1Decoder());
        
        // ========== MEDIA - IMAGES (4) ==========
        Register(new PngDecoder());
        Register(new JpegDecoder());
        Register(new GifDecoder());
        Register(new WebPDecoder());
        
        // ========== AI / MODEL OUTPUT (5) ==========
        Register(new TokenizerDecoder());
        Register(new EmbeddingDecoder());
        Register(new SpeechToTextDecoder());
        Register(new OcrDecoder());
        Register(new VisionDecoder());
    }

    public void Register(IDecoder decoder)
    {
        _decoders[decoder.Name] = decoder;
        foreach (var ext in decoder.FileExtensions)
        {
            _extensionMap[ext] = decoder;
        }
    }

    public IDecoder? GetByName(string name) =>
        _decoders.TryGetValue(name, out var d) ? d : null;

    public IDecoder? GetByExtension(string extension) =>
        _extensionMap.TryGetValue(extension.TrimStart('.'), out var d) ? d : null;

    public IDecoder? GetByFilePath(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        return GetByExtension(ext);
    }

    public IEnumerable<IDecoder> GetAll() => _decoders.Values;
    
    public IEnumerable<IDecoder> GetByCategory(string category) =>
        _decoders.Values.Where(d => d.Category.Equals(category, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<IDecoder> GetExecutable() =>
        _decoders.Values.Where(d => d.CanExecute);

    public string DetectLanguage(string content)
    {
        // Simple heuristics for language detection
        if (content.Contains("using System") || content.Contains("namespace ") && content.Contains("class "))
            return "CSharp";
        if (content.Contains("def ") && content.Contains(":") || content.StartsWith("import ") || content.StartsWith("from "))
            return "Python";
        if (content.Contains("function ") || content.Contains("const ") || content.Contains("let ") || content.Contains("var "))
            return content.Contains(": ") && (content.Contains("interface ") || content.Contains(": string") || content.Contains(": number")) ? "TypeScript" : "JavaScript";
        if (content.Contains("public class ") && content.Contains("public static void main"))
            return "Java";
        if (content.Contains("#include") || content.Contains("int main("))
            return "Cpp";
        if (content.Contains("package main") || content.Contains("func "))
            return "Go";
        if (content.Contains("fn main") || content.Contains("let mut "))
            return "Rust";
        if (content.Contains("<?php"))
            return "Php";
        if (content.Contains("<!DOCTYPE") || content.Contains("<html"))
            return "Html";
        if (content.TrimStart().StartsWith("{") || content.TrimStart().StartsWith("["))
            return "Json";
        if (content.Contains("---") || (content.Contains(":") && !content.Contains(";")))
            return "Yaml";
        if (content.StartsWith("SELECT ") || content.StartsWith("INSERT ") || content.StartsWith("CREATE "))
            return "Sql";
        
        return "Unknown";
    }
}
