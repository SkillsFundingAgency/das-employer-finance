using SFA.DAS.EmployerFinance.Models.Account;
using SFA.DAS.EmployerFinance.Models.Levy;
using SFA.DAS.EmployerFinance.Models.Payments;
using SFA.DAS.EmployerFinance.Models.Transfers;
using SFA.DAS.EmployerFinance.Queries.GetAccountPaymentIds;
using SFA.DAS.EmployerFinance.Queries.GetAccounts;

namespace SFA.DAS.EmployerFinance.Data.Contracts;

public interface IDasLevyRepository
{
    Task CreateEmployerDeclarations(IEnumerable<DasDeclaration> declarations, string empRef, long accountId);
    Task<LevyPersistenceResult> PersistLevyDeclarations(
        IEnumerable<DasDeclaration> declarations,
        string empRef,
        long accountId,
        bool generateTransactions,
        CancellationToken cancellationToken = default);
    Task CreateNewPeriodEnd(PeriodEnd periodEnd);
    Task CreatePayments(IEnumerable<PaymentDetails> payments);
    Task<ISet<Guid>> GetAccountPaymentIds(long accountId);
    Task<GetAccountPaymentIdsResponse> GetAccountPaymentIdsLinq(long accountId, int pageSize, int pageNumber);
    Task<IEnumerable<long>> GetEmployerDeclarationSubmissionIds(string empRef);
    Task<DasDeclaration> GetLastSubmissionForScheme(string empRef);
    Task<DasDeclaration> GetLastPositiveNetDeclarationForScheme(string empRef);
    Task<DasDeclaration> GetLastPositiveNetDeclarationForAccount(long accountId);
    Task<IEnumerable<PeriodEnd>> GetAllPeriodEnds();
    Task<IEnumerable<AccountTransfer>> GetTransfersByPeriodEnd(long accountId, string periodEnd);
    Task<PeriodEnd> GetPeriodEndById(string periodEndId);
    Task<DasDeclaration> GetSubmissionByEmprefPayrollYearAndMonth(string empRef, string payrollYear, short payrollMonth);
    Task<DasDeclaration> GetEffectivePeriod12Declaration(string empRef, string payrollYear, DateTime yearEndAdjustmentCutOff);
    Task<decimal> ProcessDeclarations(long accountId, string empRef);
    Task ProcessPaymentData(long accountId);
    Task<int> TransferStagedToOperational(long accountId, string periodEndRef);
    Task<string> FindHistoricalProviderName(long ukprn);
    Task<List<LevyDeclarationItem>> GetAccountLevyDeclarations(long accountId);
    Task<decimal> GetLatestLevyDeclarationTotal(long accountId, string currentPayrollYear, string previousPayrollYear, int currentPayrollMonth);
    Task<List<LevyDeclarationItem>> GetAccountLevyDeclarationsByDateRange(long accountId, DateOnly fromDate, DateOnly toDate, List<string> emprefs);
    Task<List<LevyDeclarationItem>> GetAccountLevyDeclaredForPreviousMonths(long accountId, int months);
    Task<List<LevyDeclarationItem>> GetAccountLevySpentForPreviousMonths(long accountId, int months);
    Task<List<LevyDeclarationItem>> GetAccountExpiredLevyForPreviousMonths(long accountId, int months);
    Task<List<LevyDeclarationItem>> GetAccountLevyDeclarations(long accountId, string payrollYear, short payrollMonth);
    Task<List<DasEnglishFraction>> GetEnglishFractionCurrent(long accountId, string[] empRefs);
    Task<List<AccountBalance>> GetAccountBalances(List<long> accountIds);
    Task<IEnumerable<DasEnglishFraction>> GetEnglishFractionHistory(long accountId, string empRef);
    Task UpdatePaymentMetadata(PaymentDetails details);
    Task<long> UpdatePaymentMetadataStaging(Guid paymentId, PaymentMetaDataStaging updatedMetaData);
    Task<PaymentDetails> GetPaymentForPaymentDetails(Guid paymentId);
    Task<IEnumerable<PaymentDetails>> GetPaymentsWithMissingMetadata(int pageSize, int pageNumber);
    Task<GetAccountsResponse> GetAccounts(int pageSize, int pageNumber);
    Task<Account> GetAccountById(long accountId);

    Task<bool> PaymentStagingExists(Guid paymentId);
    Task<List<Api.Types.ExistingPeriod12LevyDeclarationResult>> GetExistingPeriod12LevyDeclarations(string empRef, string payrollYear, short payrollMonth);
    Task<List<string>> GetAccountPayeSchemesCurrentlyCeased(long accountId);
}
