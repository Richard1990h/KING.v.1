using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Xml.XPath;
using System.Text.Json;

namespace CodeGenApi.Decoders;

/// <summary>
/// XPath Decoder - XML path language
/// </summary>
public class XPathDecoder : IDecoder
{
    public string Name => "XPath";
    public string[] FileExtensions => new[] { "xpath" };
    public string Category => "Query";
    public bool CanExecute => true;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["expression"] = content,
            ["components"] = AnalyzeXPath(content),
            ["axes"] = ExtractAxes(content),
            ["predicates"] = ExtractPredicates(content),
            ["functions"] = ExtractFunctions(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        if (string.IsNullOrEmpty(options?.Input))
            return Task.FromResult(new ExecuteResult(false, "", "Provide XML document as input"));

        try
        {
            var xpath = content.Trim();
            var xml = XDocument.Parse(options.Input);
            
            var results = xml.XPathEvaluate(xpath);
            var output = new StringBuilder();
            output.AppendLine($"XPath: {xpath}");
            output.AppendLine("Results:");

            if (results is IEnumerable<object> enumerable)
            {
                foreach (var item in enumerable)
                {
                    if (item is XElement elem)
                        output.AppendLine($"  - {elem.ToString()}");
                    else if (item is XAttribute attr)
                        output.AppendLine($"  - @{attr.Name}=\"{attr.Value}\"");
                    else
                        output.AppendLine($"  - {item}");
                }
            }
            else
            {
                output.AppendLine($"  {results}");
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
        var validation = Validate(content);
        return Task.FromResult(new CompileResult(
            validation.IsValid,
            validation.IsValid ? "XPath expression is valid" : "XPath validation failed",
            validation.IsValid ? null : string.Join("\n", validation.Issues.Select(i => i.Message))
        ));
    }

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        // Basic XPath syntax validation
        var bracketCount = content.Count(c => c == '[') - content.Count(c => c == ']');
        if (bracketCount != 0)
            issues.Add(new ValidationIssue("XP001", "Unbalanced brackets in predicate"));

        var parenCount = content.Count(c => c == '(') - content.Count(c => c == ')');
        if (parenCount != 0)
            issues.Add(new ValidationIssue("XP002", "Unbalanced parentheses"));
        
        return new ValidationResult(issues.Count == 0, issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "basic" => "//element[@attribute='value']",
        "axis" => "//parent::div/child::span",
        "predicate" => "//item[position() > 1 and position() < 5]",
        "function" => "//text()[contains(., 'search')]",
        _ => "//node[@attr='value']/child"
    };

    private Dictionary<string, object> AnalyzeXPath(string xpath)
    {
        return new Dictionary<string, object>
        {
            ["isAbsolute"] = xpath.StartsWith("/") && !xpath.StartsWith("//"),
            ["isDescendant"] = xpath.StartsWith("//"),
            ["hasPredicate"] = xpath.Contains("["),
            ["hasFunction"] = Regex.IsMatch(xpath, @"\w+\(")
        };
    }

    private List<string> ExtractAxes(string xpath)
    {
        var axes = new[] { "ancestor", "ancestor-or-self", "attribute", "child", "descendant", 
            "descendant-or-self", "following", "following-sibling", "namespace", "parent", 
            "preceding", "preceding-sibling", "self" };
        return axes.Where(a => xpath.Contains($"{a}::")).ToList();
    }

    private List<string> ExtractPredicates(string xpath) =>
        Regex.Matches(xpath, @"\[([^\]]+)\]")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractFunctions(string xpath) =>
        Regex.Matches(xpath, @"(\w+)\(")
            .Select(m => m.Groups[1].Value)
            .Where(f => !new[] { "and", "or", "not" }.Contains(f))
            .Distinct().ToList();
}

/// <summary>
/// JSONPath Decoder - JSON query language
/// </summary>
public class JsonPathDecoder : IDecoder
{
    public string Name => "JsonPath";
    public string[] FileExtensions => new[] { "jsonpath" };
    public string Category => "Query";
    public bool CanExecute => true;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["expression"] = content,
            ["components"] = AnalyzeJsonPath(content),
            ["filters"] = ExtractFilters(content),
            ["operators"] = ExtractOperators(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        if (string.IsNullOrEmpty(options?.Input))
            return Task.FromResult(new ExecuteResult(false, "", "Provide JSON document as input"));

        try
        {
            var jsonPath = content.Trim();
            var json = JsonDocument.Parse(options.Input);
            
            // Simple JSONPath implementation for common patterns
            var results = EvaluateJsonPath(json.RootElement, jsonPath);
            
            var output = new StringBuilder();
            output.AppendLine($"JSONPath: {jsonPath}");
            output.AppendLine($"Results ({results.Count}):");
            
            foreach (var result in results)
            {
                output.AppendLine($"  - {result}");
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
        var validation = Validate(content);
        return Task.FromResult(new CompileResult(
            validation.IsValid,
            validation.IsValid ? "JSONPath expression is valid" : "JSONPath validation failed",
            validation.IsValid ? null : string.Join("\n", validation.Issues.Select(i => i.Message))
        ));
    }

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        if (!content.StartsWith("$"))
            issues.Add(new ValidationIssue("JP001", "JSONPath should start with '$'", Severity: "warning"));

        var bracketCount = content.Count(c => c == '[') - content.Count(c => c == ']');
        if (bracketCount != 0)
            issues.Add(new ValidationIssue("JP002", "Unbalanced brackets"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "basic" => "$.store.book[0].title",
        "wildcard" => "$.store.book[*].author",
        "filter" => "$.store.book[?(@.price < 10)]",
        "recursive" => "$..author",
        "slice" => "$.store.book[0:2]",
        _ => "$.root.path[0].property"
    };

    private Dictionary<string, object> AnalyzeJsonPath(string path)
    {
        return new Dictionary<string, object>
        {
            ["isRoot"] = path.StartsWith("$"),
            ["hasRecursive"] = path.Contains(".."),
            ["hasWildcard"] = path.Contains("*"),
            ["hasFilter"] = path.Contains("?("),
            ["hasSlice"] = Regex.IsMatch(path, @"\[\d*:\d*\]")
        };
    }

    private List<string> ExtractFilters(string path) =>
        Regex.Matches(path, @"\?\(([^)]+)\)")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractOperators(string path)
    {
        var ops = new List<string>();
        if (path.Contains("..")) ops.Add("recursive descent");
        if (path.Contains("*")) ops.Add("wildcard");
        if (path.Contains("[?")) ops.Add("filter");
        if (Regex.IsMatch(path, @"\[\d+\]")) ops.Add("index");
        if (Regex.IsMatch(path, @"\[\d*:\d*\]")) ops.Add("slice");
        return ops;
    }

    private List<string> EvaluateJsonPath(JsonElement root, string path)
    {
        var results = new List<string>();
        
        // Simple implementation for common patterns
        if (path == "$")
        {
            results.Add(root.ToString());
            return results;
        }

        // Handle recursive descent
        if (path.Contains(".."))
        {
            var fieldName = path.Split("..").Last().Trim('.');
            FindRecursive(root, fieldName, results);
            return results;
        }

        // Handle simple dot notation
        var current = root;
        var parts = path.TrimStart('$', '.').Split('.');
        
        foreach (var part in parts)
        {
            if (string.IsNullOrEmpty(part)) continue;
            
            // Handle array index
            var match = Regex.Match(part, @"(\w+)\[(\d+|\*)\]");
            if (match.Success)
            {
                var propName = match.Groups[1].Value;
                var index = match.Groups[2].Value;
                
                if (current.TryGetProperty(propName, out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    if (index == "*")
                    {
                        foreach (var item in arr.EnumerateArray())
                            results.Add(item.ToString());
                        return results;
                    }
                    else if (int.TryParse(index, out var idx) && idx < arr.GetArrayLength())
                    {
                        current = arr[idx];
                    }
                }
            }
            else if (current.TryGetProperty(part, out var prop))
            {
                current = prop;
            }
        }
        
        results.Add(current.ToString());
        return results;
    }

    private void FindRecursive(JsonElement element, string fieldName, List<string> results)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in element.EnumerateObject())
            {
                if (prop.Name == fieldName)
                    results.Add(prop.Value.ToString());
                FindRecursive(prop.Value, fieldName, results);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                FindRecursive(item, fieldName, results);
            }
        }
    }
}

/// <summary>
/// Rule Engine Decoder - Business rules interpreter
/// </summary>
public class RuleEngineDecoder : IDecoder
{
    public string Name => "RuleEngine";
    public string[] FileExtensions => new[] { "rules", "drl" };
    public string Category => "Query";
    public bool CanExecute => true;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["rules"] = ExtractRules(content),
            ["conditions"] = ExtractConditions(content),
            ["actions"] = ExtractActions(content),
            ["variables"] = ExtractVariables(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        try
        {
            var rules = ParseRules(content);
            var input = !string.IsNullOrEmpty(options?.Input) 
                ? JsonDocument.Parse(options.Input).RootElement 
                : default;

            var output = new StringBuilder();
            output.AppendLine("Rule Evaluation:");
            output.AppendLine($"Input: {options?.Input ?? "(none)"}");
            output.AppendLine();

            foreach (var rule in rules)
            {
                var result = EvaluateRule(rule, input);
                output.AppendLine($"Rule '{rule.Name}': {(result ? "FIRED" : "not matched")}");
                if (result)
                {
                    output.AppendLine($"  Action: {rule.Action}");
                }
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
        var validation = Validate(content);
        var rules = ExtractRules(content);
        
        return Task.FromResult(new CompileResult(
            validation.IsValid,
            $"Compiled {rules.Count} rule(s)",
            validation.IsValid ? null : string.Join("\n", validation.Issues.Select(i => i.Message))
        ));
    }

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        var rules = ExtractRules(content);
        
        if (rules.Count == 0)
            issues.Add(new ValidationIssue("RULE001", "No rules found"));

        var conditions = ExtractConditions(content);
        var actions = ExtractActions(content);
        
        if (rules.Count > 0 && conditions.Count == 0)
            issues.Add(new ValidationIssue("RULE002", "Rules have no conditions", Severity: "warning"));
        
        if (rules.Count > 0 && actions.Count == 0)
            issues.Add(new ValidationIssue("RULE003", "Rules have no actions", Severity: "warning"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => "rule \"DiscountRule\"\n  when\n    customer.age >= 65\n    OR customer.membershipLevel == \"gold\"\n  then\n    discount = 0.15\n    message = \"Senior or Gold member discount applied\"\nend\n\nrule \"FreeShipping\"\n  when\n    order.total > 100\n  then\n    shipping.cost = 0\n    shipping.method = \"standard\"\nend";

    private List<string> ExtractRules(string content) =>
        Regex.Matches(content, @"rule\s+[""']([^""']+)[""']", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractConditions(string content) =>
        Regex.Matches(content, @"when\s*([\s\S]*?)(?:then|$)", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();

    private List<string> ExtractActions(string content) =>
        Regex.Matches(content, @"then\s*([\s\S]*?)(?:end|$)", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();

    private List<string> ExtractVariables(string content) =>
        Regex.Matches(content, @"(\w+\.\w+)")
            .Select(m => m.Groups[1].Value).Distinct().ToList();

    private class Rule
    {
        public string Name { get; set; } = "";
        public string Condition { get; set; } = "";
        public string Action { get; set; } = "";
    }

    private List<Rule> ParseRules(string content)
    {
        var rules = new List<Rule>();
        var matches = Regex.Matches(content, 
            @"rule\s+[""']([^""']+)[""']\s*when\s*([\s\S]*?)\s*then\s*([\s\S]*?)\s*end",
            RegexOptions.IgnoreCase);

        foreach (Match match in matches)
        {
            rules.Add(new Rule
            {
                Name = match.Groups[1].Value,
                Condition = match.Groups[2].Value.Trim(),
                Action = match.Groups[3].Value.Trim()
            });
        }

        return rules;
    }

    private bool EvaluateRule(Rule rule, JsonElement input)
    {
        // Simple condition evaluation (for demo purposes)
        // In production, use a proper expression evaluator
        if (input.ValueKind == JsonValueKind.Undefined)
            return false;

        // Just check if all referenced variables exist in input
        var variables = Regex.Matches(rule.Condition, @"(\w+)\.(\w+)")
            .Select(m => (obj: m.Groups[1].Value, prop: m.Groups[2].Value));

        foreach (var (obj, prop) in variables)
        {
            if (input.TryGetProperty(obj, out var objElement))
            {
                if (!objElement.TryGetProperty(prop, out _))
                    return false;
            }
        }

        return true; // Simplified: returns true if all variables exist
    }
}
