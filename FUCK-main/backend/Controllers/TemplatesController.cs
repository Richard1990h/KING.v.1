using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using System.Collections.Concurrent;

namespace CodeGenApi.Controllers;

[ApiController]
[Route("api/templates")]
public class TemplatesController : ControllerBase
{
    private readonly TemplateStore _templateStore;
    private readonly JobStore _jobStore;
    private readonly ArtifactStore _artifactStore;

    public TemplatesController(TemplateStore templateStore, JobStore jobStore, ArtifactStore artifactStore)
    {
        _templateStore = templateStore;
        _jobStore = jobStore;
        _artifactStore = artifactStore;
    }

    [HttpPost("/api/jobs/{jobId}/save-template")]
    public IActionResult SaveAsTemplate(string jobId, [FromBody] SaveTemplateRequest request)
    {
        var job = _jobStore.Get(jobId);
        if (job == null) return NotFound(new { detail = "Job not found" });

        var files = _artifactStore.GetAllFiles(jobId);
        if (files.Count == 0) files = job.Files ?? new Dictionary<string, string>();

        var template = new Template
        {
            Id = Guid.NewGuid().ToString(),
            Name = request.Name,
            Description = request.Description ?? "",
            Rating = Math.Clamp(request.Rating, 1, 10),
            Tags = request.Tags ?? new List<string>(),
            OriginalPrompt = job.Prompt,
            Framework = job.Framework ?? "csharp",
            Files = files,
            CreatedAt = DateTime.UtcNow
        };

        _templateStore.Add(template);

        return Ok(new
        {
            id = template.Id,
            name = template.Name,
            description = template.Description,
            rating = template.Rating,
            tags = template.Tags,
            framework = template.Framework,
            fileCount = template.Files.Count,
            createdAt = template.CreatedAt
        });
    }

    [HttpGet]
    public IActionResult ListTemplates(
        [FromQuery] string? framework = null,
        [FromQuery] string? tag = null,
        [FromQuery] int? minRating = null,
        [FromQuery] string sortBy = "rating",
        [FromQuery] int limit = 50,
        [FromQuery] int skip = 0)
    {
        var templates = _templateStore.GetAll();

        // Filter by framework
        if (!string.IsNullOrEmpty(framework))
            templates = templates.Where(t => t.Framework.Equals(framework, StringComparison.OrdinalIgnoreCase)).ToList();

        // Filter by tag
        if (!string.IsNullOrEmpty(tag))
            templates = templates.Where(t => t.Tags.Any(tg => tg.Equals(tag, StringComparison.OrdinalIgnoreCase))).ToList();

        // Filter by minimum rating
        if (minRating.HasValue)
            templates = templates.Where(t => t.Rating >= minRating.Value).ToList();

        // Sort
        templates = sortBy.ToLower() switch
        {
            "rating" => templates.OrderByDescending(t => t.Rating).ThenByDescending(t => t.CreatedAt).ToList(),
            "name" => templates.OrderBy(t => t.Name).ToList(),
            "created" => templates.OrderByDescending(t => t.CreatedAt).ToList(),
            _ => templates.OrderByDescending(t => t.Rating).ToList()
        };

        var total = templates.Count;
        templates = templates.Skip(skip).Take(limit).ToList();

        return Ok(new
        {
            templates = templates.Select(t => new
            {
                id = t.Id,
                name = t.Name,
                description = t.Description,
                rating = t.Rating,
                tags = t.Tags,
                framework = t.Framework,
                fileCount = t.Files.Count,
                createdAt = t.CreatedAt
            }),
            total,
            skip,
            limit
        });
    }

    [HttpGet("{templateId}")]
    public IActionResult GetTemplate(string templateId)
    {
        var template = _templateStore.Get(templateId);
        if (template == null) return NotFound(new { detail = "Template not found" });

        return Ok(new
        {
            id = template.Id,
            name = template.Name,
            description = template.Description,
            rating = template.Rating,
            tags = template.Tags,
            framework = template.Framework,
            originalPrompt = template.OriginalPrompt,
            files = template.Files,
            fileCount = template.Files.Count,
            createdAt = template.CreatedAt
        });
    }

    [HttpPut("{templateId}/rating")]
    public IActionResult UpdateRating(string templateId, [FromBody] UpdateRatingRequest request)
    {
        var template = _templateStore.Get(templateId);
        if (template == null) return NotFound(new { detail = "Template not found" });

        template.Rating = Math.Clamp(request.Rating, 1, 10);
        _templateStore.Update(template);

        return Ok(new
        {
            id = template.Id,
            name = template.Name,
            rating = template.Rating,
            message = "Rating updated successfully"
        });
    }

    [HttpDelete("{templateId}")]
    public IActionResult DeleteTemplate(string templateId)
    {
        var template = _templateStore.Get(templateId);
        if (template == null) return NotFound(new { detail = "Template not found" });

        _templateStore.Delete(templateId);

        return Ok(new { message = "Template deleted successfully", id = templateId });
    }

