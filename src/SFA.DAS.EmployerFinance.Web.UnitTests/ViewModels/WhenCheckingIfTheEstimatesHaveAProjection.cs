using SFA.DAS.EmployerFinance.Web.ViewModels;

namespace SFA.DAS.EmployerFinance.Web.UnitTests.ViewModels;

public class WhenCheckingIfTheEstimatesHaveAProjection
{
    [Test]
    public void ThenThereIsNoProjectionWhenItHasNeverBeenImported()
    {
        var model = new EstimatesViewModel { LastSuccessfulImportUtc = DateTime.MinValue };

        model.HasProjection.Should().BeFalse();
    }

    [Test]
    public void ThenThereIsNoProjectionWhenTheLastSuccessfulImportDateIsNotSet()
    {
        new EstimatesViewModel().HasProjection.Should().BeFalse();
    }

    [Test]
    public void ThenThereIsNoProjectionWhenTheImportDateIsTheMinimumRegardlessOfKind()
    {
        var model = new EstimatesViewModel { LastSuccessfulImportUtc = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc) };

        model.HasProjection.Should().BeFalse();
    }

    [Test]
    public void ThenThereIsNoProjectionWhenTheJobHasBeenUpdatedButNoImportHasCompleted()
    {
        var model = new EstimatesViewModel
        {
            LastUpdatedUtc = new DateTime(2026, 12, 22, 9, 30, 0, DateTimeKind.Utc),
            LastSuccessfulImportUtc = DateTime.MinValue
        };

        model.HasProjection.Should().BeFalse();
    }

    [Test]
    public void ThenThereIsAProjectionOnceItHasBeenImported()
    {
        var model = new EstimatesViewModel { LastSuccessfulImportUtc = new DateTime(2026, 11, 24, 9, 30, 0, DateTimeKind.Utc) };

        model.HasProjection.Should().BeTrue();
    }
}
