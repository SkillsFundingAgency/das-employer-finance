using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.EntityFrameworkCore.Storage;
using SFA.DAS.EmployerFinance.Configuration;
using SFA.DAS.EmployerFinance.Data.Contracts;
using SFA.DAS.EmployerFinance.Extensions;
using SFA.DAS.EmployerFinance.Interfaces;
using SFA.DAS.EmployerFinance.Models.Account;
using SFA.DAS.EmployerFinance.Models.Levy;
using SFA.DAS.EmployerFinance.Models.Payments;
using SFA.DAS.EmployerFinance.Models.Transfers;
using SFA.DAS.EmployerFinance.Queries.GetAccountPaymentIds;
using SFA.DAS.EmployerFinance.Queries.GetAccounts;

namespace SFA.DAS.EmployerFinance.Data;

[ExcludeFromCodeCoverage]
public class DasLevyRepository(
    EmployerFinanceConfiguration configuration,
    Lazy<EmployerFinanceDbContext> db,
    ICurrentDateTime currentDateTime)
    : IDasLevyRepository
{
    public async Task<PaymentDetails> GetPaymentForPaymentDetails(Guid paymentId)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@paymentId", paymentId, DbType.Guid);

        return await db.Value.Database
            .GetDbConnection()
            .QuerySingleOrDefaultAsync<PaymentDetails>(
                sql: "[employer_financial].[GetPaymentForPaymentDetails]",
                param: parameters,
                transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
                commandType: CommandType.StoredProcedure);
    }

    public async Task<IEnumerable<PaymentDetails>> GetPaymentsWithMissingMetadata(int pageSize, int pageNumber)
    {
        var parameters = new DynamicParameters();
        parameters.Add("@PageSize", pageSize, DbType.Int32);
        parameters.Add("@PageNumber", pageNumber, DbType.Int32);

        return await db.Value.Database
            .GetDbConnection()
            .QueryAsync<PaymentDetails>(
                sql: "[employer_financial].[GetPaymentsWithMissingMetadata]",
                param: parameters,
                transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
                commandType: CommandType.StoredProcedure,
                commandTimeout: 120);
    }

    public async Task CreateEmployerDeclarations(IEnumerable<DasDeclaration> declarations, string empRef, long accountId)
    {
        await CreateEmployerDeclarations(
            declarations,
            empRef,
            accountId,
            db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            CancellationToken.None);
    }

    public async Task<LevyPersistenceResult> PersistLevyDeclarations(
        IEnumerable<DasDeclaration> declarations,
        string empRef,
        long accountId,
        bool generateTransactions,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Value.Database.BeginTransactionAsync(cancellationToken);
        var dbTransaction = transaction.GetDbTransaction();

        var declarationsPersisted = await CreateEmployerDeclarations(
            declarations,
            empRef,
            accountId,
            dbTransaction,
            cancellationToken);

        var result = new LevyPersistenceResult
        {
            DeclarationsPersisted = declarationsPersisted
        };

        if (generateTransactions)
        {
            var parameters = CreateProcessDeclarationsParameters(accountId, empRef);
            parameters.Add("@TransactionsCreated", dbType: DbType.Int32, direction: ParameterDirection.Output);

            result.LevyTransactionValue = await db.Value.Database.GetDbConnection().QuerySingleAsync<decimal>(
                new CommandDefinition(
                    "[employer_financial].[ProcessDeclarationsTransactions]",
                    parameters,
                    dbTransaction,
                    commandTimeout: 120,
                    commandType: CommandType.StoredProcedure,
                    cancellationToken: cancellationToken));
            result.TransactionsCreated = parameters.Get<int>("@TransactionsCreated");
        }

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private async Task<int> CreateEmployerDeclarations(
        IEnumerable<DasDeclaration> declarations,
        string empRef,
        long accountId,
        IDbTransaction? transaction,
        CancellationToken cancellationToken)
    {
        var declarationsPersisted = 0;

        foreach (var dasDeclaration in declarations.OrderBy(
                     declaration => long.Parse(declaration.Id, CultureInfo.InvariantCulture)))
        {
            var parameters = new DynamicParameters();

            parameters.Add("@LevyDueYtd", dasDeclaration.LevyDueYtd, DbType.Decimal);
            parameters.Add("@LevyAllowanceForYear", dasDeclaration.LevyAllowanceForFullYear, DbType.Decimal);
            parameters.Add("@AccountId", accountId, DbType.Int64);
            parameters.Add("@EmpRef", empRef, DbType.String);
            parameters.Add("@PayrollYear", dasDeclaration.PayrollYear, DbType.String);
            parameters.Add("@PayrollMonth", dasDeclaration.PayrollMonth, DbType.Int16);
            parameters.Add("@SubmissionDate", dasDeclaration.SubmissionDate, DbType.DateTime);
            parameters.Add("@SubmissionId", dasDeclaration.Id, DbType.Int64);
            parameters.Add("@HmrcSubmissionId", dasDeclaration.SubmissionId, DbType.Int64);
            parameters.Add("@CreatedDate", DateTime.UtcNow, DbType.DateTime);

            if (dasDeclaration.DateCeased.HasValue && dasDeclaration.DateCeased != DateTime.MinValue)
            {
                parameters.Add("@DateCeased", dasDeclaration.DateCeased, DbType.DateTime);
            }

            if (dasDeclaration.InactiveFrom.HasValue && dasDeclaration.InactiveFrom != DateTime.MinValue)
            {
                parameters.Add("@InactiveFrom", dasDeclaration.InactiveFrom, DbType.DateTime);
            }

            if (dasDeclaration.InactiveTo.HasValue && dasDeclaration.InactiveTo != DateTime.MinValue)
            {
                parameters.Add("@InactiveTo", dasDeclaration.InactiveTo, DbType.DateTime);
            }

            parameters.Add("@EndOfYearAdjustment", dasDeclaration.EndOfYearAdjustment, DbType.Boolean);
            parameters.Add("@EndOfYearAdjustmentAmount", dasDeclaration.EndOfYearAdjustmentAmount, DbType.Decimal);
            parameters.Add("@NoPaymentForPeriod", dasDeclaration.NoPaymentForPeriod, DbType.Boolean);
            parameters.Add("@DeclarationCreated", dbType: DbType.Int32, direction: ParameterDirection.Output);

            await db.Value.Database.GetDbConnection().ExecuteAsync(
                new CommandDefinition(
                    "[employer_financial].[CreateDeclaration]",
                    parameters,
                    transaction,
                    commandType: CommandType.StoredProcedure,
                    cancellationToken: cancellationToken));
            declarationsPersisted += parameters.Get<int>("@DeclarationCreated");
        }

        return declarationsPersisted;
    }

    public Task CreateNewPeriodEnd(PeriodEnd periodEnd)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@PeriodEndId", periodEnd.PeriodEndId, DbType.String);
        parameters.Add("@CalendarPeriodMonth", periodEnd.CalendarPeriodMonth, DbType.Int32);
        parameters.Add("@CalendarPeriodYear", periodEnd.CalendarPeriodYear, DbType.Int32);
        parameters.Add("@AccountDataValidAt", periodEnd.AccountDataValidAt, DbType.DateTime);
        parameters.Add("@CommitmentDataValidAt", periodEnd.CommitmentDataValidAt, DbType.DateTime);
        parameters.Add("@CompletionDateTime", periodEnd.CompletionDateTime, DbType.DateTime);
        parameters.Add("@PaymentsForPeriod", periodEnd.PaymentsForPeriod, DbType.String);

        return db.Value.Database.GetDbConnection().ExecuteAsync(
            sql: "[employer_financial].[CreatePeriodEnd]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);
    }

    public async Task CreatePayments(IEnumerable<PaymentDetails> payments)
    {
        // This could be a candidate for refactoring to use SqlBulkCopy
        // https://timdeschryver.dev/blog/faster-sql-bulk-inserts-with-csharp#table-valued-parameter

        var batches = payments.Batch(1000).Select(b => b.ToPaymentsDataTable());

        foreach (var batch in batches)
        {
            var parameters = new DynamicParameters();

            parameters.Add("@payments", batch.AsTableValuedParameter("[employer_financial].[PaymentsTable]"));

            await db.Value.Database.GetDbConnection().ExecuteAsync(
                sql: "[employer_financial].[CreatePayments]",
                param: parameters,
                commandTimeout: 300,
                transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
                commandType: CommandType.StoredProcedure);
        }
    }

    public async Task UpdatePaymentMetadata(PaymentDetails details)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@ProviderName", details.ProviderName, DbType.String);
        parameters.Add("@ApprenticeName", details.ApprenticeName, DbType.String);
        parameters.Add("@IsHistoricProviderName", details.IsHistoricProviderName, DbType.Boolean);
        parameters.Add("@CourseName", details.CourseName, DbType.String);
        parameters.Add("@CourseLevel", details.CourseLevel, DbType.Int32);
        parameters.Add("@CourseStartDate", details.CourseStartDate, DbType.DateTime);
        parameters.Add("@PathwayName", details.PathwayName, DbType.String);
        parameters.Add("@PaymentMetaDataId", details.PaymentMetaDataId, DbType.Int64);
        parameters.Add("@LearningType", details.LearningType, DbType.Int32);
        parameters.Add("@CourseCode", details.CourseCode, DbType.String);
        parameters.Add("@CohortId", details.CohortId, DbType.Int64);

        await db.Value.Database.GetDbConnection().ExecuteAsync(
            sql: "[employer_financial].[UpdatePaymentMetadata]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);
    }

    public async Task<long> UpdatePaymentMetadataStaging(
        Guid paymentId,
        PaymentMetaDataStaging updatedMetaData)
    {
        var payment = await db.Value.PaymentStaging
            .FirstOrDefaultAsync(p => p.PaymentId == paymentId);

        if (payment == null)
            throw new KeyNotFoundException($"Payment {paymentId} not found");

        var metadata = await db.Value.PaymentMetaDataStaging
            .AsTracking()
            .FirstOrDefaultAsync(m => m.PaymentId == payment.PaymentId);


        if (metadata == null)
        {
            metadata = new PaymentMetaDataStaging
            {
                ProviderName = updatedMetaData.ProviderName,
                StandardCode = updatedMetaData.StandardCode,
                FrameworkCode = updatedMetaData.FrameworkCode,
                ProgrammeType = updatedMetaData.ProgrammeType,
                PathwayCode = updatedMetaData.PathwayCode,
                PathwayName = updatedMetaData.PathwayName,
                ApprenticeshipCourseName = updatedMetaData.ApprenticeshipCourseName,
                ApprenticeshipCourseStartDate = updatedMetaData.ApprenticeshipCourseStartDate,
                ApprenticeshipCourseLevel = updatedMetaData.ApprenticeshipCourseLevel,
                ApprenticeName = updatedMetaData.ApprenticeName,
                ApprenticeNINumber = updatedMetaData.ApprenticeNINumber,
                IsHistoricProviderName = updatedMetaData.IsHistoricProviderName,
                LearningType = updatedMetaData.LearningType,
                CourseCode = updatedMetaData.CourseCode,
                CohortId = updatedMetaData.CohortId,
                CreatedBy = updatedMetaData.CreatedBy,
                CorrelationId = updatedMetaData.CorrelationId,
                PaymentId = paymentId,
            };

            db.Value.PaymentMetaDataStaging.Add(metadata);
            await db.Value.SaveChangesAsync();

            return metadata.Id;
        }

        metadata.ProviderName = updatedMetaData.ProviderName;
        metadata.StandardCode = updatedMetaData.StandardCode;
        metadata.FrameworkCode = updatedMetaData.FrameworkCode;
        metadata.ProgrammeType = updatedMetaData.ProgrammeType;
        metadata.PathwayCode = updatedMetaData.PathwayCode;
        metadata.PathwayName = updatedMetaData.PathwayName;
        metadata.ApprenticeshipCourseName = updatedMetaData.ApprenticeshipCourseName;
        metadata.ApprenticeshipCourseStartDate = updatedMetaData.ApprenticeshipCourseStartDate;
        metadata.ApprenticeshipCourseLevel = updatedMetaData.ApprenticeshipCourseLevel;
        metadata.ApprenticeName = updatedMetaData.ApprenticeName;
        metadata.ApprenticeNINumber = updatedMetaData.ApprenticeNINumber;
        metadata.IsHistoricProviderName = updatedMetaData.IsHistoricProviderName;
        metadata.LearningType = updatedMetaData.LearningType;
        metadata.CourseCode = updatedMetaData.CourseCode;
        metadata.CohortId = updatedMetaData.CohortId;
        metadata.CreatedBy = updatedMetaData.CreatedBy;
        metadata.CorrelationId = updatedMetaData.CorrelationId;
        metadata.PaymentId = paymentId;

        await db.Value.SaveChangesAsync();

        return metadata.Id;
    }



    public async Task<ISet<Guid>> GetAccountPaymentIds(long accountId)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@accountId", accountId, DbType.Int64);

        var result = await db.Value.Database.GetDbConnection().QueryAsync<Guid>(
            sql: "[employer_financial].[GetAccountPaymentIds]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);

        return new HashSet<Guid>(result);
    }

    public async Task<GetAccountPaymentIdsResponse> GetAccountPaymentIdsLinq(long accountId, int pageSize, int pageNumber)
    {
        var totalCount = await db.Value.Payments
         .Where(p => p.EmployerAccountId == accountId)
         .CountAsync();

        var paymentIds = await db.Value.Payments
            .Where(p => p.EmployerAccountId == accountId)
            .OrderBy(p => p.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(p => p.Id)
            .ToListAsync();

        return new GetAccountPaymentIdsResponse
        {
            PaymentIds = paymentIds,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize),
            PageNumber = pageNumber,
            PageSize = pageSize
        };
    }

    public Task<IEnumerable<long>> GetEmployerDeclarationSubmissionIds(string empRef)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@empRef", empRef, DbType.String);

        return db.Value.Database.GetDbConnection().QueryAsync<long>(
            sql: "[employer_financial].[GetLevyDeclarationSubmissionIdsByEmpRef]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);
    }

    public async Task<DasDeclaration> GetLastSubmissionForScheme(string empRef)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@empRef", empRef, DbType.String);

        var result = await db.Value.Database.GetDbConnection().QueryAsync<DasDeclaration>(
            sql: "[employer_financial].[GetLastLevyDeclarations_ByEmpRef]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);

        return result.SingleOrDefault();
    }

    public async Task<DasDeclaration> GetLastPositiveNetDeclarationForScheme(string empRef)
    {
        var declaration = await GetLastPositiveNetDeclarationQuery()
            .Where(x => x.EmpRef == empRef)
            .FirstOrDefaultAsync();

        return declaration == null ? null : MapToDasDeclaration(declaration);
    }

    public async Task<DasDeclaration> GetLastPositiveNetDeclarationForAccount(long accountId)
    {
        var declaration = await GetLastPositiveNetDeclarationQuery()
            .Where(x => x.AccountId == accountId)
            .FirstOrDefaultAsync();

        return declaration == null ? null : MapToDasDeclaration(declaration);
    }

    private IQueryable<LevyDeclarationEntity> GetLastPositiveNetDeclarationQuery() =>
        db.Value.LevyDeclarations
            .AsNoTracking()
            .Where(x => x.LevyDueYtd != null && x.LevyDueYtd > 0)
            .OrderByDescending(x => x.SubmissionDate);

    private static DasDeclaration MapToDasDeclaration(LevyDeclarationEntity declaration) =>
        new()
        {
            Id = declaration.Id.ToString(),
            LevyDueYtd = declaration.LevyDueYtd,
            SubmissionDate = declaration.SubmissionDate ?? default,
            LevyAllowanceForFullYear = declaration.LevyAllowanceForYear ?? decimal.Zero,
            PayrollYear = declaration.PayrollYear,
            PayrollMonth = declaration.PayrollMonth,
            NoPaymentForPeriod = declaration.NoPaymentForPeriod ?? false,
            DateCeased = declaration.DateCeased,
            InactiveFrom = declaration.InactiveFrom,
            InactiveTo = declaration.InactiveTo,
            EndOfYearAdjustment = declaration.EndOfYearAdjustment ?? false,
            EndOfYearAdjustmentAmount = declaration.EndOfYearAdjustmentAmount ?? decimal.Zero,
            SubmissionId = declaration.SubmissionId
        };

    public Task<IEnumerable<PeriodEnd>> GetAllPeriodEnds()
    {
        return db.Value.Database.GetDbConnection().QueryAsync<PeriodEnd>(
            sql: "[employer_financial].[GetAllPeriodEnds]",
            param: null,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);
    }

    public async Task<IEnumerable<AccountTransfer>> GetTransfersByPeriodEnd(long accountId, string periodEnd) 
    {
        return await db.Value.AccountTransfers.Where(x => x.SenderAccountId == accountId && x.PeriodEnd == periodEnd).ToListAsync();
    }

    public async Task<PeriodEnd> GetPeriodEndById(string periodEndId)
    {
        return await db.Value.PeriodEnds
        .SingleOrDefaultAsync(pe => pe.PeriodEndId == periodEndId);
    }

    public async Task<DasDeclaration> GetSubmissionByEmprefPayrollYearAndMonth(string empRef, string payrollYear, short payrollMonth)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@empRef", empRef, DbType.String);
        parameters.Add("@payrollYear", payrollYear, DbType.String);
        parameters.Add("@payrollMonth", payrollMonth, DbType.Int32);

        var result = await db.Value.Database.GetDbConnection().QueryAsync<DasDeclaration>(
            sql: "[employer_financial].[GetLevyDeclaration_ByEmpRefPayrollMonthPayrollYear]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);

        return result.SingleOrDefault();
    }

    public async Task<DasDeclaration> GetEffectivePeriod12Declaration(string empRef, string payrollYear, DateTime yearEndAdjustmentCutOff)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@empRef", empRef, DbType.String);
        parameters.Add("@payrollYear", payrollYear, DbType.String);
        parameters.Add("@yearEndAdjustmentCutOff", yearEndAdjustmentCutOff, DbType.DateTime);

        var result = await db.Value.Database.GetDbConnection().QueryAsync<DasDeclaration>(
            sql: "[employer_financial].[GetEffectivePeriod12Declaration]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);

        return result.SingleOrDefault();
    }

    public Task<decimal> ProcessDeclarations(long accountId, string empRef)
    {
        var parameters = CreateProcessDeclarationsParameters(accountId, empRef);

        return db.Value.Database.GetDbConnection().QuerySingleAsync<decimal>(
            sql: "[employer_financial].[ProcessDeclarationsTransactions]",
            param: parameters,
            commandTimeout: 120,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);
    }

    private DynamicParameters CreateProcessDeclarationsParameters(long accountId, string empRef)
    {
        var parameters = new DynamicParameters();
        var now = currentDateTime.Now;

        parameters.Add("@AccountId", accountId, DbType.Int64);
        parameters.Add("@EmpRef", empRef, DbType.String);
        parameters.Add("@currentDate", now, DbType.DateTime);
        parameters.Add(
            "@expiryPeriod",
            configuration.FundsExpiryPolicyChangeDate != null && now > configuration.FundsExpiryPolicyChangeDate
                ? 12
                : configuration.FundsExpiryPeriod,
            DbType.Int32);

        return parameters;
    }

    public Task ProcessPaymentData(long accountId)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@accountId", accountId, DbType.Int64);

        return db.Value.Database.GetDbConnection().ExecuteAsync(
            sql: "[employer_financial].[ProcessPaymentDataTransactions]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);
    }

    public async Task<int> TransferStagedToOperational(long accountId, string periodEndRef)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@accountId", accountId, DbType.Int64);
        parameters.Add("@periodEndRef", periodEndRef, DbType.String, size: 25);

        var result = await db.Value.Database.GetDbConnection().QuerySingleOrDefaultAsync<TransferStagedToOperationalResult>(
            sql: "[employer_financial].[TransferStagedToOperational]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);

        return result?.ProcessedCount ?? 0;
    }

    private sealed class TransferStagedToOperationalResult
    {
        public int ProcessedCount { get; set; }
    }

    public async Task<string> FindHistoricalProviderName(long ukprn)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@ukprn", ukprn, DbType.Int64);

        var result = await db.Value.Database.GetDbConnection().QueryAsync<string>(
            sql: "[employer_financial].[GetLastKnownProviderNameForUkprn]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);

        return result.FirstOrDefault();
    }

    public async Task<List<LevyDeclarationItem>> GetAccountLevyDeclarations(long accountId)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@accountId", accountId, DbType.Int64);

        var result = await db.Value.Database.GetDbConnection().QueryAsync<LevyDeclarationItem>(
            sql: "[employer_financial].[GetLevyDeclarations_ByAccountId]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);

        return result.ToList();
    }

    public Task<decimal> GetLatestLevyDeclarationTotal(
        long accountId,
        string currentPayrollYear,
        string previousPayrollYear,
        int currentPayrollMonth)
    {
        var parameters = new DynamicParameters();
        parameters.Add("@AccountId", accountId, DbType.Int64);
        parameters.Add("@CurrentPayrollYear", currentPayrollYear, DbType.String);
        parameters.Add("@PreviousPayrollYear", previousPayrollYear, DbType.String);
        parameters.Add("@CurrentPayrollMonth", currentPayrollMonth, DbType.Int32);

        return db.Value.Database.GetDbConnection().ExecuteScalarAsync<decimal>(
            sql: "[employer_financial].[GetLatestLevyDeclarationTotalByAccountId]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);
    }

    public async Task<List<string>> GetAccountPayeSchemesCurrentlyCeased(long accountId)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@accountId", accountId, DbType.Int64);
        
        const string sqlQuery = """
                                SELECT EmpRef
                                FROM (
                                    SELECT EmpRef,
                                           DateCeased,
                                           ROW_NUMBER() OVER (PARTITION BY EmpRef ORDER BY SubmissionDate DESC, Id DESC) AS RowNumber
                                    FROM [employer_financial].[LevyDeclaration]
                                    WHERE AccountId = @accountId
                                ) latest
                                WHERE RowNumber = 1
                                AND DateCeased IS NOT NULL
                                """;

        var result = await db.Value.Database.GetDbConnection().QueryAsync<string>(
            sql: sqlQuery,
            param: parameters,
            commandTimeout: 60,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.Text);
        return [.. result];
    }
    
    public async Task<List<LevyDeclarationItem>> GetAccountLevyDeclarationsByDateRange(long accountId, DateOnly fromDate, DateOnly toDate, List<string> emprefs)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@accountId", accountId, DbType.Int64);
        parameters.Add("@emprefs", emprefs);
       
        const string sqlQuery = """

                                                                SELECT
                                	                                EmpRef
                                	                                ,TotalAmount
                                                                    ,TopUp
                                	                                ,PayrollYear
                                	                                ,PayrollMonth
                                	                                ,SubmissionDate
                                	                                ,CreatedDate
                                                                FROM [employer_financial].[GetLevyDeclarationAndTopUp]
                                                                WHERE EmpRef IN @emprefs
                                                                AND (LastSubmission = 1 OR EndOfYearAdjustment = 1)
                                                                AND AccountId = @AccountId
                                                                ORDER BY SubmissionDate ASC
                                """; 

        var result = await db.Value.Database.GetDbConnection().QueryAsync<LevyDeclarationItem>(
            sql: sqlQuery,
            param: parameters,
            commandTimeout: 60,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.Text);

        var from = fromDate.ToDateTime(TimeOnly.MinValue);
        var to = toDate.ToDateTime(TimeOnly.MaxValue);

        return [.. result.Where(x => x.PayrollDate() is not null && x.PayrollDate() is { } date && date >= from && date <= to)];
    }

    public Task<List<LevyDeclarationItem>> GetAccountLevyDeclaredForPreviousMonths(long accountId, int months) =>
        QueryAsync<LevyDeclarationItem>("""
                                        SELECT
                                            tl.Amount As TotalAmount,
                                            tl.EmpRef,
                                            tl.AccountId
                                        FROM
                                            [employer_financial].[TransactionLine] tl
                                        WHERE
                                            tl.DateCreated >= DATEFROMPARTS(YEAR(DATEADD(MONTH, -@months, GETDATE())), MONTH(DATEADD(MONTH, -@months, GETDATE())), 1)
                                            AND tl.TransactionType = 1
                                            AND tl.AccountId = @accountId
                                        """, AccountMonthsParameters(accountId, months));

    public Task<List<LevyDeclarationItem>> GetAccountExpiredLevyForPreviousMonths(long accountId, int months) =>
        QueryAsync<LevyDeclarationItem>("""
                                  SELECT
                                        tl.Amount As TotalAmount,
                                        tl.EmpRef,
                                        tl.AccountId
                                  FROM
                                      [employer_financial].[TransactionLine] tl
                                  WHERE
                                      tl.DateCreated >= DATEFROMPARTS(YEAR(DATEADD(MONTH, -@months, GETDATE())), MONTH(DATEADD(MONTH, -@months, GETDATE())), 1)
                                      AND tl.AccountId = @accountId
                                      AND tl.TransactionType IN (5, 6) -- ExpiredFund (24-month), ShortExpiredFund (12-month)
                                  """, AccountMonthsParameters(accountId, months));

    public Task<List<LevyDeclarationItem>> GetAccountLevySpentForPreviousMonths(long accountId, int months) =>
        QueryAsync<LevyDeclarationItem>("""
                                        SELECT
                                            tl.Amount As TotalAmount,
                                            tl.EmpRef,
                                            tl.AccountId
                                        FROM
                                            [employer_financial].[TransactionLine] tl
                                        WHERE
                                            tl.DateCreated >= DATEFROMPARTS(YEAR(DATEADD(MONTH, -@months, GETDATE())), MONTH(DATEADD(MONTH, -@months, GETDATE())), 1)
                                            AND (
                                                (tl.TransactionType = 3 AND tl.AccountId = @accountId)
                                                OR
                                                (tl.TransactionType = 4 AND tl.TransferSenderAccountId = @accountId)
                                            )
                                        """, AccountMonthsParameters(accountId, months));

    public async Task<List<LevyDeclarationItem>> GetAccountLevyDeclarations(long accountId, string payrollYear, short payrollMonth)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@accountId", accountId, DbType.Int64);
        parameters.Add("@payrollYear", payrollYear, DbType.String);
        parameters.Add("@payrollMonth", payrollMonth, DbType.Int16);

        var result = await db.Value.Database.GetDbConnection().QueryAsync<LevyDeclarationItem>(
            sql: "[employer_financial].[GetLevyDeclarations_ByAccountPayrollMonthPayrollYear]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);

        return result.ToList();
    }

    public async Task<List<AccountBalance>> GetAccountBalances(List<long> accountIds)
    {
        var accountParametersTable = new AccountIdUserTableParam(accountIds);

        accountParametersTable.Add("@allowancePercentage", configuration.TransferAllowancePercentage, DbType.Decimal);

        var result = await db.Value.Database.GetDbConnection().QueryAsync<AccountBalance>(
            sql: "[employer_financial].[GetAccountBalance_ByAccountIds]",
            param: accountParametersTable,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);

        return result.ToList();
    }

    public Task<IEnumerable<DasEnglishFraction>> GetEnglishFractionHistory(long accountId, string empRef)
    {
        var parameters = new DynamicParameters();

        parameters.Add("@accountId", accountId, DbType.Int64);
        parameters.Add("@empRef", empRef, DbType.String);

        return db.Value.Database.GetDbConnection().QueryAsync<DasEnglishFraction>(
            sql: "[employer_financial].[GetEnglishFraction_ByEmpRef]",
            param: parameters,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.StoredProcedure);
    }

    public async Task<List<DasEnglishFraction>> GetEnglishFractionCurrent(long accountId, string[] empRefs)
    {
        var currentFractions = new List<DasEnglishFraction>();

        foreach (var empRef in empRefs)
        {
            var parameters = new DynamicParameters();

            parameters.Add("@accountId", accountId, DbType.Int64);
            parameters.Add("@empRef", empRef, DbType.String);

            var currentFraction = await db.Value.Database.GetDbConnection().QueryAsync<DasEnglishFraction>(
                sql: "[employer_financial].[GetCurrentFractionForScheme]",
                param: parameters,
                transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
                commandType: CommandType.StoredProcedure);

            currentFractions.Add(currentFraction.FirstOrDefault());
        }

        return currentFractions;
    }

    public async Task<GetAccountsResponse> GetAccounts(int pageSize, int pageNumber)
    {
        var totalCount = await db.Value.Accounts.CountAsync();

        var accounts = await db.Value.Accounts
            .OrderBy(ac => ac.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new GetAccountsResponse
        {
            Accounts = accounts.Select(a => new Api.Types.Account
            {
                Id = a.Id,
                Name = a.Name
            }).ToList(),
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize),
            PageNumber = pageNumber,
            PageSize = pageSize
        };
    }

    public async Task<bool> PaymentStagingExists(Guid paymentId)
    {
        return await db.Value.PaymentStaging
            .AnyAsync(p => p.PaymentId == paymentId);
    }

    public async Task<Account> GetAccountById(long accountId)
    {
        return await db.Value.Accounts
            .SingleOrDefaultAsync(ac => ac.Id == accountId);
    }
    public async Task<List<SFA.DAS.EmployerFinance.Api.Types.ExistingPeriod12LevyDeclarationResult>> GetExistingPeriod12LevyDeclarations(
        string empRef,
        string payrollYear,
        short payrollMonth)
    {
        return await db.Value.LevyDeclarations
            .AsNoTracking()
            .Where(ld =>
                ld.EmpRef == empRef &&
                ld.PayrollYear == payrollYear &&
                ld.PayrollMonth == payrollMonth)
            .OrderByDescending(ld => ld.SubmissionDate)
            .Select(ld => new SFA.DAS.EmployerFinance.Api.Types.ExistingPeriod12LevyDeclarationResult
            {
                Id = ld.SubmissionId.ToString(),
                LevyDueYtd = ld.LevyDueYtd,
                SubmissionDate = ld.SubmissionDate ?? new DateTime(1900, 1, 1),
                PayrollYear = ld.PayrollYear,
                PayrollMonth = (short)ld.PayrollMonth,
                SubmissionId = ld.HmrcSubmissionId ?? ld.SubmissionId
            })
            .ToListAsync();
    }

    private async Task<List<T>> QueryAsync<T>(string sql, DynamicParameters parameters)
    {
        var result = await db.Value.Database.GetDbConnection().QueryAsync<T>(
            sql: sql,
            param: parameters,
            commandTimeout: 60,
            transaction: db.Value.Database.CurrentTransaction?.GetDbTransaction(),
            commandType: CommandType.Text);

        return [.. result];
    }

    private static DynamicParameters AccountMonthsParameters(long accountId, int months)
    {
        var parameters = new DynamicParameters();
        parameters.Add("@accountId", accountId, DbType.Int64);
        parameters.Add("@months", months, DbType.Int32);
        return parameters;
    }
}