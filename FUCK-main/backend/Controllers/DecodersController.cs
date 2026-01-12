using Microsoft.AspNetCore.Mvc;
using CodeGenApi.Decoders;

namespace CodeGenApi.Controllers;

[ApiController]
[Route("api/decoders")]
public class DecodersController : ControllerBase
{
    private readonly DecoderRegistry _registry;

    public DecodersController()
    {
        _registry = new DecoderRegistry();
    }

    /// <summary>
    /// List all available decoders
    /// </summary>
    [HttpGet]
    public IActionResult ListDecoders()
    {
        var decoders = _registry.GetAll().Select(d => new
        {
            name = d.Name,
            extensions = d.FileExtensions,
            category = d.Category,
            canExecute = d.CanExecute,
            canCompile = d.CanCompile
        }).GroupBy(d => d.category);
        
        return Ok(new { decoders });
    }

    /// <summary>
    /// Get decoder by name
    /// </summary>
    [HttpGet("{name}")]
    public IActionResult GetDecoder(string name)
    {
        var decoder = _registry.GetByName(name);
        if (decoder == null)
            return NotFound(new { error = $"Decoder '{name}' not found" });
        
        return Ok(new
        {
            name = decoder.Name,
            extensions = decoder.FileExtensions,
            category = decoder.Category,
            canExecute = decoder.CanExecute,
            canCompile = decoder.CanCompile,
            templates = new[] { "main", "class", "module" }.ToDictionary(t => t, t => decoder.GetTemplate(t))
        });
    }

    /// <summary>
    /// Detect language from content
    /// </summary>
    [HttpPost("detect")]
    public IActionResult DetectLanguage([FromBody] DetectRequest request)
    {
        var language = _registry.DetectLanguage(request.Content);
        var decoder = _registry.GetByName(language);
        
        return Ok(new
        {
            detected = language,
            confidence = decoder != null ? "high" : "low",
            decoder = decoder != null ? new
            {
                name = decoder.Name,
                category = decoder.Category
            } : null
        });
    }

    /// <summary>
    /// Decode content
    /// </summary>
    [HttpPost("{name}/decode")]
    public async Task<IActionResult> Decode(string name, [FromBody] DecodeRequest request)
    {
        var decoder = _registry.GetByName(name);
        if (decoder == null)
            return NotFound(new { error = $"Decoder '{name}' not found" });
        
        var options = new DecodeOptions
        {
            TargetFormat = request.TargetFormat,
            Pretty = request.Pretty
        };
        
        var result = await decoder.DecodeAsync(request.Content, options);
        return Ok(result);
    }

    /// <summary>
    /// Validate content
    /// </summary>
    [HttpPost("{name}/validate")]
    public IActionResult Validate(string name, [FromBody] ValidateRequest request)
    {
        var decoder = _registry.GetByName(name);
        if (decoder == null)
            return NotFound(new { error = $"Decoder '{name}' not found" });
        
        var result = decoder.Validate(request.Content);
        return Ok(result);
    }

    /// <summary>
    /// Execute content (if supported)
    /// </summary>
    [HttpPost("{name}/execute")]
    public async Task<IActionResult> Execute(string name, [FromBody] ExecuteRequest request)
    {
        var decoder = _registry.GetByName(name);
        if (decoder == null)
            return NotFound(new { error = $"Decoder '{name}' not found" });
        
        if (!decoder.CanExecute)
            return BadRequest(new { error = $"Decoder '{name}' does not support execution" });
        
        var options = new ExecuteOptions
        {
            TimeoutSeconds = request.TimeoutSeconds,
            Input = request.Input,
            Arguments = request.Arguments
        };
        
        var result = await decoder.ExecuteAsync(request.Content, options);
        return Ok(result);
    }

    /// <summary>
    /// Compile content (if supported)
    /// </summary>
    [HttpPost("{name}/compile")]
    public async Task<IActionResult> Compile(string name, [FromBody] CompileRequest request)
    {
        var decoder = _registry.GetByName(name);
        if (decoder == null)
            return NotFound(new { error = $"Decoder '{name}' not found" });
        
        if (!decoder.CanCompile)
            return BadRequest(new { error = $"Decoder '{name}' does not support compilation" });
        
        var options = new CompileOptions
        {
            Configuration = request.Configuration ?? "Release",
            Optimize = request.Optimize
        };
        
        var result = await decoder.CompileAsync(request.Content, options);
        return Ok(new
        {
            success = result.Success,
            output = result.Output,
            error = result.Error,
            messages = result.Messages
        });
    }

    /// <summary>
    /// Get template for a decoder
    /// </summary>
    [HttpGet("{name}/template/{templateName}")]
    public IActionResult GetTemplate(string name, string templateName)
    {
        var decoder = _registry.GetByName(name);
        if (decoder == null)
            return NotFound(new { error = $"Decoder '{name}' not found" });
        
        var template = decoder.GetTemplate(templateName);
        return Ok(new { template });
    }
}

public record DetectRequest(string Content);
public record DecodeRequest(string Content, string? TargetFormat = null, bool Pretty = true);
public record ValidateRequest(string Content);
public record ExecuteRequest(string Content, int TimeoutSeconds = 30, string? Input = null, string[]? Arguments = null);
public record CompileRequest(string Content, string? Configuration = null, bool Optimize = true);
