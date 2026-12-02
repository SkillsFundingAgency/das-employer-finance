using SFA.DAS.EmployerFinance.Formatters.TransactionDowloads;
using SFA.DAS.EmployerFinance.Interfaces;
using SFA.DAS.EmployerFinance.Models.Estimates;

namespace SFA.DAS.EmployerFinance.Formatters.EstimatesDownloads;

public class ExcelEstimatesFormatter(IExcelService excelService) : IEstimatesFormatter
{
    private const string WorksheetName = "Estimates";
    private const string MonthFormat = "mmm-yy";
    private const string CurrencyFormat = "\"£\"#,##0.00;-\"£\"#,##0.00";

    public string MimeType => "text/xlsx";

    public string FileExtension => "xlsx";

    public DownloadFormatType DownloadFormatType => DownloadFormatType.Excel;

    public byte[] GetFileData(IEnumerable<EstimatesDownloadLine> estimates)
    {
        var lines = estimates.ToList();

        return excelService.CreateExcelFile(
            WorksheetName,
            GetColumns(),
            lines.Select(EstimatesDownloadColumns.GetCellValues),
            EstimatesDownloadColumns.Disclaimer);
    }

    private static List<ExcelColumn> GetColumns()
    {
        var headers = EstimatesDownloadColumns.GetHeaders();

        return
        [
            new(headers[0], MonthFormat),
            .. headers.Skip(1).Select(header => new ExcelColumn(header, CurrencyFormat))
        ];
    }
}
