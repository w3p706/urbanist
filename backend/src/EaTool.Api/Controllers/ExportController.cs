using EaTool.Api.Filters;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[RequireProjectAccess(ProjectAccessLevel.Read)]
[Route("api/projects/{projectId:guid}/export")]
public sealed class ExportController : ControllerBase
{
    private readonly ModelExportService _exportService;

    public ExportController(ModelExportService exportService)
    {
        _exportService = exportService;
    }

    [HttpGet]
    [Produces("application/json")]
    public async Task<IActionResult> ExportModel(Guid projectId, CancellationToken ct)
    {
        var result = await _exportService.ExportAsync(projectId, ct);
        if (result is null)
        {
            return NotFound(new { message = "Project not found." });
        }

        return File(result.JsonBytes, "application/json; charset=utf-8", result.FileName);
    }
}
