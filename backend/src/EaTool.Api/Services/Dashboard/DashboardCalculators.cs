using EaTool.Api.Contracts;

namespace EaTool.Api.Services.Dashboard;

public enum SuccessionGapKind
{
    Ok,
    Gap,
    Incomplete
}

/// <summary>
/// Date gap of a succession: the successor only goes live after the predecessor has been retired.
/// Port of <c>successionGap</c> in <c>frontend/src/utils/transformation.ts</c> (same cases, same results).
/// </summary>
public static class SuccessionGapCalculator
{
    public static SuccessionGapKind Compute(DateOnly? predecessorRetirement, DateOnly? successorGoLive)
    {
        if (predecessorRetirement is null || successorGoLive is null)
        {
            return SuccessionGapKind.Incomplete;
        }

        return successorGoLive.Value > predecessorRetirement.Value ? SuccessionGapKind.Gap : SuccessionGapKind.Ok;
    }

    /// <summary>Actual date before plan: an actual retirement decides the boundary.</summary>
    public static DateOnly? RetirementOf(ApplicationPortfolioItemDto app) =>
        app.ActualRetirementDate ?? app.PlannedRetirementDate;

    /// <summary>The "actual introduction date" of the portfolio is the actual go-live.</summary>
    public static DateOnly? GoLiveOf(ApplicationPortfolioItemDto app) =>
        app.ActualIntroductionDate ?? app.PlannedGoLiveDate;
}

public static class DashboardTrafficLightRules
{
    public const int GoodQualityThreshold = 85;
    public const int WarningQualityThreshold = 50;

    /// <summary>Quality traffic light: at least 85 green, 50 to 84 yellow, below 50 red, without entities none.</summary>
    public static string ForQuality(int entityCount, int averageQuality)
    {
        if (entityCount == 0)
        {
            return DashboardTrafficLights.None;
        }

        if (averageQuality >= GoodQualityThreshold)
        {
            return DashboardTrafficLights.Green;
        }

        return averageQuality >= WarningQualityThreshold ? DashboardTrafficLights.Yellow : DashboardTrafficLights.Red;
    }

    public static string ForPortfolio(int applications, int criticalIssues, int attention)
    {
        if (applications == 0)
        {
            return DashboardTrafficLights.None;
        }

        if (criticalIssues > 0)
        {
            return DashboardTrafficLights.Red;
        }

        return attention > 0 ? DashboardTrafficLights.Yellow : DashboardTrafficLights.Green;
    }

    public static string ForTransformation(int knownItems, int critical, int attention)
    {
        if (knownItems == 0)
        {
            return DashboardTrafficLights.None;
        }

        if (critical > 0)
        {
            return DashboardTrafficLights.Red;
        }

        return attention > 0 ? DashboardTrafficLights.Yellow : DashboardTrafficLights.Green;
    }

    public static string ForRisk(bool hasModel, int errors, int warnings)
    {
        if (!hasModel)
        {
            return DashboardTrafficLights.None;
        }

        if (errors > 0)
        {
            return DashboardTrafficLights.Red;
        }

        return warnings > 0 ? DashboardTrafficLights.Yellow : DashboardTrafficLights.Green;
    }
}

/// <summary>
/// Builds the <c>area/tab?query</c> drill-down hints of the dashboard. They only use query parameters the studio
/// areas already understand (plus <c>issue</c>, <c>rule</c> and <c>open=impact</c>).
/// </summary>
public static class DashboardDrilldowns
{
    private static string Build(string target, params (string Key, string? Value)[] query)
    {
        var parts = query
            .Where(q => !string.IsNullOrEmpty(q.Value))
            .Select(q => $"{q.Key}={Uri.EscapeDataString(q.Value!)}")
            .ToList();
        return parts.Count == 0 ? target : $"{target}?{string.Join('&', parts)}";
    }

    public static string PortfolioApplications(string? recommendation = null, string? flags = null, bool missing = false) =>
        Build("portfolio/applications", ("rec", recommendation), ("flags", flags), ("missing", missing ? "1" : null));

    public static string PortfolioApplication(Guid elementId) =>
        Build("portfolio/application", ("elementId", elementId.ToString("D")));

    public static string PortfolioTechnologies(bool supportRisk = false) =>
        Build("portfolio/technologies", ("support", supportRisk ? "1" : null));

    public static string OwnershipIssue(string issueCode) => Build("quality/ownership", ("issue", issueCode));

    public static string OverdueReviews() => Build("quality/ownership", ("filter", "overdue-reviews"));

    public static string Consistency(string? ruleId = null) => Build("quality/consistency", ("rule", ruleId));

    public static string Impact(Guid elementId) =>
        Build("model", ("elementId", elementId.ToString("D")), ("open", "impact"));

    public static string OverdueSyncPoints(Guid? eventElementId = null) =>
        Build("transformation/transitions", ("show", "overdue"), ("syncPointId", eventElementId?.ToString("D")));

    public static string Exceptions() => Build("transformation/exceptions");

    public static string Successions() => Build("transformation/successions");
}
