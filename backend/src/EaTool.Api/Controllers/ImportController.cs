using System.Text;
using EaTool.Api.Filters;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[RequireProjectAccess(ProjectAccessLevel.Edit)]
[Route("api/projects/{projectId:guid}/import")]
public sealed class ImportController : ControllerBase
{
    private readonly ModelImportService _importService;

    public ImportController(ModelImportService importService)
    {
        _importService = importService;
    }

    [HttpPost]
    [Consumes("application/json")]
    [RequestSizeLimit(50 * 1024 * 1024)]
    public async Task<IActionResult> ImportModel(Guid projectId, CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        if (access is null || !access.IsProjectOwnerEditor)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können einen vollständigen JSON-Import ausführen."
            });
        }

        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var rawJson = await reader.ReadToEndAsync(ct);

        var outcome = await _importService.ImportAsync(projectId, rawJson, ct);
        if (outcome.StatusCode == StatusCodes.Status200OK && outcome.Result is not null)
        {
            return Ok(outcome.Result);
        }

        return StatusCode(outcome.StatusCode, outcome.Error);
    }
}
