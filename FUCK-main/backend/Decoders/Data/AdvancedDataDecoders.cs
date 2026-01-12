using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

/// <summary>
/// Avro Data Decoder - Schema-based binary serialization
/// </summary>
public class AvroDecoder : IDecoder
{
    public string Name => "Avro";
    public string[] FileExtensions => new[] { "avro", "avsc" };
    public string Category => "Data";
    public bool CanExecute => false;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        // Parse Avro schema (JSON format)
        var result = new Dictionary<string, object>
        {
            ["format"] = "Apache Avro",
            ["types"] = ExtractTypes(content),
            ["fields"] = ExtractFields(content),
            ["namespace"] = ExtractNamespace(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "Avro schemas cannot be executed directly"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        // Validate schema
        var validation = Validate(content);
        return Task.FromResult(new CompileResult(
            validation.IsValid,
            validation.IsValid ? "Avro schema is valid" : "Schema validation failed",
            validation.IsValid ? null : string.Join("\n", validation.Issues.Select(i => i.Message))
        ));
    }

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        try
        {
            var json = JsonDocument.Parse(content);
            if (!json.RootElement.TryGetProperty("type", out _))
                issues.Add(new ValidationIssue("AVRO001", "Schema must have a 'type' field"));
        }
        catch (JsonException ex)
        {
            issues.Add(new ValidationIssue("AVRO002", $"Invalid JSON: {ex.Message}"));
        }
        
        return new ValidationResult(issues.Count == 0, issues);
    }

    public string GetTemplate(string name) => "{\n  \"type\": \"record\",\n  \"name\": \"User\",\n  \"namespace\": \"com.example\",\n  \"fields\": [\n    {\"name\": \"id\", \"type\": \"long\"},\n    {\"name\": \"name\", \"type\": \"string\"},\n    {\"name\": \"email\", \"type\": [\"null\", \"string\"], \"default\": null}\n  ]\n}";

    private List<string> ExtractTypes(string content) =>
        Regex.Matches(content, @"""type""\s*:\s*""(\w+)""")
            .Select(m => m.Groups[1].Value).Distinct().ToList();

    private List<string> ExtractFields(string content) =>
        Regex.Matches(content, @"""name""\s*:\s*""(\w+)""")
            .Select(m => m.Groups[1].Value).ToList();

    private string? ExtractNamespace(string content)
    {
        var match = Regex.Match(content, @"""namespace""\s*:\s*""([^""]+)""");
        return match.Success ? match.Groups[1].Value : null;
    }
}

/// <summary>
/// MessagePack Decoder - Efficient binary serialization
/// </summary>
public class MessagePackDecoder : IDecoder
{
    public string Name => "MessagePack";
    public string[] FileExtensions => new[] { "msgpack", "mp" };
    public string Category => "Data";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        // MessagePack is binary, so content might be base64 encoded
        var result = new Dictionary<string, object>
        {
            ["format"] = "MessagePack",
            ["description"] = "Efficient binary serialization format",
            ["characteristics"] = new[] { "Binary", "Compact", "Cross-platform", "Schema-less" }
        };

        if (IsBase64(content))
        {
            try
            {
                var bytes = Convert.FromBase64String(content);
                result["byteLength"] = bytes.Length;
                result["hexPreview"] = BitConverter.ToString(bytes.Take(32).ToArray());
            }
            catch { }
        }
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "MessagePack cannot be executed"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "MessagePack is a runtime format"));

    public ValidationResult Validate(string content) =>
        new ValidationResult(true, new List<ValidationIssue>());

    public string GetTemplate(string name) => "MessagePack is a binary format. Example JSON equivalent:\n{\n  \"compact\": true,\n  \"schema\": 0,\n  \"data\": [1, 2, 3]\n}\n\nPacked as: 83 a7 636f6d70616374 c3 a6 736368656d61 00 a4 64617461 93 01 02 03";

    private bool IsBase64(string content) =>
        !string.IsNullOrEmpty(content) && 
        content.Length % 4 == 0 && 
        Regex.IsMatch(content.Trim(), @"^[A-Za-z0-9+/]*={0,2}$");
}

