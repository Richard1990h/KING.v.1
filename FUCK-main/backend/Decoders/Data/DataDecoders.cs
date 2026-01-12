using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

/// <summary>
/// JSON Decoder
/// </summary>
public class JsonDecoder : IDecoder
{
    public string Name => "Json";
    public string[] FileExtensions => new[] { "json", "jsonc", "json5" };
    public string Category => "Data";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        try
        {
            var doc = JsonDocument.Parse(content);
            var result = new Dictionary<string, object>
            {
                ["type"] = doc.RootElement.ValueKind.ToString(),
                ["propertyCount"] = doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.EnumerateObject().Count() : 0,
                ["arrayLength"] = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.GetArrayLength() : 0
            };
            
            if (options?.Pretty == true)
            {
                var formatted = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
                return Task.FromResult(new DecodeResult(true, formatted, null, result));
            }
            
            return Task.FromResult(new DecodeResult(true, content, null, result));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new DecodeResult(false, content, ex.Message));
        }
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "JSON cannot be executed"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "JSON does not require compilation"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        try
        {
            JsonDocument.Parse(content);
        }
        catch (JsonException ex)
        {
            issues.Add(new ValidationIssue("JSON001", ex.Message, (int?)ex.LineNumber));
        }
        return new ValidationResult(issues.Count == 0, issues);
    }

    public string GetTemplate(string name) => "{\n  \"name\": \"example\",\n  \"version\": \"1.0.0\",\n  \"items\": []\n}";
}

/// <summary>
/// YAML Decoder
/// </summary>
public class YamlDecoder : IDecoder
{
    public string Name => "Yaml";
    public string[] FileExtensions => new[] { "yaml", "yml" };
    public string Category => "Data";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        // Basic YAML parsing (without external library)
        var result = new Dictionary<string, object>
        {
            ["keys"] = ExtractTopLevelKeys(content),
            ["lineCount"] = content.Split('\n').Length,
            ["hasLists"] = content.Contains("- "),
            ["hasNestedObjects"] = Regex.IsMatch(content, @"^\s+\w+:", RegexOptions.Multiline)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "YAML cannot be executed"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "YAML does not require compilation"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        // Basic YAML validation
        var lines = content.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Contains("\t"))
                issues.Add(new ValidationIssue("YAML001", "Tabs not allowed in YAML, use spaces", i + 1, Severity: "warning"));
        }
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => "name: example\nversion: 1.0.0\nitems:\n  - item1\n  - item2\nconfig:\n  enabled: true\n  port: 8080";

    private List<string> ExtractTopLevelKeys(string content) =>
        Regex.Matches(content, @"^(\w+):", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToList();
}

/// <summary>
/// TOML Decoder
/// </summary>
public class TomlDecoder : IDecoder
{
    public string Name => "Toml";
    public string[] FileExtensions => new[] { "toml" };
    public string Category => "Data";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["sections"] = ExtractSections(content),
            ["keys"] = ExtractKeys(content),
            ["arrays"] = ExtractArrays(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "TOML cannot be executed"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "TOML does not require compilation"));

    public ValidationResult Validate(string content) =>
        new ValidationResult(true, new List<ValidationIssue>());

    public string GetTemplate(string name) => "[package]\nname = \"example\"\nversion = \"1.0.0\"\n\n[dependencies]\nserde = \"1.0\"";

    private List<string> ExtractSections(string content) =>
        Regex.Matches(content, @"^\[([^\]]+)\]", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractKeys(string content) =>
        Regex.Matches(content, @"^(\w+)\s*=", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractArrays(string content) =>
        Regex.Matches(content, @"^\[\[([^\]]+)\]\]", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToList();
}

/// <summary>
/// CSV Decoder
/// </summary>
public class CsvDecoder : IDecoder
{
    public string Name => "Csv";
    public string[] FileExtensions => new[] { "csv", "tsv" };
    public string Category => "Data";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var delimiter = content.Contains('\t') ? '\t' : ',';
        
        var headers = lines.Length > 0 ? ParseLine(lines[0], delimiter) : Array.Empty<string>();
        var rows = lines.Skip(1).Select(l => ParseLine(l, delimiter)).ToList();
        
        var result = new Dictionary<string, object>
        {
            ["headers"] = headers.ToList(),
            ["rowCount"] = rows.Count,
            ["columnCount"] = headers.Length,
            ["delimiter"] = delimiter.ToString()
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "CSV cannot be executed"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "CSV does not require compilation"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var delimiter = content.Contains('\t') ? '\t' : ',';
        
        if (lines.Length > 0)
        {
            var headerCount = ParseLine(lines[0], delimiter).Length;
            for (int i = 1; i < lines.Length; i++)
            {
                var colCount = ParseLine(lines[i], delimiter).Length;
                if (colCount != headerCount)
                    issues.Add(new ValidationIssue("CSV001", $"Row {i + 1} has {colCount} columns, expected {headerCount}", i + 1, Severity: "warning"));
            }
        }
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => "id,name,email,created_at\n1,Alice,alice@example.com,2024-01-01\n2,Bob,bob@example.com,2024-01-02";

    private string[] ParseLine(string line, char delimiter)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        
        foreach (var c in line)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (c == delimiter && !inQuotes)
            {
                result.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        result.Add(current.ToString().Trim());
        
        return result.ToArray();
    }
}

/// <summary>
/// Protocol Buffers Decoder (schema only)
/// </summary>
public class ProtobufDecoder : IDecoder
{
    public string Name => "Protobuf";
    public string[] FileExtensions => new[] { "proto" };
    public string Category => "Data";
    public bool CanExecute => false;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["messages"] = ExtractMessages(content),
            ["services"] = ExtractServices(content),
            ["enums"] = ExtractEnums(content),
            ["imports"] = ExtractImports(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "Protobuf schemas cannot be executed"));

    public async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"proto_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var protoFile = Path.Combine(tempDir, "schema.proto");
            await File.WriteAllTextAsync(protoFile, content);
            
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "protoc",
                Arguments = $"--csharp_out=\"{tempDir}\" \"{protoFile}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            
            using var process = new System.Diagnostics.Process { StartInfo = psi };
            var error = new StringBuilder();
            process.ErrorDataReceived += (s, e) => { if (e.Data != null) error.AppendLine(e.Data); };
            process.Start();
            process.BeginErrorReadLine();
            process.WaitForExit(30000);
            
            return new CompileResult(process.ExitCode == 0, "Protobuf compiled", error.ToString());
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        if (!content.Contains("syntax"))
            issues.Add(new ValidationIssue("PROTO001", "Missing syntax declaration", Severity: "warning"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => "syntax = \"proto3\";\n\npackage example;\n\nmessage Person {\n    string name = 1;\n    int32 age = 2;\n    repeated string emails = 3;\n}\n\nservice PersonService {\n    rpc GetPerson (PersonRequest) returns (Person);\n}\n\nmessage PersonRequest {\n    string id = 1;\n}";

    private List<string> ExtractMessages(string content) =>
        Regex.Matches(content, @"message\s+(\w+)")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractServices(string content) =>
        Regex.Matches(content, @"service\s+(\w+)")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractEnums(string content) =>
        Regex.Matches(content, @"enum\s+(\w+)")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractImports(string content) =>
        Regex.Matches(content, @"import\s+""([^""]+)""")
            .Select(m => m.Groups[1].Value).ToList();
}
