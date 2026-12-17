using System.Net;
using Allure.Xunit.Attributes;
using DSaladin.Frnq.Api.Auth;
using DSaladin.Frnq.Api.GeneralFee;
using DSaladin.Frnq.Api.Investment;
using DSaladin.Frnq.Api.Position;
using DSaladin.Frnq.Api.Quote;
using DSaladin.Frnq.Api.Result;
using DSaladin.Frnq.Api.Testing.Infrastructure;
using Moq;
using Xunit;

namespace DSaladin.Frnq.Api.Testing.Tests;

[AllureSuite("Portfolio Correctness")]
public class PortfolioCorrectness : TestBase
{
	private const int QuoteId = 900;
	private List<QuotePrice> providerPrices = [];

	private static DateTime Day(int day, int hour = 0) => new(2026, 3, day, hour, 0, 0, DateTimeKind.Utc);
	private static QuotePrice Price(int day, decimal close) => new() { QuoteId = QuoteId, Date = Day(day, 8), Close = close, AdjustedClose = close, Currency = "CHF" };

	private static QuotePrice Split(QuotePrice price, decimal ratio)
	{
		price.SplitRatio = ratio;
		return price;
	}

	private static QuotePrice Copy(QuotePrice price)
	{
		QuotePrice copy = Price(price.Date.Day, price.Close);
		copy.SplitRatio = price.SplitRatio;
		return copy;
	}

