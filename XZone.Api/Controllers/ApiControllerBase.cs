using Microsoft.AspNetCore.Mvc;

namespace XZone.Api.Controllers;

[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    protected int CurrentUserId => int.TryParse(User.FindFirst("uid")?.Value, out var id) ? id : 0;

    protected string CurrentRole => User.FindFirst("role")?.Value ?? "";

    protected ObjectResult Fail(string message, int status = 400) =>
        StatusCode(status, new { message });
}
