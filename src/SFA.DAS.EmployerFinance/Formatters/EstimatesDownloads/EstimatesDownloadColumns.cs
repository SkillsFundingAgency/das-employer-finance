using System.Globalization;
using SFA.DAS.EmployerFinance.Models.Estimates;

namespace SFA.DAS.EmployerFinance.Formatters.EstimatesDownloads;

public static class EstimatesDownloadColumns
{
    private const string NumberFormat = "0.00";

    private static readonly CultureInfo Culture = new("en-GB");

    public const string Disclaimer = "Important: This report contains estimated payments and costs based on your current learner and funding data. The figures are not final and may change due to learner or funding updates, including breaks in learning and withdrawals.";

    public static string[] GetHeaders() =>
    [
        "Month", "Levy balance start of month", "Learner costs",
        "Completion payments", "Transfer costs",
        "Your contribution", "Government contribution",
        "Levy in", "Expired levy", "Levy balance end of month"
    ];

    public static string[] GetValues(EstimatesDownloadLine estimate) =>
    [
        estimate.Month.ToString("MMM-yy", CultureInfo.InvariantCulture),
        Format(estimate.LevyBalanceStartOfMonth),
        Format(estimate.LearnerCosts),
        Format(estimate.CompletionPayments),
        Format(estimate.TransferCosts),
        Format(estimate.CoInvestmentCosts ?? 0m), 
        Format(estimate.DfeCoInvestmentCost ?? 0m),
        Format(estimate.LevyIn),
        Format(estimate.ExpiredLevy),
        Format(estimate.LevyBalanceEndOfMonth)
    ];

    public static object[] GetCellValues(EstimatesDownloadLine estimate) =>
    [
        estimate.Month.ToDateTime(TimeOnly.MinValue),
        estimate.LevyBalanceStartOfMonth,
        estimate.LearnerCosts,
        estimate.CompletionPayments,
        estimate.TransferCosts,
        estimate.CoInvestmentCosts ?? 0m, estimate.DfeCoInvestmentCost ?? 0m,
        estimate.LevyIn,
        estimate.ExpiredLevy,
        estimate.LevyBalanceEndOfMonth
    ];

    private static string Format(decimal value) => value.ToString(NumberFormat, Culture);
}