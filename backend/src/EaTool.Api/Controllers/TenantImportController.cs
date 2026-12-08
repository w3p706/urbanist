using System.Security.Claims;
using System.Text;
using EaTool.Api.Domain;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
[Route("api/admin/tenants/import")]
public sealed class TenantImportController(TenantImportService importService) : ControllerBase
{
    [HttpPost]
    [Consumes("application/json")]
    [RequestSizeLimit(200 * 1024 * 1024)]
    public async Task<IActionResult> Import(
        [FromQuery] string? missingUsersPolicy,
        [FromQuery] string? targetTenantName,
        CancellationToken ct)
    {
        var actorId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var rawJson = await reader.ReadToEndAsync(ct);

        var outcome = await importService.ImportAsync(
            rawJson,
            actorId,
            missingUsersPolicy,
            targetTenantName,
            ct);

        if (outcome.StatusCode == StatusCodes.Status201Created && outcome.Result is not null)
        {
            return StatusCode(StatusCodes.Status201Created, outcome.Result);
        }

        return StatusCode(outcome.StatusCode, outcome.Error);
    }
}
