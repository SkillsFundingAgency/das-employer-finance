CREATE PROCEDURE [employer_financial].[GetLatestLevyDeclarationTotalByAccountId]
    @AccountId BIGINT,
    @CurrentPayrollYear NVARCHAR(10),
    @PreviousPayrollYear NVARCHAR(10),
    @CurrentPayrollMonth INT
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        ld.AccountId,
        ld.EmpRef,
        ld.SubmissionId,
        ld.SubmissionDate,
        ld.PayrollYear,
        ld.PayrollMonth,
        ld.LevyDueYTD,
        ld.EndOfYearAdjustment,
        ld.EndOfYearAdjustmentAmount,
        DATEADD(
            MONTH,
            4,
            DATEFROMPARTS(2000 + CAST(LEFT(ld.PayrollYear, 2) AS INT), ld.PayrollMonth, 20)
        ) AS CutoffDate
    INTO #scoped
    FROM [employer_financial].[LevyDeclaration] ld
    WHERE ld.AccountId = @AccountId
      AND ld.PayrollYear IN (@CurrentPayrollYear, @PreviousPayrollYear);

    ;WITH ranked_submission AS (
        SELECT
            *,
            ROW_NUMBER() OVER (
                PARTITION BY EmpRef, PayrollYear, PayrollMonth
                ORDER BY SubmissionId DESC
            ) AS SubmissionRank
        FROM #scoped
        WHERE EndOfYearAdjustment = 0
          AND SubmissionDate < CutoffDate
    ),
    last_submission AS (
        SELECT
            *,
            LAG(LevyDueYTD) OVER (
                PARTITION BY EmpRef, PayrollYear
                ORDER BY PayrollMonth
            ) AS PrevLevyDueYTD
        FROM ranked_submission
        WHERE SubmissionRank = 1
    )
    SELECT
        AccountId,
        EmpRef,
        SubmissionId,
        PayrollYear,
        PayrollMonth,
        CutoffDate,
        LevyDueYTD - ISNULL(PrevLevyDueYTD, 0) AS LevyDeclaredInMonth
    INTO #candidates
    FROM last_submission
    WHERE (PayrollYear = @CurrentPayrollYear AND PayrollMonth >= @CurrentPayrollMonth - 3)
       OR (PayrollYear = @PreviousPayrollYear AND PayrollMonth > 9);

    INSERT INTO #candidates
    SELECT
        AccountId,
        EmpRef,
        SubmissionId,
        PayrollYear,
        PayrollMonth,
        CutoffDate,
        -EndOfYearAdjustmentAmount
    FROM #scoped
    WHERE EndOfYearAdjustment = 1
      AND (
            (PayrollYear = @CurrentPayrollYear AND PayrollMonth >= @CurrentPayrollMonth - 3)
         OR (PayrollYear = @PreviousPayrollYear AND PayrollMonth > 9)
      );

    SELECT
        c.*,
        ROW_NUMBER() OVER (
            PARTITION BY c.EmpRef
            ORDER BY c.PayrollYear DESC, c.PayrollMonth DESC, c.SubmissionId DESC
        ) AS PeriodRank
    INTO #ranked
    FROM #candidates c;

    CREATE CLUSTERED INDEX IX_ranked ON #ranked (PeriodRank, EmpRef);

    SELECT
        c.CutoffDate,
        tp.Amount AS TopUpPercentage
    INTO #topup
    FROM (SELECT DISTINCT CutoffDate FROM #ranked) c
    OUTER APPLY (
        SELECT TOP (1) tp.Amount
        FROM [employer_financial].[TopUpPercentage] tp
        WHERE tp.DateFrom < c.CutoffDate
        ORDER BY tp.DateFrom DESC
    ) tp;

    SELECT
        o.EmpRef,
        o.PeriodRank,
        (o.LevyDeclaredInMonth * COALESCE(efo.Amount, ef.Amount, 1))
            + (
                (o.LevyDeclaredInMonth * COALESCE(efo.Amount, ef.Amount, 1))
                * ISNULL(t.TopUpPercentage, 0)
              ) AS TotalAmount
    INTO #priced
    FROM #ranked o
    LEFT JOIN #topup t
        ON t.CutoffDate = o.CutoffDate
    OUTER APPLY (
        SELECT TOP (1) ef.Amount
        FROM [employer_financial].[EnglishFraction] ef
        WHERE ef.EmpRef = o.EmpRef
          AND ef.DateCalculated < o.CutoffDate
        ORDER BY ef.DateCalculated DESC
    ) ef
    OUTER APPLY (
        SELECT TOP (1) ovr.Amount
        FROM [employer_financial].[EnglishFractionOverride] ovr
        WHERE ovr.AccountId = o.AccountId
          AND ovr.EmpRef = o.EmpRef
          AND ovr.DateFrom < o.CutoffDate
        ORDER BY ovr.DateFrom DESC
    ) efo
    WHERE o.PeriodRank = 1;

    DECLARE @Rank INT = 2;

    WHILE @Rank <= 12
      AND EXISTS (
          SELECT 1
          FROM #ranked r
          WHERE r.PeriodRank = @Rank
            AND NOT EXISTS (
                SELECT 1
                FROM #priced p
                WHERE p.EmpRef = r.EmpRef
                  AND p.TotalAmount > 0
            )
      )
    BEGIN
        INSERT INTO #priced (EmpRef, PeriodRank, TotalAmount)
        SELECT
            o.EmpRef,
            o.PeriodRank,
            (o.LevyDeclaredInMonth * COALESCE(efo.Amount, ef.Amount, 1))
                + (
                    (o.LevyDeclaredInMonth * COALESCE(efo.Amount, ef.Amount, 1))
                    * ISNULL(t.TopUpPercentage, 0)
                  )
        FROM #ranked o
        LEFT JOIN #topup t
            ON t.CutoffDate = o.CutoffDate
        OUTER APPLY (
            SELECT TOP (1) ef.Amount
            FROM [employer_financial].[EnglishFraction] ef
            WHERE ef.EmpRef = o.EmpRef
              AND ef.DateCalculated < o.CutoffDate
            ORDER BY ef.DateCalculated DESC
        ) ef
        OUTER APPLY (
            SELECT TOP (1) ovr.Amount
            FROM [employer_financial].[EnglishFractionOverride] ovr
            WHERE ovr.AccountId = o.AccountId
              AND ovr.EmpRef = o.EmpRef
              AND ovr.DateFrom < o.CutoffDate
            ORDER BY ovr.DateFrom DESC
        ) efo
        WHERE o.PeriodRank = @Rank
          AND NOT EXISTS (
              SELECT 1
              FROM #priced p
              WHERE p.EmpRef = o.EmpRef
                AND p.TotalAmount > 0
          );

        SET @Rank += 1;
    END;

    ;WITH positive_latest AS (
        SELECT
            EmpRef,
            TotalAmount,
            ROW_NUMBER() OVER (
                PARTITION BY EmpRef
                ORDER BY PeriodRank
            ) AS PositiveRank
        FROM #priced
        WHERE TotalAmount > 0
    )
    SELECT ISNULL(SUM(TotalAmount), 0) AS LatestLevyTotal
    FROM positive_latest
    WHERE PositiveRank = 1;
END
