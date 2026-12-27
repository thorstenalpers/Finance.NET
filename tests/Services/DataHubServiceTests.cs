using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Finance.Net.Exceptions;
using Finance.Net.Services;
using Moq;
using Moq.Protected;
using NUnit.Framework;
using Polly;
using Polly.Registry;

namespace Finance.Net.Tests.Services;

[TestFixture]
[Category("Unit")]
public class DataHubServiceTests
{
    private Mock<IHttpClientFactory> _mockHttpClientFactory;
    private Mock<HttpMessageHandler> _mockHandler;
    private Mock<IReadOnlyPolicyRegistry<string>> _mockPolicyRegistry;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _mockHttpClientFactory = new Mock<IHttpClientFactory>();
        _mockHandler = new Mock<HttpMessageHandler>();
        _mockPolicyRegistry = new Mock<IReadOnlyPolicyRegistry<string>>();
        var realPolicy = Policy.Handle<Exception>().RetryAsync(1);
        _mockPolicyRegistry
            .Setup(registry => registry.Get<IAsyncPolicy>(Constants.DefaultHttpRetryPolicy))
            .Returns(realPolicy);

        _mockHandler
            .Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("") });
        _mockHttpClientFactory.Setup(e => e.CreateClient(It.IsAny<string>())).Returns(new HttpClient(_mockHandler.Object));
    }

    [Test]
    public void Constructor_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new DataHubService(
            null,
            _mockPolicyRegistry.Object));
        Assert.Throws<ArgumentNullException>(() => new DataHubService(
            _mockHttpClientFactory.Object,
            null));
    }

    [Test]
    public async Task GetNasdaqInstrumentsAsync_WithResponse_ReturnsResult()
    {
        // Arrange
        var filePath = Path.Combine(Directory.GetCurrentDirectory(), "TestData", "DataHub", "nasdaq-listed-symbols.csv");
        SetupHttpCsvFileResponse(filePath);
        var service = new DataHubService(
            _mockHttpClientFactory.Object,
            _mockPolicyRegistry.Object);

        // Act
        var result = await service.GetNasdaqInstrumentsAsync();

        // Assert
        Assert.That(result, Is.Not.Empty);
        Assert.That(result.All(e => !string.IsNullOrWhiteSpace(e.Name)));
        Assert.That(result.All(e => !string.IsNullOrWhiteSpace(e.Symbol)));
    }

    [Test]
    public async Task GetNasdaqInstrumentsAsync_ErrorResponse_Throws()
    {
        // Arrange
        _mockHandler
            .Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") });
        _mockHttpClientFactory.Setup(e => e.CreateClient(It.IsAny<string>())).Returns(new HttpClient(_mockHandler.Object));

        var service = new DataHubService(
            _mockHttpClientFactory.Object,
            _mockPolicyRegistry.Object);

        // Act + Assert
        var exception = await Assert.ThrowsAsync<FinanceNetException>(async () => await service.GetNasdaqInstrumentsAsync());
        Assert.That(exception.Message, Does.Contain("No instruments found"));
        Assert.That(exception.InnerException.Message, Does.Contain("404"));
    }

    [Test]
    public async Task GetNasdaqInstrumentsAsync_EmptyResponse_Throws()
    {
        // Arrange
        _mockHandler
            .Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(" ") });
        _mockHttpClientFactory.Setup(e => e.CreateClient(It.IsAny<string>())).Returns(new HttpClient(_mockHandler.Object));

        var service = new DataHubService(
            _mockHttpClientFactory.Object,
            _mockPolicyRegistry.Object);

        // Act + Assert
        var exception = await Assert.ThrowsAsync<FinanceNetException>(async () => await service.GetNasdaqInstrumentsAsync());
        Assert.That(exception.Message, Does.Contain("No instruments found"));
        Assert.That(exception.InnerException.Message, Does.Contain("has no column for"));
    }

    [Test]
    public async Task GetSp500InstrumentsAsync_WithResponse_ReturnsResult()
    {
        // Arrange
        var filePath = Path.Combine(Directory.GetCurrentDirectory(), "TestData", "DataHub", "constituents-financials.csv");
        SetupHttpCsvFileResponse(filePath);
        var service = new DataHubService(
            _mockHttpClientFactory.Object,
            _mockPolicyRegistry.Object);

        // Act
        var result = await service.GetSp500InstrumentsAsync();

        // Assert

        Assert.That(result, Is.Not.Empty);
        Assert.That(result.All(e => !string.IsNullOrWhiteSpace(e.Name)));
        Assert.That(result.All(e => !string.IsNullOrWhiteSpace(e.Symbol)));
        Assert.That(result.All(e => e.Price > 0));
        Assert.That(result.All(e => e.MarketCap > 0));
    }

    [Test]
    public async Task GetSp500InstrumentsAsync_WithoutPriceColumns_LeavesPriceFieldsNull()
    {
        // Arrange
        var filePath = Path.Combine(Directory.GetCurrentDirectory(), "TestData", "DataHub", "constituents-financials-without-prices.csv");
        SetupHttpCsvFileResponse(filePath);
        var service = new DataHubService(
            _mockHttpClientFactory.Object,
            _mockPolicyRegistry.Object);

        // Act
        var result = (await service.GetSp500InstrumentsAsync()).ToList();

        // Assert
        Assert.That(result, Has.Count.EqualTo(6));
        var tesla = result.Single(e => e.Symbol == "TSLA");
        Assert.That(tesla.Name, Is.EqualTo("Tesla, Inc."));
        Assert.That(tesla.Sector, Is.EqualTo("Automobile Manufacturers"));
        Assert.That(tesla.Price, Is.Null);
        Assert.That(tesla.PriceEarnings, Is.Null);
        Assert.That(tesla.DividendYield, Is.Null);
        Assert.That(tesla.EarningsShare, Is.Null);
        Assert.That(tesla.FiftyTwoWeekLow, Is.Null);
        Assert.That(tesla.FiftyTwoWeekHigh, Is.Null);
        Assert.That(tesla.MarketCap, Is.Null);
        Assert.That(tesla.EBITDA, Is.Null);
        Assert.That(tesla.PriceSales, Is.Null);
        Assert.That(tesla.PriceBook, Is.Null);
    }

    [Test]
    public async Task GetSp500InstrumentsAsync_WithoutSymbolColumn_Throws()
    {
        // Arrange
        _mockHandler
            .Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ticker,Name,Sector\nMMM,3M,Industrial Conglomerates\n") });
        _mockHttpClientFactory.Setup(e => e.CreateClient(It.IsAny<string>())).Returns(new HttpClient(_mockHandler.Object));

        var service = new DataHubService(
            _mockHttpClientFactory.Object,
            _mockPolicyRegistry.Object);

        // Act + Assert
        var exception = await Assert.ThrowsAsync<FinanceNetException>(async () => await service.GetSp500InstrumentsAsync());
        Assert.That(exception.InnerException.Message, Does.Contain("Symbol"));
    }

    [Test]
    public async Task GetSp500InstrumentsAsync_ErrorResponse_Throws()
    {
        // Arrange
        _mockHandler
            .Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") });
        _mockHttpClientFactory.Setup(e => e.CreateClient(It.IsAny<string>())).Returns(new HttpClient(_mockHandler.Object));
        _mockHttpClientFactory.Setup(e => e.CreateClient(It.IsAny<string>())).Returns(new HttpClient(_mockHandler.Object));

        var service = new DataHubService(
            _mockHttpClientFactory.Object,
            _mockPolicyRegistry.Object);

        // Act + Assert
        var exception = await Assert.ThrowsAsync<FinanceNetException>(async () => await service.GetSp500InstrumentsAsync());
        Assert.That(exception.Message, Does.Contain("No instruments found"));
        Assert.That(exception.InnerException.Message, Does.Contain("404"));
    }

    [Test]
    public async Task GetSp500InstrumentsAsync_EmptyResponse_Throws()
    {
        // Arrange
        _mockHandler
            .Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("") });
        _mockHttpClientFactory.Setup(e => e.CreateClient(It.IsAny<string>())).Returns(new HttpClient(_mockHandler.Object));
        _mockHttpClientFactory.Setup(e => e.CreateClient(It.IsAny<string>())).Returns(new HttpClient(_mockHandler.Object));

        var service = new DataHubService(
            _mockHttpClientFactory.Object,
            _mockPolicyRegistry.Object);

        // Act + Assert
        var exception = await Assert.ThrowsAsync<FinanceNetNoDataException>(async () => await service.GetSp500InstrumentsAsync());
        Assert.That(exception.Message, Does.Contain("returned no S&P 500 instruments"));
        Assert.That(exception.InnerException, Is.Null);
    }

    private void SetupHttpCsvFileResponse(string filePath)
    {
        var jsonContent = File.ReadAllText(filePath);
        _mockHandler
            .Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(jsonContent, Encoding.UTF8, "text/csv") });
        _mockHttpClientFactory.Setup(e => e.CreateClient(It.IsAny<string>())).Returns(new HttpClient(_mockHandler.Object));
    }
}
