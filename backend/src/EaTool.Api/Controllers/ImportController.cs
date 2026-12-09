using System.Security.Claims;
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
    private readonly ViewImportService _viewImportService;
    private readonly ArchiMateExchangeImportService _archiMateImportService;

    public ImportController(
        ModelImportService importService,
        ViewImportService viewImportService,
        ArchiMateExchangeImportService archiMateImportService)
    {
        _importService = importService;
        _viewImportService = viewImportService;
        _archiMateImportService = archiMateImportService;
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

        var outcome = await _importService.ImportAsync(projectId, rawJson, ct,
            Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ? userId : null,
            User.HasClaim("isSuperAdmin", "true"));
        if (outcome.StatusCode == StatusCodes.Status200OK && outcome.Result is not null)
        {
            return Ok(outcome.Result);
        }

        return StatusCode(outcome.StatusCode, outcome.Error);
    }

    [HttpPost("archimate")]
    [Consumes("application/xml", "text/xml")]
    [RequestSizeLimit(50 * 1024 * 1024)]
    public async Task<IActionResult> ImportArchiMate(
        Guid projectId,
        [FromQuery] string? mode,
        [FromQuery] string? conflictPolicy,
        [FromQuery] bool strict = false,
        [FromQuery] bool dryRun = false,
        CancellationToken ct = default)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        if (access is null || !access.IsProjectOwnerEditor)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können einen ArchiMate-XML-Import ausführen."
            });
        }

        Guid? currentUserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedUserId)
            ? parsedUserId
            : null;

        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var rawXml = await reader.ReadToEndAsync(ct);

        var outcome = await _archiMateImportService.ImportToWorkspaceAsync(
            projectId,
            rawXml,
            mode,
            conflictPolicy,
            strict,
            dryRun,
            access,
            currentUserId,
            ct);

        if (outcome.StatusCode == StatusCodes.Status200OK && outcome.Result is not null)
        {
            return Ok(outcome.Result);
        }

        return StatusCode(outcome.StatusCode, outcome.Error);
    }

    [HttpPost("~/api/projects/{projectId:guid}/views/import")]
    [Consumes("application/json")]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<IActionResult> ImportView(
        Guid projectId,
        [FromQuery] Guid targetPackageId,
        [FromQuery] string? viewName,
        [FromQuery] string? elementMatchMode,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        if (access is null || !access.CanEdit)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Zum Importieren einer View ist die Rolle Bearbeiten erforderlich."
            });
        }

        Guid? currentUserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedUserId)
            ? parsedUserId
            : null;

        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var rawJson = await reader.ReadToEndAsync(ct);

        var outcome = await _viewImportService.ImportAsync(
            projectId,
            targetPackageId,
            rawJson,
            viewName,
            elementMatchMode,
            access,
            currentUserId,
            ct,
            User.HasClaim("isSuperAdmin", "true"));

        if (outcome.StatusCode == StatusCodes.Status201Created && outcome.Result is not null)
        {
            return StatusCode(StatusCodes.Status201Created, outcome.Result);
        }

        return StatusCode(outcome.StatusCode, outcome.Error);
    }
}
