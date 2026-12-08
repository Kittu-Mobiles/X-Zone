using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using XZone.Api.Services;

namespace XZone.Api.Controllers;

/// <summary>
/// Xyra, the AI voice assistant, at https://&lt;api&gt;/xyra/ (served by this API; see <see cref="Xyra"/>).
/// Public: the assistant page (shown in an iframe by the button) and the button script widget.js, which the X-Zone
/// website loads on every screen. Everything else needs a signed-in X-Zone user (the page sends the user's token).
/// </summary>
[ApiExplorerSettings(IgnoreApi = true)]
public class XyraController : ApiControllerBase
{
    private readonly Xyra _xyra;
    private readonly IConfiguration _config;

    public XyraController(Xyra xyra, IConfiguration config)
    {
        _xyra = xyra;
        _config = config;
    }

    private void NoStore() => Response.Headers.CacheControl = "no-store"; // a refresh always gets the latest page and script

    private ContentResult FileText(string name, string type, Func<string, string> fill)
    {
        NoStore();
        var path = Path.Combine(_xyra.Folder, name);
        return System.IO.File.Exists(path)
            ? Content(fill(System.IO.File.ReadAllText(path)), type)
            : new ContentResult { StatusCode = 503, Content = $"/* {name} is missing: the assistant folder was not deployed next to the API */", ContentType = type };
    }

    [AllowAnonymous]
    [HttpGet("xyra")] // also /xyra/
    public IActionResult Page()
    {
        if (!Request.Path.Value!.EndsWith('/')) return Redirect(Request.PathBase + "/xyra/" + Request.QueryString); // the page uses relative links
        // Only X-Zone itself (and local development) may show the assistant in a frame.
        var app = Uri.TryCreate(_config["Zia:AppUrl"], UriKind.Absolute, out var u) ? " " + u.GetLeftPart(UriPartial.Authority) : "";
        Response.Headers.ContentSecurityPolicy = $"frame-ancestors 'self' http://localhost:* http://127.0.0.1:*{app}";
        return FileText("index.html", "text/html; charset=utf-8", s => s.Replace("{{ASSISTANT}}", Xyra.Name));
    }

    /// <summary>The floating button. Switched off in Admin > Integrations: the script does nothing, so no button.</summary>
    [AllowAnonymous]
    [HttpGet("xyra/widget.js")]
    public async Task<IActionResult> Widget()
    {
        const string js = "text/javascript; charset=utf-8";
        if (!(await _xyra.KeysAsync()).Enabled) { NoStore(); return Content($"/* {Xyra.Name} is switched off */", js); }
        return FileText("widget.js", js, s => s.Replace("{{ASSISTANT}}", Xyra.Name));
    }

    [Authorize]
    [HttpGet("xyra/token")]
    public Task<IActionResult> Token(string? handle, CancellationToken ct) => Run(async () => await _xyra.TokenAsync(handle, ct));

    public record ChatRequest(List<Xyra.ChatLine>? History);

    [Authorize]
    [HttpPost("xyra/chat")]
    public Task<IActionResult> Chat(ChatRequest req, CancellationToken ct) => Run(async () =>
    {
        var (reply, pay) = await _xyra.ChatAsync(req.History ?? new(), User, ct);
        return new { reply, pay }; // pay: the app's payment page for a booking Xyra just made
    });

    [Authorize]
    [HttpGet("xyra/usage")]
    public IActionResult Usage() { NoStore(); return Ok(_xyra.UsageBars()); }

    /// <summary>The page reports each Gemini Live usageMetadata (one per reply).</summary>
    [Authorize]
    [HttpPost("xyra/usage")]
    public IActionResult Report([FromBody] JsonObject m)
    {
        _xyra.Record((double?)m["totalTokenCount"] ?? 0, Xyra.Cost(m));
        return Ok(new { over = _xyra.OverLimit() });
    }

    [Authorize]
    [HttpGet("xyra/events")]
    public IActionResult Events(int since = -1) { NoStore(); return Ok(_xyra.Events(since)); }

    /// <summary>
    /// Functions the voice model calls (search, find courts, slots, price, book, my bookings); the page forwards each
    /// call here and they run as the signed-in user. The answer is plain text for the model; after a booking the
    /// header X-Xyra-Pay names the app's payment page, which the page shows as a "Pay now" button.
    /// </summary>
    [Authorize]
    [HttpPost("xyra/tool/{name}")]
    public async Task<IActionResult> Tool(string name, [FromBody] JsonObject? args)
    {
        var (result, pay) = await _xyra.RunToolAsync(name, args ?? new JsonObject(), User);
        if (pay != null) Response.Headers["X-Xyra-Pay"] = pay;
        return Content(result, "text/plain; charset=utf-8");
    }

    private async Task<IActionResult> Run(Func<Task<object>> work)
    {
        NoStore();
        try { return Ok(await work()); }
        catch (Xyra.XyraException e) { return StatusCode(500, new { error = e.Message }); }
        catch (HttpRequestException e) { return StatusCode(500, new { error = "Could not reach Google Gemini: " + e.Message }); }
    }
}