    [HttpPost("{templateId}/create-job")]
    public IActionResult CreateJobFromTemplate(string templateId)
    {
        var template = _templateStore.Get(templateId);
        if (template == null) return NotFound(new { detail = "Template not found" });

        var job = new Job
        {
            Id = Guid.NewGuid().ToString(),
            Prompt = $"[From Template: {template.Name}] {template.OriginalPrompt}",
            Framework = template.Framework,
            Status = JobStatus.Completed,
            Files = new Dictionary<string, string>(template.Files),
            BuildPassed = true,
            CreatedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow
        };

        _jobStore.Add(job);

        // Store files in artifact store
        foreach (var (path, content) in template.Files)
        {
            _artifactStore.StoreFile(job.Id, path, content);
        }

        return Ok(new
        {
            id = job.Id,
            prompt = job.Prompt,
            status = job.Status.ToString().ToLower(),
            files = job.Files,
            fileCount = job.Files.Count,
            fromTemplate = template.Name,
            createdAt = job.CreatedAt
        });
    }
}

// ============ TEMPLATE MODELS ============
public class Template
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public int Rating { get; set; } = 5;
    public List<string> Tags { get; set; } = new();
    public string OriginalPrompt { get; set; } = "";
    public string Framework { get; set; } = "csharp";
    public Dictionary<string, string> Files { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class SaveTemplateRequest
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public int Rating { get; set; } = 5;
    public List<string>? Tags { get; set; }
}

public class UpdateRatingRequest
{
    public int Rating { get; set; }
}

// ============ TEMPLATE STORE ============
public class TemplateStore
{
    private readonly ConcurrentDictionary<string, Template> _templates = new();
    private readonly string _storageDir;
    private readonly string _indexPath;

    public TemplateStore()
    {
        _storageDir = Path.Combine(Directory.GetCurrentDirectory(), "templates");
        _indexPath = Path.Combine(_storageDir, "index.json");
        Directory.CreateDirectory(_storageDir);
        LoadFromDisk();
    }

    private void LoadFromDisk()
    {
        try
        {
            if (File.Exists(_indexPath))
            {
                var json = File.ReadAllText(_indexPath);
                var templates = JsonSerializer.Deserialize<List<Template>>(json);
                if (templates != null)
                {
                    foreach (var t in templates)
                    {
                        // Load files from individual template directory
                        var templateDir = Path.Combine(_storageDir, t.Id);
                        if (Directory.Exists(templateDir))
                        {
                            var filesPath = Path.Combine(templateDir, "files.json");
                            if (File.Exists(filesPath))
                            {
                                var filesJson = File.ReadAllText(filesPath);
                                t.Files = JsonSerializer.Deserialize<Dictionary<string, string>>(filesJson) ?? new();
                            }
                        }
                        _templates[t.Id] = t;
                    }
                    Console.WriteLine($"📁 Loaded {_templates.Count} templates from disk");
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️ Failed to load templates: {ex.Message}");
        }
    }

    private void SaveToDisk()
    {
        try
        {
            // Save index (without files to keep it small)
            var index = _templates.Values.Select(t => new Template
            {
                Id = t.Id,
                Name = t.Name,
                Description = t.Description,
                Rating = t.Rating,
                Tags = t.Tags,
                OriginalPrompt = t.OriginalPrompt,
                Framework = t.Framework,
                CreatedAt = t.CreatedAt,
                Files = new() // Don't store files in index
            }).ToList();

            File.WriteAllText(_indexPath, JsonSerializer.Serialize(index, new JsonSerializerOptions { WriteIndented = true }));

            // Save each template's files separately
            foreach (var template in _templates.Values)
            {
                var templateDir = Path.Combine(_storageDir, template.Id);
                Directory.CreateDirectory(templateDir);
                var filesPath = Path.Combine(templateDir, "files.json");
                File.WriteAllText(filesPath, JsonSerializer.Serialize(template.Files, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️ Failed to save templates: {ex.Message}");
        }
    }

    public void Add(Template template)
    {
        _templates[template.Id] = template;
        SaveToDisk();
    }

    public Template? Get(string id) => _templates.TryGetValue(id, out var t) ? t : null;

    public List<Template> GetAll() => _templates.Values.ToList();

    public void Update(Template template)
    {
        _templates[template.Id] = template;
        SaveToDisk();
    }

    public void Delete(string id)
    {
        _templates.TryRemove(id, out _);
        
        // Delete template directory
        var templateDir = Path.Combine(_storageDir, id);
        if (Directory.Exists(templateDir))
        {
            try { Directory.Delete(templateDir, true); } catch { }
        }
        
        SaveToDisk();
    }

    public int Count => _templates.Count;
}
