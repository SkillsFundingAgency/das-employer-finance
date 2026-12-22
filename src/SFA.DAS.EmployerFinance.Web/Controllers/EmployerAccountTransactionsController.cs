using AutoMapper;
using SFA.DAS.Employer.Shared.UI;
using SFA.DAS.Employer.Shared.UI.Attributes;
using SFA.DAS.EmployerFinance.Formatters.TransactionDowloads;
using SFA.DAS.EmployerFinance.Models.FeatureToggle;
using SFA.DAS.EmployerFinance.Queries.GetEstimatesDownload;
using SFA.DAS.EmployerFinance.Queries.GetTransactionsDownload;
using SFA.DAS.EmployerFinance.Queries.GetTransferTransactionDetails;
using SFA.DAS.EmployerFinance.Services.Contracts;
using SFA.DAS.EmployerFinance.Web.Authentication;
using SFA.DAS.EmployerFinance.Web.Helpers;
using SFA.DAS.EmployerFinance.Web.Infrastructure;
using SFA.DAS.EmployerFinance.Web.Orchestrators;
using SFA.DAS.EmployerFinance.Web.ViewModels;
using SFA.DAS.Encoding;

namespace SFA.DAS.EmployerFinance.Web.Controllers;

[SetNavigationSection(NavigationSection.AccountsFinance)]
[Route("accounts/{HashedAccountId}")]
[Authorize(Policy = nameof(PolicyNames.HasEmployerViewerTransactorOwnerAccount))]
public class EmployerAccountTransactionsController(
    IEmployerAccountTransactionsOrchestrator accountTransactionsOrchestrator,
    IMapper mapper,
    IMediator mediator,
    IEncodingService encodingService,
    IFeature feature)
    : Controller
{
    [Route("finance/provider/summary")]
    public async Task<IActionResult> ProviderPaymentSummary([FromRoute] string hashedAccountId, long ukprn, DateTime fromDate, DateTime toDate)
    {
        var viewModel = await accountTransactionsOrchestrator.GetProviderPaymentSummary(hashedAccountId, ukprn, fromDate, toDate);

        return View(ControllerConstants.ProviderPaymentSummaryViewName, viewModel);
    }

    [Route("finance", Name = RouteNames.FinanceIndex)]
    public async Task<IActionResult> Index([FromRoute] string hashedAccountId, [FromQuery] bool refreshCache = false, CancellationToken cancellationToken = default)
    {
        // Check if the feature toggle for Levy Projection Transparency is enabled. This will determine which view to render for the Index action.
        if (feature.IsFeatureEnabled(FeatureNames.LevyProjectionTransparency))
        {
            return View(ViewNames.FinanceDashboard, await accountTransactionsOrchestrator.GetFinanceDashboardV2(hashedAccountId, refreshCache, cancellationToken));
        }

        var viewModel = await accountTransactionsOrchestrator.Index(hashedAccountId, HttpContext.User.Identities.FirstOrDefault());

        if (viewModel.RedirectUrl != null)
            return Redirect(viewModel.RedirectUrl);

        return View(viewModel);
    }

    [Route("finance/downloadtransactions", Name = RouteNames.DownloadTransactionsGet)]
    public ActionResult TransactionsDownload()
    {
        return View(new TransactionDownloadViewModel{FundingProjectionEnabled = feature.IsFeatureEnabled(FeatureNames.LevyProjectionTransparency)});
    }

    [HttpPost]
    [Route("finance/downloadtransactions", Name = RouteNames.DownloadTransactionsPost)]
    public async Task<IActionResult> TransactionsDownload([FromRoute] string hashedAccountId, TransactionDownloadViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            var response = await mediator.Send(new GetTransactionsDownloadQuery
            {
                AccountId = encodingService.Decode(hashedAccountId, EncodingType.AccountId),
                DownloadFormat = model.DownloadFormat,
                EndDate = model.EndDate,
                StartDate = model.StartDate,
                Version = model.Version
            });
            return File(response.FileData, response.MimeType, $"esfaTransactions_{DateTime.Now:yyyyMMddHHmmss}.{response.FileExtension}");
        }
        catch (ValidationException e)
        {
            foreach (var member in e.ValidationResult.MemberNames)
            {
                ModelState.AddModelError(member.Split('|')[0], member.Split('|')[1]);
            }
            return View(model);
        }
    }

    [HttpGet]
    [Route("finance/estimates", Name = RouteNames.FinanceEstimates)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> FinanceEstimates([FromRoute] string hashedAccountId, [FromQuery] long lastUpdated, CancellationToken cancellationToken)
    {
        if (!feature.IsFeatureEnabled(FeatureNames.LevyProjectionTransparency))
        {
            return NotFound();
        }

        var projection = await accountTransactionsOrchestrator.GetProjectionIfUpdated(hashedAccountId, lastUpdated, cancellationToken);

        if (projection is null)
        {
            return NoContent();
        }

        return PartialView(ViewNames.FinanceDashboardRefresh, projection);
    }

    [HttpPost]
    [Route("finance/downloadestimates", Name = RouteNames.DownloadEstimatesPost)]
    public async Task<IActionResult> EstimatesDownload([FromRoute] string hashedAccountId, [FromForm] DownloadFormatType? downloadFormat, CancellationToken cancellationToken)
    {
        if (!feature.IsFeatureEnabled(FeatureNames.LevyProjectionTransparency))
        {
            return NotFound();
        }

        if (downloadFormat is null)
        {
            return RedirectToRoute(RouteNames.FinanceIndex, new { hashedAccountId });
        }

        var response = await mediator.Send(new GetEstimatesDownloadQuery(
            encodingService.Decode(hashedAccountId, EncodingType.AccountId),
            downloadFormat.Value), cancellationToken);

        return File(response.FileData, response.MimeType, $"estimates-{DateTime.Now:dd-MM-yyyy}.{response.FileExtension}");
    }

    [HttpGet]
    [Route("finance/{year}/{month}", Name = RouteNames.TransactionsView)]
    public async Task<IActionResult> TransactionsView([FromRoute] string hashedAccountId, [FromRoute] int year, [FromRoute] int month)
    {
        var transactionViewResult = await accountTransactionsOrchestrator.GetAccountTransactions(hashedAccountId, year, month);

        if (transactionViewResult.Data.Account == null)
        {
            return RedirectToAction(ControllerConstants.IndexActionName, ControllerConstants.AccessDeniedControllerName,
                new { hashedAccountId = hashedAccountId });
        }

        transactionViewResult.Data.Model.Data.HashedAccountId = hashedAccountId;

        return View(transactionViewResult);
    }

    [Route("finance/levyDeclaration/details")]
    public async Task<IActionResult> LevyDeclarationDetail([FromRoute] string hashedAccountId, DateTime fromDate, DateTime toDate)
    {
        var viewModel = await accountTransactionsOrchestrator.FindAccountLevyDeclarationTransactions(hashedAccountId, fromDate, toDate);

        return View(ControllerConstants.LevyDeclarationDetailViewName, viewModel);
    }

    [Route("finance/course/standard/summary")]
    public async Task<IActionResult> CourseStandardPaymentSummary(string hashedAccountId, long ukprn, string courseName,
        int? courseLevel, DateTime fromDate, DateTime toDate)
    {
        return await CourseFrameworkPaymentSummary(hashedAccountId, ukprn, courseName, courseLevel, null, fromDate, toDate);
    }

    [Route("finance/course/framework/summary")]
    public async Task<IActionResult> CourseFrameworkPaymentSummary(string hashedAccountId, long ukprn, string courseName,
        int? courseLevel, int? pathwayCode, DateTime fromDate, DateTime toDate)
    {
        var orchestratorResponse = await accountTransactionsOrchestrator.GetCoursePaymentSummary(
            hashedAccountId, ukprn, courseName, courseLevel, pathwayCode,
            fromDate, toDate);

        return View(ControllerConstants.CoursePaymentSummaryViewName, orchestratorResponse.Data);
    }

    [Route("finance/transfer/details")]
    public async Task<IActionResult> TransferDetail([FromRoute] string hashedAccountId, GetTransferTransactionDetailsQuery query)
    {
        query.AccountId = encodingService.Decode(hashedAccountId, EncodingType.AccountId);
        var response = await mediator.Send(query);
        response.HashedAccountId = hashedAccountId;

        var model = mapper.Map<TransferTransactionDetailsViewModel>(response);
        return View(ControllerConstants.TransferDetailsViewName, model);
    }


    [Route("finance/expiredfunds/details")]
    public async Task<IActionResult> ExpiredFundsDetails([FromRoute] string hashedAccountId, DateTime fromDate, DateTime toDate)
    {
        var viewModel = await accountTransactionsOrchestrator.FindAccountExpiredFunds(hashedAccountId, fromDate, toDate);

        return View(ControllerConstants.ExpiredFundsDetailViewName, viewModel);
    }
}