using SFA.DAS.EmployerFinance.Models.Transaction;
using SFA.DAS.EmployerFinance.Models.Transfers;
using SFA.DAS.EmployerFinance.Data.Contracts;
using SFA.DAS.EmployerFinance.Extensions;
using SFA.DAS.EmployerFinance.Services.Contracts;
using SFA.DAS.EmployerFinance.Interfaces;

namespace SFA.DAS.EmployerFinance.Services;

public class DasLevyService(
    ITransactionRepository transactionRepository,
    IHmrcDateService hmrcDateService,
    IDasLevyRepository dasLevyRepository,
    ICurrentDateTime currentDateTime)
    : IDasLevyService
{
    public Task<decimal> GetAccountBalance(long accountId)
    {
        return transactionRepository.GetAccountBalance(accountId);
    }

    public Task<TransactionLine[]> GetAccountTransactionsByDateRange(long accountId, DateTime fromDate, DateTime toDate)
    {
        return transactionRepository.GetAccountTransactionsByDateRange(accountId, fromDate, toDate);
    }

    public async Task<T[]> GetAccountProviderPaymentsByDateRange<T>(long accountId, long ukprn, DateTime fromDate,
        DateTime toDate) where T : TransactionLine
    {
        var transactions = await transactionRepository.GetAccountTransactionByProviderAndDateRange(
            accountId,
            ukprn,
            fromDate,
            toDate);

        var result = transactions.OfType<T>().ToArray();

        EnsureAllPayrollDatesAreSet(result);

        return result;
    }

    public async Task<T[]> GetAccountCoursePaymentsByDateRange<T>(long accountId, long ukprn, string courseName,
        int? courseLevel, int? pathwayCode, DateTime fromDate,
        DateTime toDate) where T : TransactionLine
    {
        var transactions = await transactionRepository.GetAccountCoursePaymentsByDateRange(
            accountId,
            ukprn,
            courseName,
            courseLevel,
            pathwayCode,
            fromDate,
            toDate);

        var result = transactions.OfType<T>().ToArray();

        EnsureAllPayrollDatesAreSet(result);

        return result;
    }

    public Task<string> GetProviderName(long ukprn, long accountId, string periodEnd)
    {
        return transactionRepository.GetProviderName(ukprn, accountId, periodEnd);
    }

    public Task<Dictionary<long, TransferSenderInfo>> GetTransferSenderAccountNames(long accountId, string periodEnd)
    {
        return transactionRepository.GetTransferSenderAccountNames(accountId, periodEnd);
    }

    public Task<int> GetPreviousAccountTransaction(long accountId, DateTime fromDate)
    {
        return transactionRepository.GetPreviousTransactionsCount(accountId, fromDate);
    }

    public async Task<T[]> GetAccountLevyTransactionsByDateRange<T>(long accountId, DateTime fromDate,
        DateTime toDate) where T : TransactionLine
    {
        var transactions = await transactionRepository.GetAccountLevyTransactionsByDateRange(
            accountId,
            fromDate,
            toDate);

        var result = transactions.OfType<T>().ToArray();

        EnsureAllPayrollDatesAreSet(result);

        return result;
    }

    private void EnsureAllPayrollDatesAreSet<T>(IEnumerable<T> transactions) where T : TransactionLine
    {
        foreach (var transaction in transactions)
        {
            if (!string.IsNullOrEmpty(transaction.PayrollYear) && transaction.PayrollMonth != 0)
            {
                transaction.PayrollDate =
                    hmrcDateService.GetDateFromPayrollYearMonth(transaction.PayrollYear, transaction.PayrollMonth);
            }
        }
    }

    public Task<decimal> GetTotalSpendForLastYear(long accountId)
    {
        return transactionRepository.GetTotalSpendForLastYear(accountId);
    }

    public Task<decimal> GetLatestLevyDeclaration(long accountId)
    {
        var now = currentDateTime.Now;
        var (currentPayrollYear, currentPayrollMonth) = GetPayrollYearAndMonthForLastMonth(now);
        var previousPayrollYear = now.AddYears(-1).ToPayrollYearString();

        return dasLevyRepository.GetLatestLevyDeclarationTotal(
            accountId,
            currentPayrollYear,
            previousPayrollYear,
            currentPayrollMonth);
    }

    private static (string, int) GetPayrollYearAndMonthForLastMonth(DateTime currentDate)
    {
        var currentMonth = currentDate.Month;
        var payrollMonth = currentMonth >= 4 ? currentMonth - 3 : currentMonth + 9;

        return (currentDate.ToPayrollYearString(), payrollMonth);
    }
    public Task<TransactionLine[]> GetExistingTransactionLines(long accountId, string periodEnd, int transactionType)
    {
        return transactionRepository.GetExistingTransactionLines(accountId, periodEnd, transactionType);
    }
}