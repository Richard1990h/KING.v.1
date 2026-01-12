using System.Text;
using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

/// <summary>
/// SQL Decoder
/// </summary>
public class SqlDecoder : IDecoder
{
    public string Name => "Sql";
    public string[] FileExtensions => new[] { "sql" };
    public string Category => "Query";
    public bool CanExecute => false; // Would need DB connection
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["statements"] = ClassifyStatements(content),
            ["tables"] = ExtractTables(content),
            ["columns"] = ExtractColumns(content),
            ["joins"] = CountJoins(content),
            ["subqueries"] = CountSubqueries(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "SQL execution requires database connection"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "SQL does not require compilation"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        // Check for dangerous operations
        if (Regex.IsMatch(content, @"DROP\s+TABLE", RegexOptions.IgnoreCase))
            issues.Add(new ValidationIssue("SQL001", "DROP TABLE detected", Severity: "warning"));
        
        if (Regex.IsMatch(content, @"DELETE\s+FROM\s+\w+\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline))
            issues.Add(new ValidationIssue("SQL002", "DELETE without WHERE clause", Severity: "warning"));
        
        if (Regex.IsMatch(content, @"SELECT\s+\*", RegexOptions.IgnoreCase))
            issues.Add(new ValidationIssue("SQL003", "SELECT * should be avoided in production", Severity: "warning"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "select" => "SELECT id, name, email\nFROM users\nWHERE active = 1\nORDER BY created_at DESC\nLIMIT 10;",
        "create" => "CREATE TABLE users (\n    id INT PRIMARY KEY AUTO_INCREMENT,\n    name VARCHAR(100) NOT NULL,\n    email VARCHAR(255) UNIQUE NOT NULL,\n    created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP\n);",
        "insert" => "INSERT INTO users (name, email)\nVALUES ('John Doe', 'john@example.com');",
        _ => GetTemplate("select")
    };

    private Dictionary<string, int> ClassifyStatements(string content)
    {
        var stats = new Dictionary<string, int>();
        var types = new[] { "SELECT", "INSERT", "UPDATE", "DELETE", "CREATE", "ALTER", "DROP" };
        
        foreach (var type in types)
        {
            var count = Regex.Matches(content, $@"\b{type}\b", RegexOptions.IgnoreCase).Count;
            if (count > 0) stats[type] = count;
        }
        
        return stats;
    }

    private List<string> ExtractTables(string content) =>
        Regex.Matches(content, @"(?:FROM|JOIN|INTO|UPDATE|TABLE)\s+([\w.]+)", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value).Distinct().ToList();

    private List<string> ExtractColumns(string content) =>
        Regex.Matches(content, @"SELECT\s+(.+?)\s+FROM", RegexOptions.IgnoreCase | RegexOptions.Singleline)
            .SelectMany(m => m.Groups[1].Value.Split(',').Select(c => c.Trim())).ToList();

    private int CountJoins(string content) =>
        Regex.Matches(content, @"\bJOIN\b", RegexOptions.IgnoreCase).Count;

    private int CountSubqueries(string content) =>
        Regex.Matches(content, @"\(\s*SELECT", RegexOptions.IgnoreCase).Count;
}

/// <summary>
/// GraphQL Decoder
/// </summary>
public class GraphQlDecoder : IDecoder
{
    public string Name => "GraphQL";
    public string[] FileExtensions => new[] { "graphql", "gql" };
    public string Category => "Query";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["queries"] = ExtractOperations(content, "query"),
            ["mutations"] = ExtractOperations(content, "mutation"),
            ["subscriptions"] = ExtractOperations(content, "subscription"),
            ["types"] = ExtractTypes(content),
            ["fragments"] = ExtractFragments(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "GraphQL requires a server endpoint"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "GraphQL does not require compilation"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        var braceCount = content.Count(c => c == '{') - content.Count(c => c == '}');
        if (braceCount != 0)
            issues.Add(new ValidationIssue("GQL001", "Unbalanced braces"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "query" => "query GetUser($id: ID!) {\n  user(id: $id) {\n    id\n    name\n    email\n    posts {\n      title\n    }\n  }\n}",
        "mutation" => "mutation CreateUser($input: CreateUserInput!) {\n  createUser(input: $input) {\n    id\n    name\n  }\n}",
        "schema" => "type User {\n  id: ID!\n  name: String!\n  email: String!\n  posts: [Post!]!\n}\n\ntype Post {\n  id: ID!\n  title: String!\n  content: String\n  author: User!\n}\n\ntype Query {\n  user(id: ID!): User\n  users: [User!]!\n}\n\ntype Mutation {\n  createUser(input: CreateUserInput!): User!\n}",
        _ => GetTemplate("query")
    };

    private List<string> ExtractOperations(string content, string opType) =>
        Regex.Matches(content, $@"{opType}\s+(\w+)", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractTypes(string content) =>
        Regex.Matches(content, @"type\s+(\w+)")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractFragments(string content) =>
        Regex.Matches(content, @"fragment\s+(\w+)")
            .Select(m => m.Groups[1].Value).ToList();
}

/// <summary>
/// Regex Decoder
/// </summary>
public class RegexDecoder : IDecoder
{
    public string Name => "Regex";
    public string[] FileExtensions => new[] { "regex" };
    public string Category => "Query";
    public bool CanExecute => true;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        try
        {
            var regex = new Regex(content);
            var result = new Dictionary<string, object>
            {
                ["pattern"] = content,
                ["groupCount"] = regex.GetGroupNumbers().Length - 1,
                ["groupNames"] = regex.GetGroupNames().Where(n => n != "0").ToList()
            };
            return Task.FromResult(new DecodeResult(true, content, null, result));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new DecodeResult(false, content, ex.Message));
        }
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        try
        {
            var regex = new Regex(content);
            var testInput = options?.Input ?? "";
            var matches = regex.Matches(testInput);
            
            var output = new StringBuilder();
            output.AppendLine($"Pattern: {content}");
            output.AppendLine($"Input: {testInput}");
            output.AppendLine($"Matches: {matches.Count}");
            
            foreach (Match match in matches)
            {
                output.AppendLine($"  - '{match.Value}' at index {match.Index}");
            }
            
            return Task.FromResult(new ExecuteResult(true, output.ToString()));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new ExecuteResult(false, "", ex.Message));
        }
    }

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        try
        {
            var regex = new Regex(content, RegexOptions.Compiled);
            return Task.FromResult(new CompileResult(true, "Regex compiled successfully"));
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
            new Regex(content);
        }
        catch (Exception ex)
        {
            issues.Add(new ValidationIssue("REGEX001", ex.Message));
        }
        return new ValidationResult(issues.Count == 0, issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "email" => @"^[\w.-]+@[\w.-]+\.\w+$",
        "phone" => @"^\+?[1-9]\d{1,14}$",
        "url" => @"https?://[\w.-]+(?:/[\w.-]*)*",
        "ip" => @"^(?:(?:25[0-5]|2[0-4][0-9]|[01]?[0-9][0-9]?)\.){3}(?:25[0-5]|2[0-4][0-9]|[01]?[0-9][0-9]?)$",
        _ => @"\w+"
    };
}
