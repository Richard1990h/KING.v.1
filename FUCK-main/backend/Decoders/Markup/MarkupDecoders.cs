using System.Text;
using System.Text.RegularExpressions;
using System.Web;

namespace CodeGenApi.Decoders;

/// <summary>
/// HTML Document Decoder
/// </summary>
public class HtmlDecoder : IDecoder
{
    public string Name => "Html";
    public string[] FileExtensions => new[] { "html", "htm", "xhtml" };
    public string Category => "Markup";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["title"] = ExtractTitle(content),
            ["headings"] = ExtractHeadings(content),
            ["links"] = ExtractLinks(content),
            ["images"] = ExtractImages(content),
            ["scripts"] = ExtractScripts(content),
            ["styles"] = ExtractStyles(content),
            ["meta"] = ExtractMeta(content)
        };
        
        if (options?.TargetFormat == "text")
        {
            var text = StripTags(content);
            return Task.FromResult(new DecodeResult(true, text, null, result));
        }
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "HTML cannot be executed directly"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "HTML does not require compilation"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        if (!content.Contains("<!DOCTYPE") && !content.Contains("<!doctype"))
            issues.Add(new ValidationIssue("HTML001", "Missing DOCTYPE declaration", Severity: "warning"));
        
        if (!content.Contains("<html"))
            issues.Add(new ValidationIssue("HTML002", "Missing <html> tag", Severity: "warning"));
        
        if (!content.Contains("<head"))
            issues.Add(new ValidationIssue("HTML003", "Missing <head> tag", Severity: "warning"));
        
        if (!content.Contains("<body"))
            issues.Add(new ValidationIssue("HTML004", "Missing <body> tag", Severity: "warning"));
        
        // Check for unclosed tags (basic check)
        var openTags = Regex.Matches(content, @"<(\w+)[^>]*(?<!/)>").Count;
        var closeTags = Regex.Matches(content, @"</(\w+)>").Count;
        var selfClosing = Regex.Matches(content, @"<\w+[^>]*/>").Count;
        var voidElements = Regex.Matches(content, @"<(br|hr|img|input|meta|link|area|base|col|embed|param|source|track|wbr)[^>]*>", RegexOptions.IgnoreCase).Count;
        
        if (Math.Abs(openTags - closeTags - selfClosing - voidElements) > 5)
            issues.Add(new ValidationIssue("HTML005", "Potential unclosed tags detected", Severity: "warning"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "basic" or "page" => "<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n    <meta charset=\"UTF-8\">\n    <meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\">\n    <title>Page Title</title>\n</head>\n<body>\n    <h1>Hello, World!</h1>\n</body>\n</html>",
        "bootstrap" => "<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n    <meta charset=\"UTF-8\">\n    <meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\">\n    <title>Bootstrap Page</title>\n    <link href=\"https://cdn.jsdelivr.net/npm/bootstrap@5.3.0/dist/css/bootstrap.min.css\" rel=\"stylesheet\">\n</head>\n<body>\n    <div class=\"container\">\n        <h1 class=\"mt-5\">Hello, World!</h1>\n    </div>\n    <script src=\"https://cdn.jsdelivr.net/npm/bootstrap@5.3.0/dist/js/bootstrap.bundle.min.js\"></script>\n</body>\n</html>",
        _ => GetTemplate("basic")
    };

    private string? ExtractTitle(string content)
    {
        var match = Regex.Match(content, @"<title[^>]*>([^<]+)</title>", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    private List<string> ExtractHeadings(string content) =>
        Regex.Matches(content, @"<h[1-6][^>]*>([^<]+)</h[1-6]>", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractLinks(string content) =>
        Regex.Matches(content, @"href=""([^""]+)""", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractImages(string content) =>
        Regex.Matches(content, @"<img[^>]*src=""([^""]+)""[^>]*>", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractScripts(string content) =>
        Regex.Matches(content, @"<script[^>]*src=""([^""]+)""[^>]*>", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractStyles(string content) =>
        Regex.Matches(content, @"<link[^>]*href=""([^""]+\.css)""[^>]*>", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value).ToList();

    private Dictionary<string, string> ExtractMeta(string content)
    {
        var meta = new Dictionary<string, string>();
        foreach (Match match in Regex.Matches(content, @"<meta[^>]*name=""([^""]+)""[^>]*content=""([^""]+)""[^>]*>", RegexOptions.IgnoreCase))
        {
            meta[match.Groups[1].Value] = match.Groups[2].Value;
        }
        return meta;
    }

    private string StripTags(string html)
    {
        // Remove scripts and styles
        html = Regex.Replace(html, @"<script[^>]*>[\s\S]*?</script>", "", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"<style[^>]*>[\s\S]*?</style>", "", RegexOptions.IgnoreCase);
        // Remove tags
        html = Regex.Replace(html, @"<[^>]+>", " ");
        // Decode entities
        html = HttpUtility.HtmlDecode(html);
        // Clean up whitespace
        html = Regex.Replace(html, @"\s+", " ").Trim();
        return html;
    }
}

/// <summary>
/// CSS Decoder
/// </summary>
public class CssDecoder : IDecoder
{
    public string Name => "Css";
    public string[] FileExtensions => new[] { "css", "scss", "sass", "less" };
    public string Category => "Markup";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["selectors"] = ExtractSelectors(content),
            ["properties"] = ExtractProperties(content),
            ["colors"] = ExtractColors(content),
            ["imports"] = ExtractImports(content),
            ["mediaQueries"] = ExtractMediaQueries(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "CSS cannot be executed"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "CSS does not require compilation"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        var braceCount = content.Count(c => c == '{') - content.Count(c => c == '}');
        if (braceCount != 0)
            issues.Add(new ValidationIssue("CSS001", "Unbalanced braces"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => "/* Base styles */\nbody {\n    font-family: Arial, sans-serif;\n    margin: 0;\n    padding: 0;\n}\n\nh1 {\n    color: #333;\n}";

    private List<string> ExtractSelectors(string content) =>
        Regex.Matches(content, @"([^{}]+)\s*\{")
            .Select(m => m.Groups[1].Value.Trim()).ToList();

    private Dictionary<string, int> ExtractProperties(string content)
    {
        var props = new Dictionary<string, int>();
        foreach (Match match in Regex.Matches(content, @"([\w-]+)\s*:"))
        {
            var prop = match.Groups[1].Value;
            props[prop] = props.GetValueOrDefault(prop) + 1;
        }
        return props;
    }

    private List<string> ExtractColors(string content) =>
        Regex.Matches(content, @"(#[0-9A-Fa-f]{3,8}|rgb\([^)]+\)|rgba\([^)]+\)|hsl\([^)]+\))")
            .Select(m => m.Groups[1].Value).Distinct().ToList();

    private List<string> ExtractImports(string content) =>
        Regex.Matches(content, "@import\\s+['\"]([^'\"]+)['\"]")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractMediaQueries(string content) =>
        Regex.Matches(content, @"@media\s+([^{]+)")
            .Select(m => m.Groups[1].Value.Trim()).ToList();
}

/// <summary>
/// Markdown Decoder
/// </summary>
public class MarkdownDecoder : IDecoder
{
    public string Name => "Markdown";
    public string[] FileExtensions => new[] { "md", "markdown", "mdown" };
    public string Category => "Markup";
    public bool CanExecute => false;
    public bool CanCompile => true; // Compiles to HTML

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["headings"] = ExtractHeadings(content),
            ["links"] = ExtractLinks(content),
            ["images"] = ExtractImages(content),
            ["codeBlocks"] = ExtractCodeBlocks(content),
            ["lists"] = ExtractLists(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "Markdown cannot be executed"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        // Simple markdown to HTML conversion
        var html = ConvertToHtml(content);
        return Task.FromResult(new CompileResult(true, html));
    }

    public ValidationResult Validate(string content) =>
        new ValidationResult(true, new List<ValidationIssue>());

    public string GetTemplate(string name) => "# Title\n\n## Introduction\n\nThis is a paragraph with **bold** and *italic* text.\n\n- Item 1\n- Item 2\n- Item 3\n\n```csharp\nConsole.WriteLine(\"Hello, World!\");\n```\n\n[Link text](https://example.com)\n";

    private List<string> ExtractHeadings(string content) =>
        Regex.Matches(content, @"^(#{1,6})\s+(.+)$", RegexOptions.Multiline)
            .Select(m => m.Groups[2].Value).ToList();

    private List<string> ExtractLinks(string content) =>
        Regex.Matches(content, @"\[([^\]]+)\]\(([^)]+)\)")
            .Select(m => m.Groups[2].Value).ToList();

    private List<string> ExtractImages(string content) =>
        Regex.Matches(content, @"!\[([^\]]*)\]\(([^)]+)\)")
            .Select(m => m.Groups[2].Value).ToList();

    private List<string> ExtractCodeBlocks(string content) =>
        Regex.Matches(content, @"```(\w*)\n([\s\S]*?)```")
            .Select(m => m.Groups[1].Value).Where(s => !string.IsNullOrEmpty(s)).ToList();

    private int ExtractLists(string content) =>
        Regex.Matches(content, @"^[\*\-\+]\s|^\d+\.\s", RegexOptions.Multiline).Count;

    private string ConvertToHtml(string markdown)
    {
        var html = markdown;
        
        // Headers
        html = Regex.Replace(html, @"^######\s+(.+)$", "<h6>$1</h6>", RegexOptions.Multiline);
        html = Regex.Replace(html, @"^#####\s+(.+)$", "<h5>$1</h5>", RegexOptions.Multiline);
        html = Regex.Replace(html, @"^####\s+(.+)$", "<h4>$1</h4>", RegexOptions.Multiline);
        html = Regex.Replace(html, @"^###\s+(.+)$", "<h3>$1</h3>", RegexOptions.Multiline);
        html = Regex.Replace(html, @"^##\s+(.+)$", "<h2>$1</h2>", RegexOptions.Multiline);
        html = Regex.Replace(html, @"^#\s+(.+)$", "<h1>$1</h1>", RegexOptions.Multiline);
        
        // Bold and italic
        html = Regex.Replace(html, @"\*\*(.+?)\*\*", "<strong>$1</strong>");
        html = Regex.Replace(html, @"\*(.+?)\*", "<em>$1</em>");
        
        // Links
        html = Regex.Replace(html, @"\[([^\]]+)\]\(([^)]+)\)", "<a href=\"$2\">$1</a>");
        
        // Images
        html = Regex.Replace(html, @"!\[([^\]]*)\]\(([^)]+)\)", "<img src=\"$2\" alt=\"$1\">");
        
        // Code blocks
        html = Regex.Replace(html, @"```\w*\n([\s\S]*?)```", "<pre><code>$1</code></pre>");
        html = Regex.Replace(html, @"`([^`]+)`", "<code>$1</code>");
        
        // Paragraphs
        html = Regex.Replace(html, @"\n\n", "</p><p>");
        
        return $"<p>{html}</p>";
    }
}

/// <summary>
/// XML Decoder
/// </summary>
public class XmlDecoder : IDecoder
{
    public string Name => "Xml";
    public string[] FileExtensions => new[] { "xml", "xsl", "xslt", "xsd", "svg" };
    public string Category => "Markup";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        try
        {
            var doc = System.Xml.Linq.XDocument.Parse(content);
            var result = new Dictionary<string, object>
            {
                ["rootElement"] = doc.Root?.Name.LocalName ?? "",
                ["namespaces"] = doc.Root?.Attributes().Where(a => a.IsNamespaceDeclaration).Select(a => a.Value).ToList() ?? new List<string>(),
                ["elementCount"] = doc.Descendants().Count(),
                ["attributeCount"] = doc.Descendants().SelectMany(e => e.Attributes()).Count()
            };
            return Task.FromResult(new DecodeResult(true, content, null, result));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new DecodeResult(false, content, ex.Message));
        }
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "XML cannot be executed"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "XML does not require compilation"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        try
        {
            System.Xml.Linq.XDocument.Parse(content);
        }
        catch (Exception ex)
        {
            issues.Add(new ValidationIssue("XML001", ex.Message));
        }
        return new ValidationResult(issues.Count == 0, issues);
    }

    public string GetTemplate(string name) => "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<root>\n    <element attribute=\"value\">Content</element>\n</root>";
}

/// <summary>
/// LaTeX Decoder
/// </summary>
public class LatexDecoder : IDecoder
{
    public string Name => "Latex";
    public string[] FileExtensions => new[] { "tex", "latex", "ltx" };
    public string Category => "Markup";
    public bool CanExecute => false;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["documentClass"] = ExtractDocumentClass(content),
            ["packages"] = ExtractPackages(content),
            ["sections"] = ExtractSections(content),
            ["commands"] = ExtractCommands(content)
        };
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "LaTeX cannot be executed directly"));

    public async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"latex_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var texFile = Path.Combine(tempDir, "document.tex");
            await File.WriteAllTextAsync(texFile, content);
            
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "pdflatex",
                Arguments = $"-interaction=nonstopmode -output-directory=\"{tempDir}\" \"{texFile}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            
            using var process = new System.Diagnostics.Process { StartInfo = psi };
            var output = new StringBuilder();
            process.OutputDataReceived += (s, e) => { if (e.Data != null) output.AppendLine(e.Data); };
            process.Start();
            process.BeginOutputReadLine();
            process.WaitForExit(60000);
            
            var pdfPath = Path.Combine(tempDir, "document.pdf");
            byte[]? binary = File.Exists(pdfPath) ? await File.ReadAllBytesAsync(pdfPath) : null;
            
            return new CompileResult(process.ExitCode == 0, output.ToString(), Binary: binary);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        if (!content.Contains(@"\documentclass"))
            issues.Add(new ValidationIssue("TEX001", "Missing \\documentclass"));
        
        if (!content.Contains(@"\begin{document}"))
            issues.Add(new ValidationIssue("TEX002", "Missing \\begin{document}"));
        
        if (!content.Contains(@"\end{document}"))
            issues.Add(new ValidationIssue("TEX003", "Missing \\end{document}"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => "\\documentclass{article}\n\\usepackage[utf8]{inputenc}\n\n\\title{Document Title}\n\\author{Author Name}\n\\date{\\today}\n\n\\begin{document}\n\\maketitle\n\n\\section{Introduction}\nHello, World!\n\n\\end{document}";

    private string? ExtractDocumentClass(string content)
    {
        var match = Regex.Match(content, @"\\documentclass(?:\[[^\]]*\])?\{([^}]+)\}");
        return match.Success ? match.Groups[1].Value : null;
    }

    private List<string> ExtractPackages(string content) =>
        Regex.Matches(content, @"\\usepackage(?:\[[^\]]*\])?\{([^}]+)\}")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractSections(string content) =>
        Regex.Matches(content, @"\\(?:section|subsection|chapter)\{([^}]+)\}")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractCommands(string content) =>
        Regex.Matches(content, @"\\newcommand\{([^}]+)\}")
            .Select(m => m.Groups[1].Value).ToList();
}
