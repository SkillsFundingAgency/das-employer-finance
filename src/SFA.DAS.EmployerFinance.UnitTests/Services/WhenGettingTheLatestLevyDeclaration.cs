using SFA.DAS.EmployerFinance.Data.Contracts;
using SFA.DAS.EmployerFinance.Interfaces;
using SFA.DAS.EmployerFinance.Services;
using SFA.DAS.EmployerFinance.Services.Contracts;

namespace SFA.DAS.EmployerFinance.UnitTests.Services;

public class WhenGettingTheLatestLevyDeclaration
{
    private const long AccountId = 10;

    [TestCase("2026-04-01", "25-26", "24-25", 1)]
    [TestCase("2026-04-19", "25-26", "24-25", 1)]
    [TestCase("2026-04-20", "26-27", "25-26", 1)]
    [TestCase("2026-04-30", "26-27", "25-26", 1)]
    [TestCase("2026-05-01", "26-27", "25-26", 2)]
    [TestCase("2026-12-02", "26-27", "25-26", 9)]
    public async Task ThenThePayrollWindowFollowsTheCurrentDate(
        string date,
        string currentPayrollYear,
        string previousPayrollYear,
        int currentPayrollMonth)
    {
        var currentDateTime = new Mock<ICurrentDateTime>();
        currentDateTime.Setup(x => x.Now).Returns(DateTime.Parse(date));
        var repository = new Mock<IDasLevyRepository>();
        repository
            .Setup(x => x.GetLatestLevyDeclarationTotal(AccountId, currentPayrollYear, previousPayrollYear, currentPayrollMonth))
            .ReturnsAsync(125.5m);
        var service = new DasLevyService(
            Mock.Of<ITransactionRepository>(),
            Mock.Of<IHmrcDateService>(),
            repository.Object,
            currentDateTime.Object);

        var result = await service.GetLatestLevyDeclaration(AccountId);

        result.Should().Be(125.5m);
        repository.Verify(
            x => x.GetLatestLevyDeclarationTotal(AccountId, currentPayrollYear, previousPayrollYear, currentPayrollMonth),
            Times.Once);
    }
}
