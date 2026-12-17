using Allure.Xunit.Attributes;
using DSaladin.Frnq.Api.Quote;

namespace DSaladin.Frnq.Api.Testing.Tests;

[AllureSuite("Provider")]
public class YahooFinanceProvider: TestBase
{
	private readonly Frnq.Api.Quote.Providers.YahooFinanceProvider _provider = new();

	[Fact]
	public async Task GetQuoteValid()
	{
		QuoteModel? quote = await _provider.GetQuoteAsync("AAPL", CancellationToken.None);

		Assert.NotNull(quote);
		Assert.Equal("AAPL", quote.Symbol);
		Assert.NotEmpty(quote.Name);
	}

	[Fact]
	public async Task GetQuoteInvalid()
	{
		QuoteModel? quote = await _provider.GetQuoteAsync("NONEXISTENT_SYMBOL_12345", CancellationToken.None);

		Assert.Null(quote);
	}

	[Fact]
	public async Task SearchValid()
	{
		IEnumerable<QuoteModel> results = await _provider.SearchAsync("Apple", CancellationToken.None);

		Assert.NotNull(results);
		Assert.NotEmpty(results);
		Assert.Contains(results, q => q.Symbol == "AAPL");
	}

	[Fact]
	public async Task GetHistoricalPricesContainsSplits()
	{
		IEnumerable<QuotePrice> nvidia = await _provider.GetHistoricalPricesAsync("NVDA", new DateTime(2024, 6, 3), new DateTime(2024, 6, 14), CancellationToken.None);
		QuotePrice split = Assert.Single(nvidia, p => p.SplitRatio != null);
		Assert.Equal(10m, split.SplitRatio);
		Assert.Equal(new DateTime(2024, 6, 10), split.Date.Date);

		// Reported as a 1281:1000 split, but it was a spin-off
		IEnumerable<QuotePrice> generalElectric = await _provider.GetHistoricalPricesAsync("GE", new DateTime(2023, 1, 2), new DateTime(2023, 1, 10), CancellationToken.None);
		Assert.NotEmpty(generalElectric);
		Assert.All(generalElectric, p => Assert.Null(p.SplitRatio));
	}
}
