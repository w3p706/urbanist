using System.ComponentModel;
using System.Globalization;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Governance;
using EaTool.Api.Services.Portfolio;

namespace EaTool.Api.Services.Ai;

/// <summary>AI chat / MCP tools for the data architecture (Portfolio › Daten): inventory, CRUD matrix and governance edits.</summary>
public sealed partial class AiModelChatTools
{
    private DataPortfolioService ResolveDataPortfolioService()
    {
        var access = ResolveAccessService();
        var portfolio = ResolvePortfolioService();
        var ownership = new OwnershipService(_db);
        var quality = new EntityQualityService(_db, access, portfolio, ownership, _timeProvider);
        return new DataPortfolioService(_db, access, portfolio, quality, ownership, _notifier, _timeProvider);
    }

    private static bool? ParseToolBool(string? value, out bool valid)
    {
        valid = true;
        if (value is null) return null;
        var v = value.Trim();
        if (v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("ja", StringComparison.OrdinalIgnoreCase)) return true;
        if (v.Equals("false", StringComparison.OrdinalIgnoreCase) || v.Equals("nein", StringComparison.OrdinalIgnoreCase)) return false;
        valid = false;
        return null;
    }

    private async Task<object> GetDataPortfolioAsync(
        [Description("Optionaler Suchbegriff zur Filterung nach Titel, Alias, Package oder führendem System.")] string? query = null,
        [Description("Optionaler Filter Personendaten: true = nur Datenobjekte mit Personendaten (DSG/DSGVO), false = nur ohne.")] bool? containsPersonalData = null,
        [Description("Optionaler Klassifikations-Filter: Public, Internal, Confidential, Secret oder Unassigned.")] string? classification = null,
        [Description("Optionaler Ebenen-Filter: BO (Business Object) oder DO (Data Object).")] string? level = null,
        [Description("Optional: true um nur Datenobjekte mit Pflegebedarf (fehlende Angaben) zurückzugeben.")] bool? onlyMissingData = null,
        [Description("Optional: true um nur Datenobjekte mit Konflikten (Master-Konflikt, abgelöstes führendes System, widersprüchliche Quelle) zurückzugeben.")] bool? onlyConflicts = null,
        [Description("Maximale Anzahl gelieferter Datenobjekte (Standard 100, maximal 300).")] int limit = 100,
        CancellationToken ct = default)
    {
        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        if (!access.CanRead)
        {
            return ToolError("get_data_portfolio", "read", "Kein Lesezugriff auf den Workspace.");
        }

        var portfolio = await ResolveDataPortfolioService().GetDataPortfolioAsync(_projectId, DataPortfolioAxes.Applications, access, ct);
        IEnumerable<DataObjectPortfolioItemDto> items = portfolio.Items;

        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            items = items.Where(i =>
                i.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.Alias.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.PackagePath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (i.SystemOfRecordTitle?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        if (containsPersonalData.HasValue)
        {
            items = items.Where(i => (i.ContainsPersonalData == true) == containsPersonalData.Value);
        }

        if (!string.IsNullOrWhiteSpace(classification))
        {
            var cls = classification.Trim();
            items = cls.Equals("Unassigned", StringComparison.OrdinalIgnoreCase)
                ? items.Where(i => string.IsNullOrWhiteSpace(i.Classification))
                : items.Where(i => string.Equals(i.Classification, cls, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(level))
        {
            var type = level.Trim().ToUpperInvariant() switch
            {
                "BO" => ElementTypes.ArchiMateBusinessObject,
                "DO" => ElementTypes.ArchiMateDataObject,
                _ => null
            };
            if (type is null)
            {
                return ToolError("get_data_portfolio", "read", "Ungültige Ebene. Erlaubt: BO, DO.");
            }

            items = items.Where(i => i.ElementType == type);
        }

        if (onlyMissingData == true) items = items.Where(i => i.MissingFields.Count > 0);
        if (onlyConflicts == true) items = items.Where(i => i.ConflictCodes.Count > 0);

        var list = items.ToList();
        var take = Math.Clamp(limit, 1, 300);
        RecordCall(
            "get_data_portfolio",
            "read",
            $"Datenportfolio geladen ({list.Count} von {portfolio.Items.Count} Datenobjekten)",
            true);

        return new
        {
            summary = portfolio.Summary,
            matchedCount = list.Count,
            truncated = list.Count > take,
            dataObjects = list.Take(take).Select(i => new
            {
                i.ElementId,
                i.Title,
                i.ElementType,
                i.PackagePath,
                i.IsCatalogReference,
                i.Granularity,
                i.Classification,
                i.ContainsPersonalData,
                i.IsSensitive,
                i.LegalBasis,
                i.RetentionMonths,
                i.Residency,
                i.ProtectionLevel,
                i.OwnerDisplayName,
                i.StewardDisplayName,
                systemOfRecord = i.SystemOfRecordElementId.HasValue
                    ? new { elementId = i.SystemOfRecordElementId, title = i.SystemOfRecordTitle, explicitlySet = i.SystemOfRecordIsExplicit }
                    : null,
                i.WriterCount,
                i.ReaderCount,
                i.QualityScore,
                i.QualityLevel,
                qualityIssues = i.QualityIssues.Select(q => new { q.Code, q.Severity, q.Message }),
                i.MissingFields,
                i.ConflictCodes,
                applications = i.Applications.Select(a => new { a.ElementId, a.Title, a.Flags, a.IsDerived, a.IsSystemOfRecord }),
                processes = i.Processes.Select(a => new { a.ElementId, a.Title, a.Flags, a.IsDerived }),
                realizingDataObjects = i.RealizingDataObjects.Select(r => new { r.ElementId, r.Title })
            }),
            conflicts = portfolio.Conflicts
        };
    }

    private async Task<object> GetCrudMatrixAsync(
        [Description("Achse der Matrix: 'applications' (Standard; Spalten = Application Components) oder 'processes' (Spalten = Business Process/Function/Interaction).")] string? axis = null,
        [Description("Optionale Ebene: BO (Business Object) oder DO (Data Object). Ohne Angabe beide.")] string? level = null,
        [Description("Optional: true um nur Zeilen mit Konflikten zurückzugeben.")] bool? onlyConflicts = null,
        [Description("Optionaler Filter Personendaten: true = nur Datenobjekte mit Personendaten.")] bool? containsPersonalData = null,
        CancellationToken ct = default)
    {
        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        if (!access.CanRead)
        {
            return ToolError("get_crud_matrix", "read", "Kein Lesezugriff auf den Workspace.");
        }

        if (!string.IsNullOrWhiteSpace(axis) && !DataPortfolioAxes.IsValid(axis.Trim()))
        {
            return ToolError("get_crud_matrix", "read", "Ungültige Achse. Erlaubt: applications, processes.");
        }

        var data = await ResolveDataPortfolioService().GetDataPortfolioAsync(_projectId, axis?.Trim(), access, ct);
        IEnumerable<DataObjectPortfolioItemDto> rows = data.Items;

        if (!string.IsNullOrWhiteSpace(level))
        {
            var type = level.Trim().ToUpperInvariant() switch
            {
                "BO" => ElementTypes.ArchiMateBusinessObject,
                "DO" => ElementTypes.ArchiMateDataObject,
                _ => null
            };
            if (type is null)
            {
                return ToolError("get_crud_matrix", "read", "Ungültige Ebene. Erlaubt: BO, DO.");
            }

            rows = rows.Where(r => r.ElementType == type);
        }

        if (onlyConflicts == true) rows = rows.Where(r => r.ConflictCodes.Count > 0);
        if (containsPersonalData == true) rows = rows.Where(r => r.ContainsPersonalData == true);

        var rowList = rows.ToList();
        var rowIds = rowList.Select(r => r.ElementId).ToHashSet();
        var cells = data.Cells.Where(c => rowIds.Contains(c.RowId)).ToList();
        var usedColumns = cells.Select(c => c.ColumnId).ToHashSet();

        RecordCall(
            "get_crud_matrix",
            "read",
            $"CRUD-Matrix geladen ({rowList.Count} Zeilen × {usedColumns.Count} Spalten, Achse {data.Axis})",
            true);

        return new
        {
            axis = data.Axis,
            legend = "C=Create, R=Read, U=Update, D=Delete; derived=true bei Ableitung über Funktionen/Prozesse oder realisierende Data Objects; sor=führendes System.",
            columns = data.Columns.Where(c => usedColumns.Contains(c.ElementId)),
            rows = rowList.Select(r => new
            {
                r.ElementId,
                r.Title,
                r.ElementType,
                r.Classification,
                r.ContainsPersonalData,
                systemOfRecord = r.SystemOfRecordTitle,
                r.ConflictCodes,
                cells = cells.Where(c => c.RowId == r.ElementId).Select(c => new
                {
                    columnId = c.ColumnId,
                    flags = c.EffectiveFlags,
                    derived = c.IsDerived,
                    explicitFlags = c.IsExplicit,
                    sor = c.IsSystemOfRecord,
                    relationshipIds = c.RelationshipIds
                })
            }),
            conflicts = data.Conflicts.Where(c => rowIds.Contains(c.ElementId))
        };
    }

    private async Task<object> UpdateDataGovernanceAsync(
        [Description("UUID des Datenobjekts (ArchiMate_BusinessObject oder ArchiMate_DataObject).")] string elementId,
        [Description("Optionale Granularität: CoreBusinessObject, BusinessObject, InformationObject oder 'CLEAR'.")] string? granularity = null,
        [Description("Optionale Klassifikation: Public, Internal, Confidential, Secret oder 'CLEAR'.")] string? classification = null,
        [Description("Optional: 'true'/'false' ob das Datenobjekt Personendaten (DSG/DSGVO) enthält, oder 'CLEAR'.")] string? containsPersonalData = null,
        [Description("Optional: 'true'/'false' ob besonders schützenswerte Personendaten enthalten sind, oder 'CLEAR'.")] string? isSensitive = null,
        [Description("Optionale Kategorie sensibler Daten (Freitext, max. 200 Zeichen) oder 'CLEAR'.")] string? sensitiveCategory = null,
        [Description("Optionale Rechtsgrundlage: Contract, LegalObligation, Consent, LegitimateInterest, VitalInterest, PublicTask oder 'CLEAR'.")] string? legalBasis = null,
        [Description("Optionale Aufbewahrungsfrist in Monaten (0–1200) oder 'CLEAR'.")] string? retentionMonths = null,
        [Description("Optionaler Auslöser der Aufbewahrungsfrist (z. B. 'Vertragsende') oder 'CLEAR'.")] string? retentionTrigger = null,
        [Description("Optionaler Löschmechanismus (Freitext) oder 'CLEAR'.")] string? deletionMechanism = null,
        [Description("Optionaler Datenstandort: CH, EU_EEA, Global, Other oder 'CLEAR'.")] string? residency = null,
        [Description("Optionale Vertraulichkeit: Normal, High, VeryHigh oder 'CLEAR'.")] string? confidentiality = null,
        [Description("Optionale Integrität: Normal, High, VeryHigh oder 'CLEAR'.")] string? integrity = null,
        [Description("Optionale Verfügbarkeit: Normal, High, VeryHigh oder 'CLEAR'.")] string? availability = null,
        [Description("Optionales führendes System: UUID einer ArchiMate_ApplicationComponent oder 'CLEAR'.")] string? systemOfRecordElementId = null,
        [Description("Optionale Begründung für die Historie.")] string? justification = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            RecordCall("update_data_governance", "write", "Keine Schreibberechtigung", false);
            return new { error = "Schreibzugriff ist für diese Sitzung nicht aktiviert." };
        }

        if (!Guid.TryParse(elementId?.Trim(), out var parsedElementId))
        {
            RecordCall("update_data_governance", "write", "Ungültige elementId", false);
            return new { error = $"Ungültige elementId '{elementId}'." };
        }

        var patch = new PatchDataGovernanceRequest { Justification = justification };

        static string? Text(string v) => IsClearToken(v) ? null : v.Trim();

        if (granularity is not null) { patch.GranularitySpecified = true; patch.Granularity = Text(granularity); }
        if (classification is not null) { patch.ClassificationSpecified = true; patch.Classification = Text(classification); }
        if (sensitiveCategory is not null) { patch.SensitiveCategorySpecified = true; patch.SensitiveCategory = Text(sensitiveCategory); }
        if (legalBasis is not null) { patch.LegalBasisSpecified = true; patch.LegalBasis = Text(legalBasis); }
        if (retentionTrigger is not null) { patch.RetentionTriggerSpecified = true; patch.RetentionTrigger = Text(retentionTrigger); }
        if (deletionMechanism is not null) { patch.DeletionMechanismSpecified = true; patch.DeletionMechanism = Text(deletionMechanism); }
        if (residency is not null) { patch.ResidencySpecified = true; patch.Residency = Text(residency); }
        if (confidentiality is not null) { patch.ConfidentialitySpecified = true; patch.Confidentiality = Text(confidentiality); }
        if (integrity is not null) { patch.IntegritySpecified = true; patch.Integrity = Text(integrity); }
        if (availability is not null) { patch.AvailabilitySpecified = true; patch.Availability = Text(availability); }

        foreach (var (raw, name) in new[] { (containsPersonalData, "containsPersonalData"), (isSensitive, "isSensitive") })
        {
            if (raw is null) continue;
            bool? parsed = null;
            if (!IsClearToken(raw))
            {
                parsed = ParseToolBool(raw, out var valid);
                if (!valid)
                {
                    RecordCall("update_data_governance", "write", $"Ungültige {name}", false);
                    return new { error = $"Ungültiger Wert '{raw}' für {name}. Erwartet: true, false oder CLEAR." };
                }
            }

            if (name == "containsPersonalData") { patch.ContainsPersonalDataSpecified = true; patch.ContainsPersonalData = parsed; }
            else { patch.IsSensitiveSpecified = true; patch.IsSensitive = parsed; }
        }

        if (retentionMonths is not null)
        {
            patch.RetentionMonthsSpecified = true;
            if (IsClearToken(retentionMonths))
            {
                patch.RetentionMonths = null;
            }
            else if (int.TryParse(retentionMonths.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var months))
            {
                patch.RetentionMonths = months;
            }
            else
            {
                RecordCall("update_data_governance", "write", "Ungültige retentionMonths", false);
                return new { error = $"Ungültige retentionMonths '{retentionMonths}'. Erwartet wird eine ganze Zahl oder 'CLEAR'." };
            }
        }

        if (systemOfRecordElementId is not null)
        {
            patch.SystemOfRecordElementIdSpecified = true;
            if (IsClearToken(systemOfRecordElementId))
            {
                patch.SystemOfRecordElementId = null;
            }
            else if (Guid.TryParse(systemOfRecordElementId.Trim(), out var sorId))
            {
                patch.SystemOfRecordElementId = sorId;
            }
            else
            {
                RecordCall("update_data_governance", "write", "Ungültige systemOfRecordElementId", false);
                return new { error = $"Ungültige systemOfRecordElementId '{systemOfRecordElementId}'." };
            }
        }

        if (!patch.HasAnyField)
        {
            RecordCall("update_data_governance", "write", "Keine Änderungen angegeben", false);
            return new { error = "Bitte gib mindestens ein Feld an." };
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var displayName = await ResolveCurrentUserDisplayNameAsync(ct);
        var result = await ResolveDataPortfolioService().PatchDataGovernanceAsync(
            _projectId, parsedElementId, _userId, displayName, patch, access, ct);

        if (!result.IsSuccess)
        {
            RecordCall("update_data_governance", "write", result.ErrorMessage ?? "Datenangaben-Update fehlgeschlagen", false);
            return new { error = result.ErrorMessage };
        }

        var item = result.Value!;
        RecordCall(
            "update_data_governance",
            "write",
            $"Datenangaben für „{item.Title}“ aktualisiert",
            true,
            targetType: "Element",
            targetId: item.ElementId,
            targetLabel: item.Title);

        return new
        {
            updated = true,
            item.ElementId,
            item.Title,
            item.Classification,
            item.ContainsPersonalData,
            item.LegalBasis,
            item.RetentionMonths,
            item.Residency,
            item.ProtectionLevel,
            systemOfRecord = item.SystemOfRecordTitle,
            item.QualityScore,
            item.MissingFields,
            item.ConflictCodes
        };
    }
}
