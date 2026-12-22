using SFA.DAS.EAS.Account.Api.Client;
using SFA.DAS.EAS.Account.Api.Types;
using SFA.DAS.EmployerFinance.Configuration;
using SFA.DAS.EmployerFinance.Interfaces;
using SFA.DAS.EmployerFinance.Models.Account;
using SFA.DAS.EmployerFinance.Queries.GetAccountFinanceOverview;
using SFA.DAS.EmployerFinance.Queries.GetEmployerAccount;
using SFA.DAS.EmployerFinance.Services.Contracts;
using SFA.DAS.EmployerFinance.Web.Orchestrators;
using SFA.DAS.Encoding;
using SFA.DAS.GovUK.Auth.Employer;

namespace SFA.DAS.EmployerFinance.Web.UnitTests.Orchestrators;

public class WhenGettingFinanceIndex
{
    private const string HashedAccountId = "123ABC";
    private const long AccountId = 1234;
    private const string UserId = "User123";
    private const string UserEmail = "User123@test.com";
    private const string FirstName = "Testname";
    private const string LastName = "Testlastname";

    private Mock<IAccountApiClient> _accountApiClient;
    private Mock<IMediator> _mediator;
    private EmployerAccountTransactionsOrchestrator _orchestrator;
    private GetEmployerAccountResponse _response;
    private Mock<ICurrentDateTime> _currentTime;
    private Mock<IEncodingService> _encodingService;
    private Mock<IAuthenticationOrchestrator> _authenticationService;
    private Mock<IGovAuthEmployerAccountService> _userAccountService;
    private Mock<EmployerFinanceWebConfiguration> _configuration;

    [SetUp]
    public void Arrange()
    {
        _accountApiClient = new Mock<IAccountApiClient>();
        _mediator = new Mock<IMediator>();
        _currentTime = new Mock<ICurrentDateTime>();
        _encodingService = new Mock<IEncodingService>();
        _currentTime.Setup(x=>x.Now).Returns(new DateTime(2014, 10, 31));
        _response = new GetEmployerAccountResponse
        {
            Account = new Account
            {
                Id = AccountId,
                Name = "Test Account"
            }
        };

        _encodingService.Setup(h => h.Decode(HashedAccountId,EncodingType.AccountId)).Returns(AccountId);

        _mediator.Setup(x => x.Send(It.IsAny<GetEmployerAccountHashedQuery>(), CancellationToken.None))
            .ReturnsAsync(_response);

        _encodingService.Setup(h => h.Decode(HashedAccountId, EncodingType.AccountId)).Returns(AccountId);
        _authenticationService = new Mock<IAuthenticationOrchestrator>();
        _userAccountService = new Mock<IGovAuthEmployerAccountService>();
        _userAccountService.Setup(x => x.GetUserAccounts(UserId, UserEmail)).ReturnsAsync(new EmployerUserAccounts
        {
            EmployerUserId = UserId,
            FirstName = FirstName,
            LastName = LastName,
        });
        _configuration = new Mock<EmployerFinanceWebConfiguration>();

        _orchestrator = new EmployerAccountTransactionsOrchestrator(_accountApiClient.Object,
            _mediator.Object,
            _currentTime.Object,
            Mock.Of<ILogger<EmployerAccountTransactionsOrchestrator>>(),
            _encodingService.Object,
            _authenticationService.Object,
            _userAccountService.Object,
            Mock.Of<IOuterApiService>(), 
            _configuration.Object,
            Mock.Of<IFeature>());
    }