	private async Task<UserModel> Setup()
	{
		FinanceProviderMock
			.Setup(p => p.GetHistoricalPricesAsync(It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((string _, DateTime from, DateTime to, CancellationToken _) => [.. providerPrices.Where(p => p.Date >= from && p.Date <= to).Select(Copy)]);

		DbContext.Investments.RemoveRange(DbContext.Investments);
		DbContext.GeneralFees.RemoveRange(DbContext.GeneralFees);
		DbContext.Quotes.Add(new QuoteModel { Id = QuoteId, ProviderId = "yahoo-finance", Symbol = "TEST", Name = "Test", Currency = "CHF" });
		await DbContext.SaveChangesAsync();

		UserModel user = await DataSeeder.GetTestUser(DbContext);
		Authenticate(user);
		return user;
	}

	private async Task<InvestmentModel> Add(UserModel user, InvestmentType type, DateTime date, decimal amount, decimal price = 0, decimal fees = 0)
	{
		InvestmentModel investment = new() { UserId = user.Id, QuoteId = QuoteId, Type = type, Date = date, Amount = amount, PricePerUnit = price, TotalFees = fees };
		DbContext.Investments.Add(investment);
		await DbContext.SaveChangesAsync();
		return investment;
	}

	private async Task<PositionsResponse> GetPositions(int toDay, int? fromDay = null)
	{
		ApiResponse<PositionsResponse> response = await ApiInterface.Positions.GetPositions(fromDay.HasValue ? Day(fromDay.Value) : null, Day(toDay));
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		return response.Value!;
	}

	private async Task AllowPriceRefresh()
	{
		DbContext.ChangeTracker.Clear();
		DbContext.Quotes.Single(q => q.Id == QuoteId).LastUpdatedPrices = DateTime.UtcNow.AddDays(-1);
		await DbContext.SaveChangesAsync();
	}

	[Fact]
	public async Task StoredPriceIsUpdatedWhenProviderReturnsNewPriceWithSameTimestamp()
	{
		UserModel user = await Setup();
		await Add(user, InvestmentType.Buy, Day(2), 10, 100);

		providerPrices = [Price(2, 100)];
		Assert.Equal(100m, (await GetPositions(2)).Snapshots.Single().MarketPricePerUnit);

		providerPrices = [Price(2, 110), Price(3, 111)];
		await AllowPriceRefresh();

		Assert.Equal([110m, 111m], (await GetPositions(3)).Snapshots.Select(s => s.MarketPricePerUnit));
		Assert.Equal(2, DbContext.QuotePrices.Count(p => p.QuoteId == QuoteId));
	}

	[Theory]
	[InlineData(10, 1000)] // entered as bought, split is missing
	[InlineData(100, 100)] // already corrected by hand
	public async Task SplitIsAppliedOnlyIfMissing(decimal amount, decimal price)
	{
		UserModel user = await Setup();
		InvestmentModel buy = await Add(user, InvestmentType.Buy, Day(2), amount, price, 10);
		await Add(user, InvestmentType.Sell, Day(4), 50, 110);

		// The provider returns the whole history adjusted for the split
		providerPrices = [Price(2, 102), Price(3, 105), Split(Price(4, 110), 10)];

		List<PositionSnapshot> snapshots = (await GetPositions(4)).Snapshots;

		Assert.Equal([10200m, 10500m, 5500m], snapshots.Select(s => s.CurrentValue));
		Assert.Equal([10010m, 10010m, 5005m], snapshots.Select(s => s.Invested));
		Assert.Equal(50m, snapshots[2].Amount);
		Assert.Equal(990m, snapshots[2].TotalProfit);

		// The entered values stay untouched
		InvestmentViewDto stored = (await ApiInterface.Investments.GetInvestmentById(buy.Id)).Value!;
		Assert.Equal(amount, stored.Amount);
		Assert.Equal(price, stored.PricePerUnit);
	}

	[Fact]
	public async Task SplitOfStoredPricesIsDetectedOnNextUpdate()
	{
		UserModel user = await Setup();
		await Add(user, InvestmentType.Buy, Day(2), 10, 1000);

		providerPrices = [Price(2, 1000), Price(3, 1050)];
		Assert.Equal(10500m, (await GetPositions(3)).Snapshots.Last().CurrentValue);

		providerPrices = [Price(2, 100), Price(3, 105), Split(Price(4, 110), 10)];
		await AllowPriceRefresh();
		Assert.Equal([10000m, 10500m, 11000m], (await GetPositions(4)).Snapshots.Select(s => s.CurrentValue));
	}

	[Fact]
	public async Task StoredPricesBeforeFirstInvestmentAreUpdatedAfterSplit()
	{
		UserModel user = await Setup();
		await Add(user, InvestmentType.Buy, Day(4), 10, 1000);
		DbContext.QuotePrices.AddRange(Price(2, 980), Price(3, 990), Price(4, 1000));
		await DbContext.SaveChangesAsync();

		providerPrices = [Price(2, 98), Price(3, 99), Price(4, 100), Split(Price(5, 101), 10)];
		Assert.Equal(10100m, (await GetPositions(5)).Snapshots.Last().CurrentValue);

		DbContext.ChangeTracker.Clear();
		Assert.Equal([98m, 99m, 100m, 101m], DbContext.QuotePrices.Where(p => p.QuoteId == QuoteId).OrderBy(p => p.Date).Select(p => p.Close));

		// Without another change, only the needed range is requested
		FinanceProviderMock.Invocations.Clear();
		await AllowPriceRefresh();
		await GetPositions(5);
		FinanceProviderMock.Verify(p => p.GetHistoricalPricesAsync(It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Once);
	}

	[Fact]
	public async Task SplitChangesSharesAvailableForSell()
	{
		UserModel user = await Setup();
		InvestmentModel buy = await Add(user, InvestmentType.Buy, Day(2), 30, 100);
		providerPrices = [Price(2, 300), Split(Price(3, 300), 1m / 3)];
		await GetPositions(3);

		Assert.Equal(HttpStatusCode.BadRequest, (await CreateSell(Day(4), 10.01m)).StatusCode);
		Assert.Equal(HttpStatusCode.Created, (await CreateSell(Day(4), 10)).StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, (await ApiInterface.Investments.DeleteInvestment(buy.Id)).StatusCode);
	}

	[Theory]
	[InlineData(1200, 40)] // as bought, both splits missing
	[InlineData(300, 10)] // corrected after the first split only
	[InlineData(30, 1)] // corrected after both
	public void SeveralSplitsAreComparedWithEnteredPrice(decimal enteredPrice, decimal expectedRatio)
	{
		InvestmentModel buy = new() { Type = InvestmentType.Buy, Date = Day(2), Amount = 1, PricePerUnit = enteredPrice };

		InvestmentModel adjusted = SplitAdjustment.Adjust(buy, [Price(2, 31), Split(Price(5, 32), 4), Split(Price(9, 33), 10)]);

		Assert.Equal(expectedRatio, adjusted.Amount);
		Assert.Equal(30m, adjusted.PricePerUnit);
	}

	[Theory]
	[InlineData(10, 1, 10)]
	[InlineData(3, 2, 1.5)]
	[InlineData(1, 8, 0.125)]
	[InlineData(105, 100, 1.05)]
	public void RealSplitsAreRecognised(decimal numerator, decimal denominator, decimal ratio)
	{
		Assert.Equal(ratio, Frnq.Api.Quote.Providers.YahooFinanceProvider.GetSplitRatio(numerator, denominator));
	}

	[Theory]
	[InlineData(1281, 1000)] // GE HealthCare spin-off
	[InlineData(2002, 1000)] // Google class C shares
	[InlineData(1, 1)]
	[InlineData(0, 1)]
	public void SpinOffsAreIgnored(decimal numerator, decimal denominator)
	{
		Assert.Null(Frnq.Api.Quote.Providers.YahooFinanceProvider.GetSplitRatio(numerator, denominator));
	}

	[Fact]
	public async Task DividendTaxAndFeesReduceProfit()
	{
		UserModel user = await Setup();
		await Add(user, InvestmentType.Buy, Day(2), 10, 100);
		await Add(user, InvestmentType.Dividend, Day(2), 100, fees: 35);
		providerPrices = [Price(2, 100)];

		PositionSnapshot snapshot = (await GetPositions(2)).Snapshots.Single();

		Assert.Equal(65m, snapshot.RealizedGain);
		Assert.Equal(65m, snapshot.RealizedCash);
		Assert.Equal(35m, snapshot.TotalFees);
	}

	[Fact]
	public async Task RealizedCashContainsNetSaleProceeds()
	{
		UserModel user = await Setup();
		await Add(user, InvestmentType.Buy, Day(2), 10, 100);
		await Add(user, InvestmentType.Sell, Day(3), 10, 150, 5);
		providerPrices = [Price(2, 100), Price(3, 150)];

		PositionSnapshot snapshot = (await GetPositions(3)).Snapshots.Last();

		Assert.Equal(1495m, snapshot.RealizedCash);
		Assert.Equal(495m, snapshot.TotalProfit);
	}

	[Fact]
	public async Task FeesBeforeFirstInvestmentAreIncludedWithoutRequestedStart()
	{
		UserModel user = await Setup();
		await Add(user, InvestmentType.Buy, Day(2), 10, 100);
		DbContext.GeneralFees.Add(new GeneralFeeModel { UserId = user.Id, Amount = 50, Date = Day(1), Description = "Account opening" });
		DbContext.GeneralFees.Add(new GeneralFeeModel { UserId = user.Id, Amount = 20, Date = Day(3), Description = "Custody" });
		await DbContext.SaveChangesAsync();

		PositionsResponse all = await GetPositions(3);
		Assert.Equal(70m, all.OverallFees);
		Assert.Equal([50m, 20m], all.OverallFeeDetails.OrderBy(f => f.Date).Select(f => f.Amount));

		Assert.Equal(20m, (await GetPositions(3, 2)).OverallFees);
	}

	[Fact]
	public async Task SellWithSameTimestampAsBuyIsAccepted()
	{
		UserModel user = await Setup();
		await Add(user, InvestmentType.Buy, Day(2), 10, 100);

		Assert.Equal(HttpStatusCode.Created, (await CreateSell(Day(2), 10)).StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, (await CreateSell(Day(2), 1)).StatusCode);
	}

	[Fact]
	public async Task DeletingSoldBuyIsRefusedUntilSellIsDeleted()
	{
		UserModel user = await Setup();
		InvestmentModel buy = await Add(user, InvestmentType.Buy, Day(2), 10, 100);
		InvestmentModel sell = await Add(user, InvestmentType.Sell, Day(3), 10, 100);

		ApiResponse refused = await ApiInterface.Investments.DeleteInvestment(buy.Id);
		Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
		Assert.Equal("INSUFFICIENT_HOLDINGS", refused.Code);

		Assert.Equal(HttpStatusCode.NoContent, (await ApiInterface.Investments.DeleteInvestment(sell.Id)).StatusCode);
		Assert.Equal(HttpStatusCode.NoContent, (await ApiInterface.Investments.DeleteInvestment(buy.Id)).StatusCode);
	}

	[Fact]
	public async Task InconsistentInvestmentsCanStillBeDeleted()
	{
		UserModel user = await Setup();
		InvestmentModel buy = await Add(user, InvestmentType.Buy, Day(2), 5, 100);
		await Add(user, InvestmentType.Sell, Day(3), 10, 100);

		Assert.Equal(HttpStatusCode.NoContent, (await ApiInterface.Investments.DeleteInvestment(buy.Id)).StatusCode);
	}

	private Task<ApiResponse> CreateSell(DateTime date, decimal amount) => ApiInterface.Investments.CreateInvestment(new InvestmentDto
	{
		QuoteId = QuoteId,
		Date = date,
		Type = InvestmentType.Sell,
		Amount = amount,
		PricePerUnit = 100,
		TotalFees = 0
	});
}
