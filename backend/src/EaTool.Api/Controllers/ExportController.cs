using System.Globalization;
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
    private readonly ViewExportService _viewExportService;
    private readonly ArchiMateExchangeExportService _archiMateExportService;

    public ExportController(
        ModelExportService exportService,
        ViewExportService viewExportService,
        ArchiMateExchangeExportService archiMateExportService)
    {
        _exportService = exportService;
        _viewExportService = viewExportService;
        _archiMateExportService = archiMateExportService;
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

    [HttpGet("~/api/projects/{projectId:guid}/views/{viewId:guid}/export")]
    [Produces("application/json")]
    public async Task<IActionResult> ExportViewJson(Guid projectId, Guid viewId, CancellationToken ct)
    {
        var result = await _viewExportService.ExportAsync(projectId, viewId, ct);
        if (result is null)
        {
            return NotFound(new { message = "Workspace oder View nicht gefunden." });
        }

        return File(result.JsonBytes, "application/json; charset=utf-8", result.FileName);
    }

    [HttpGet("archimate")]
    public async Task<IActionResult> ExportProjectArchiMate(Guid projectId, CancellationToken ct)
    {
        var outcome = await _archiMateExportService.ExportProjectAsync(projectId, ct);
        return ToArchiMateFileResult(outcome);
    }

    [HttpGet("~/api/projects/{projectId:guid}/views/{viewId:guid}/export/archimate")]
    public async Task<IActionResult> ExportViewArchiMate(Guid projectId, Guid viewId, CancellationToken ct)
    {
        var outcome = await _archiMateExportService.ExportViewAsync(projectId, viewId, ct);
        return ToArchiMateFileResult(outcome);
    }

    private IActionResult ToArchiMateFileResult(ArchiMateExportOutcome outcome)
    {
        if (!outcome.Found)
        {
            return NotFound(new { message = "Workspace oder View nicht gefunden." });
        }

        if (!outcome.HasContent || outcome.Result is null)
        {
            return BadRequest(new { message = outcome.ErrorMessage ?? "Keine ArchiMate-Elemente für den XML-Export vorhanden." });
        }

        var res = outcome.Result;
        Response.Headers["X-Export-Skipped-Elements"] = res.SkippedElements.ToString(CultureInfo.InvariantCulture);
        Response.Headers["X-Export-Skipped-Relationships"] = res.SkippedRelationships.ToString(CultureInfo.InvariantCulture);
        Response.Headers["X-Export-Skipped-Views"] = res.SkippedViews.ToString(CultureInfo.InvariantCulture);
        return File(res.XmlBytes, "application/xml; charset=utf-8", res.FileName);
    }
}