/// <summary>
/// Parquet Decoder - Columnar storage format
/// </summary>
public class ParquetDecoder : IDecoder
{
    public string Name => "Parquet";
    public string[] FileExtensions => new[] { "parquet", "pq" };
    public string Category => "Data";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["format"] = "Apache Parquet",
            ["description"] = "Columnar storage format for analytics",
            ["characteristics"] = new[] 
            { 
                "Columnar storage", 
                "Efficient compression", 
                "Schema evolution",
                "Predicate pushdown",
                "Used by Spark, Presto, etc."
            }
        };
        
        // Check if it's a file path
        if (File.Exists(content.Trim()))
        {
            var fileInfo = new FileInfo(content.Trim());
            result["fileSize"] = fileInfo.Length;
            result["fileName"] = fileInfo.Name;
        }
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "Use Spark/Pandas to query Parquet files"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "Parquet is a storage format"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        if (File.Exists(content.Trim()))
        {
            var bytes = new byte[4];
            using (var fs = File.OpenRead(content.Trim()))
            {
                fs.Read(bytes, 0, 4);
            }
            // Parquet magic number: PAR1
            if (Encoding.ASCII.GetString(bytes) != "PAR1")
                issues.Add(new ValidationIssue("PQ001", "Invalid Parquet file header"));
        }
        
        return new ValidationResult(issues.Count == 0, issues);
    }

    public string GetTemplate(string name) => "Parquet is a binary columnar format.\n\nSchema example (in Spark):\nroot\n |-- id: long (nullable = true)\n |-- name: string (nullable = true)\n |-- timestamp: timestamp (nullable = true)\n |-- values: array (nullable = true)\n |    |-- element: double (containsNull = true)";
}

/// <summary>
/// BSON Decoder - Binary JSON (MongoDB)
/// </summary>
public class BsonDecoder : IDecoder
{
    public string Name => "Bson";
    public string[] FileExtensions => new[] { "bson" };
    public string Category => "Data";
    public bool CanExecute => false;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["format"] = "BSON (Binary JSON)",
            ["description"] = "Binary-encoded serialization of JSON-like documents",
            ["usedBy"] = "MongoDB",
            ["characteristics"] = new[] 
            { 
                "Binary format", 
                "Extended types (Date, Binary, ObjectId)",
                "Ordered elements",
                "Efficient traversal"
            }
        };

        // Try to parse as JSON (human-readable representation)
        try
        {
            var json = JsonDocument.Parse(content);
            result["documentType"] = json.RootElement.ValueKind.ToString();
            result["fieldCount"] = json.RootElement.ValueKind == JsonValueKind.Object 
                ? json.RootElement.EnumerateObject().Count() 
                : 0;
        }
        catch { }
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "BSON is a data format, use MongoDB to query"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        // Convert JSON to BSON-like representation
        try
        {
            var json = JsonDocument.Parse(content);
            return Task.FromResult(new CompileResult(true, "JSON parsed successfully, ready for BSON encoding"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new CompileResult(false, "", ex.Message));
        }
    }

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        try
        {
            JsonDocument.Parse(content);
        }
        catch (JsonException ex)
        {
            issues.Add(new ValidationIssue("BSON001", $"Invalid JSON structure: {ex.Message}"));
        }
        
        return new ValidationResult(issues.Count == 0, issues);
    }

    public string GetTemplate(string name) => "{\n  \"_id\": {\"$oid\": \"507f1f77bcf86cd799439011\"},\n  \"name\": \"John Doe\",\n  \"email\": \"john@example.com\",\n  \"created\": {\"$date\": \"2024-01-01T00:00:00Z\"},\n  \"data\": {\"$binary\": {\"base64\": \"SGVsbG8=\", \"subType\": \"00\"}}\n}";
}
