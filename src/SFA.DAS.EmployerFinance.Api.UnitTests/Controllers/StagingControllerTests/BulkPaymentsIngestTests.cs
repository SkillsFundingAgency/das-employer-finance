using AutoMapper;
using Microsoft.AspNetCore.Http;
using SFA.DAS.EmployerFinance.Api.Controllers;
using SFA.DAS.EmployerFinance.Api.Orchestrators;
using SFA.DAS.EmployerFinance.Commands.BulkPaymentsIngest;
using SFA.DAS.EmployerFinance.Models.PaymentStaging;

namespace SFA.DAS.EmployerFinance.Api.UnitTests.Controllers.StagingControllerTests;

public class BulkPaymentsIngestTests
{
    private PaymentsController _stagingController;
    private Mock<IMediator> _mediator;
    private Mock<ILogger<StagingOrchestrator>> _logger;
    private Mock<IMapper> _mapper;

    [SetUp]
    public void Arrange()
    {
        _mediator = new Mock<IMediator>();
        _logger = new Mock<ILogger<StagingOrchestrator>>();
        _mapper = new Mock<IMapper>();

        var orchestrator = new StagingOrchestrator(_mediator.Object, _logger.Object);
        _stagingController = new PaymentsController(orchestrator, new PaymentOrchestrator(_mediator.Object));
    }

    [Test]
    public async Task BulkPaymentsIngest_ReturnsCreated_WhenOrchestratorSucceeds()
    {
        // Arrange
        var payments = new List<PaymentStagingModel>
        {
            new PaymentStagingModel
            {
                PaymentId = Guid.NewGuid(),
                AccountId = 123,
                Ukprn = 12345678,
                Uln = 1234567890,
                ApprenticeshipId = 456,
                CollectionPeriodId = "R01",
                DeliveryPeriodMonth = 1,
                DeliveryPeriodYear = 2025,
                CollectionPeriodMonth = 1,
                CollectionPeriodYear = 2025,
                Amount = 100
            }
        };

        var request = new BulkPaymentsRequest
        {
            Payments = payments
        };

        var response = new BulkPaymentsIngestResponse
        {
            IsSuccess = true,
            InsertedCount = 1,
            PaymentIds = payments.Select(p => p.PaymentId).ToList()
        };

        _mediator
            .Setup(m => m.Send(It.IsAny<BulkPaymentsIngestCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);

        // Act
        var result = await _stagingController.BulkPaymentsIngest(request);

        // Assert
        result.Should().BeOfType<ObjectResult>();

        var objectResult = result as ObjectResult;
        objectResult!.StatusCode.Should().Be(StatusCodes.Status201Created);
    }

    [Test]
    public async Task BulkPaymentsIngest_ReturnsBadRequest_WhenPaymentsIsNull()
    {
        // Act
        var result = await _stagingController.BulkPaymentsIngest(null);

        // Assert
        result.Should().BeOfType<BadRequestObjectResult>();

        var badRequest = result as BadRequestObjectResult;
        badRequest!.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
    }

    [Test]
    public async Task BulkPaymentsIngest_ReturnsBadRequest_WhenValidationErrorsExist()
    {
        var request = new BulkPaymentsRequest
        {
            Payments = [new PaymentStagingModel { PaymentId = Guid.NewGuid() }]
        };

        var validationErrors = new List<string>
        {
            "Payments[0].ApprenticeshipId|ApprenticeshipId is mandatory and must be > 0."
        };

        _mediator
            .Setup(m => m.Send(It.IsAny<BulkPaymentsIngestCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BulkPaymentsIngestResponse
            {
                HasValidationErrors = true,
                ValidationErrors = validationErrors
            });

        var result = await _stagingController.BulkPaymentsIngest(request);

        result.Should().BeOfType<BadRequestObjectResult>();
        var badRequest = (BadRequestObjectResult)result;
        badRequest.Value.Should().BeEquivalentTo(validationErrors);
    }

    [Test]
    public async Task BulkPaymentsIngest_ReturnsInternalServerError_WhenOrchestratorFails()
    {
        // Arrange
        var payments = new List<PaymentStagingModel>
        {
            new PaymentStagingModel
            {
                PaymentId = Guid.NewGuid(),
                Amount = 100,
                AccountId = 123,
                Ukprn = 45678901,
                Uln = 9876543210,
                ApprenticeshipId = 12345,
                CollectionPeriodId = "R01",
                DeliveryPeriodMonth = 1,
                DeliveryPeriodYear = 2026,
                CollectionPeriodMonth = 1,
                CollectionPeriodYear = 2026
            }
        };

        var request = new BulkPaymentsRequest
        {
            Payments = payments
        };

        var response = new BulkPaymentsIngestResponse
        {
            IsSuccess = false
        };

        _mediator
            .Setup(m => m.Send(It.IsAny<BulkPaymentsIngestCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);

        // Act
        var result = await _stagingController.BulkPaymentsIngest(request);

        // Assert
        result.Should().BeOfType<ObjectResult>();

        var objectResult = (ObjectResult)result;
        objectResult.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
    }
}