    [TestCase("0", false, TestName = "Non-Levy Employer returned")]
    [TestCase("1", true, TestName = "Levy Employer returned")]
    public async Task ThenShouldDetermineIfEmployerIsLevyOrNonLevyAndUpsertUser(string apprenticeshipEmployerType, bool isLevy)
    {
        //Arrange
        _accountApiClient.Setup(c => c.GetAccount(AccountId))
            .ReturnsAsync(new AccountDetailViewModel
            {
                ApprenticeshipEmployerType = apprenticeshipEmployerType
            });
        _mediator.Setup(m => m.Send(It.IsAny<GetAccountFinanceOverviewQuery>(), CancellationToken.None))
            .ReturnsAsync(new GetAccountFinanceOverviewResponse());

        //Act
        var response = await _orchestrator.Index(HashedAccountId, new ClaimsIdentity(new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, UserId),
            new Claim(ClaimTypes.Email, UserEmail)
        }));

        //Assert
        response.Should().NotBeNull();
        response.Data.IsLevyEmployer.Should().Be(isLevy);
        _authenticationService.Verify(x=>x.SaveIdentityAttributes(UserId, UserEmail, FirstName, LastName), Times.Once);
    }
    
    [TestCase("0", false, TestName = "Non-Levy Employer returned")]
    [TestCase("1", true, TestName = "Levy Employer returned")]
    public async Task ThenDoesNotUpsertIfUserDoesNotExist(string apprenticeshipEmployerType, bool isLevy)
    {
        //Arrange
        _accountApiClient.Setup(c => c.GetAccount(AccountId))
            .ReturnsAsync(new AccountDetailViewModel
            {
                ApprenticeshipEmployerType = apprenticeshipEmployerType
            });
        _mediator.Setup(m => m.Send(It.IsAny<GetAccountFinanceOverviewQuery>(), CancellationToken.None))
            .ReturnsAsync(new GetAccountFinanceOverviewResponse());

        //Act
        var response = await _orchestrator.Index(HashedAccountId, new ClaimsIdentity(new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "UserId"),
            new(ClaimTypes.Email, "UserEmail")
        }));

        //Assert
        response.Should().NotBeNull();
        response.Data.IsLevyEmployer.Should().Be(isLevy);
        _authenticationService.VerifyNoOtherCalls();
    }

    [Test]
    public async Task Then_Sets_LevyTransparencyFlag_And_New_Totals()
    {
        _currentTime.Setup(x=>x.Now).Returns(new DateTime(2018,1,13));
        _accountApiClient.Setup(c => c.GetAccount(AccountId))
            .ReturnsAsync(new AccountDetailViewModel
            {
                ApprenticeshipEmployerType = "Levy"
            });
        _mediator.Setup(m => m.Send(It.Is<GetAccountFinanceOverviewQuery>(c=>
                c.AccountId == AccountId
                && c.FromDate == new DateTime(2017,12,1)
                && c.ToDate == new DateTime(2018,1,1)
                ), CancellationToken.None))
            .ReturnsAsync(new GetAccountFinanceOverviewResponse
            {
                LastMonthLevyDeclaration = 10,
                LastMonthPayments = 20
            });
        _configuration.Setup(x => x.ShowLevyTransparency).Returns(true);
        
        var response = await _orchestrator.Index(HashedAccountId, new ClaimsIdentity(new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "UserId"),
            new(ClaimTypes.Email, "UserEmail")
        }));
        
        response.Data.ShowLevyTransparency.Should().BeTrue();
        response.Data.LastMonthLevyDeclaration.Should().Be(10);
        response.Data.LastMonthPayments.Should().Be(20);
        response.Data.DateUsed.Should().Be("December 2017");
    }

    [TestCase("2026-07-31", false, TestName = "Before August 2026 cutoff ShowTopUpChange is false")]
    [TestCase("2026-08-01", true, TestName = "On August 2026 cutoff ShowTopUpChange is true")]
    [TestCase("2027-01-01", true, TestName = "After August 2026 cutoff ShowTopUpChange is true")]
    public async Task Then_Sets_ShowTopUpChange_Based_On_Date(string nowDate, bool expectedShowTopUpChange)
    {
        _currentTime.Setup(x => x.Now).Returns(DateTime.Parse(nowDate));
        _accountApiClient.Setup(c => c.GetAccount(AccountId))
            .ReturnsAsync(new AccountDetailViewModel
            {
                ApprenticeshipEmployerType = "Levy"
            });
        _mediator.Setup(m => m.Send(It.IsAny<GetAccountFinanceOverviewQuery>(), CancellationToken.None))
            .ReturnsAsync(new GetAccountFinanceOverviewResponse());

        var response = await _orchestrator.Index(HashedAccountId, new ClaimsIdentity(new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "UserId"),
            new(ClaimTypes.Email, "UserEmail")
        }));

        response.Data.ShowTopUpChange.Should().Be(expectedShowTopUpChange);
    }

}