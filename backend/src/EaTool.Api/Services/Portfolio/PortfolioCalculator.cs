using System.Text.RegularExpressions;
using EaTool.Api.Domain;

namespace EaTool.Api.Services.Portfolio;

public sealed record PortfolioDimensionCalculation(
    decimal? BusinessScore,
    decimal? TechnicalScore,
    int RatedBusinessCount,
    int TotalBusinessCount,
    int RatedTechnicalCount,
    int TotalTechnicalCount,
    string AutoRecommendation);

/// <summary>
/// Deterministic, exact base-10 calculator for Application Portfolio Assessment.
/// Matches the normative specification:
/// - 5-point scale (1..5), higher = better fit
/// - Unrated criteria are excluded (never counted as 0)
/// - Criteria with weight 0 do not contribute; if no rated criterion with positive weight exists, the dimension is unrated (null)
/// - Unrounded weighted arithmetic mean is compared against configurable dimension thresholds (&gt;= threshold =&gt; high, &lt; threshold =&gt; low)
/// </summary>
public static partial class PortfolioCalculator
{
    [GeneratedRegex("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled)]
    private static partial Regex HexColorRegex();

    public static bool IsValidHexColor(string? color) =>
        !string.IsNullOrWhiteSpace(color) && HexColorRegex().IsMatch(color.Trim());

    public static PortfolioDimensionCalculation Calculate(
        IReadOnlyList<PortfolioCriterion> criteria,
        IReadOnlyDictionary<Guid, int> scoresByCriterionId,
        decimal businessThreshold,
        decimal technicalThreshold)
    {
        var businessCriteria = criteria.Where(c => c.Dimension == PortfolioDimensions.Business).ToList();
        var technicalCriteria = criteria.Where(c => c.Dimension == PortfolioDimensions.Technical).ToList();

        var (businessScore, ratedBusiness) = CalculateDimensionScore(businessCriteria, scoresByCriterionId);
        var (technicalScore, ratedTechnical) = CalculateDimensionScore(technicalCriteria, scoresByCriterionId);

        var autoRecommendation = Classify(businessScore, technicalScore, businessThreshold, technicalThreshold);

        return new PortfolioDimensionCalculation(
            BusinessScore: businessScore,
            TechnicalScore: technicalScore,
            RatedBusinessCount: ratedBusiness,
            TotalBusinessCount: businessCriteria.Count,
            RatedTechnicalCount: ratedTechnical,
            TotalTechnicalCount: technicalCriteria.Count,
            AutoRecommendation: autoRecommendation);
    }

    public static (decimal? Score, int RatedCount) CalculateDimensionScore(
        IEnumerable<PortfolioCriterion> dimensionCriteria,
        IReadOnlyDictionary<Guid, int> scoresByCriterionId)
    {
        decimal weightedSum = 0m;
        decimal totalWeight = 0m;
        var ratedCount = 0;

        foreach (var criterion in dimensionCriteria)
        {
            if (!scoresByCriterionId.TryGetValue(criterion.Id, out var rawScore))
            {
                continue;
            }

            if (rawScore < 1 || rawScore > 5)
            {
                continue;
            }

            ratedCount++;

            if (criterion.Weight <= 0m)
            {
                continue;
            }

            weightedSum += criterion.Weight * rawScore;
            totalWeight += criterion.Weight;
        }

        if (totalWeight <= 0m)
        {
            return (null, ratedCount);
        }

        return (weightedSum / totalWeight, ratedCount);
    }

    public static string Classify(
        decimal? businessScore,
        decimal? technicalScore,
        decimal businessThreshold,
        decimal technicalThreshold)
    {
        if (!businessScore.HasValue || !technicalScore.HasValue)
        {
            return PortfolioRecommendations.Unclassified;
        }

        var isBusinessHigh = businessScore.Value >= businessThreshold;
        var isTechnicalHigh = technicalScore.Value >= technicalThreshold;

        return (isBusinessHigh, isTechnicalHigh) switch
        {
            (true, true) => PortfolioRecommendations.Invest,
            (true, false) => PortfolioRecommendations.Migrate,
            (false, true) => PortfolioRecommendations.Sustain,
            (false, false) => PortfolioRecommendations.Retire
        };
    }

    public static (DateTime? NextReviewDueAt, bool IsReviewDue) ComputeReviewStatus(
        DateTime? lastAssessedAt,
        int? reviewIntervalMonths,
        DateTime utcNow)
    {
        if (!reviewIntervalMonths.HasValue || reviewIntervalMonths.Value <= 0 || !lastAssessedAt.HasValue)
        {
            return (null, false);
        }

        var dueAt = lastAssessedAt.Value.AddMonths(reviewIntervalMonths.Value);
        return (dueAt, utcNow >= dueAt);
    }
}
