using DSaladin.Frnq.Api.Auth;
using DSaladin.Frnq.Api.Investment;
using DSaladin.Frnq.Api.Quote.Providers;
using DSaladin.Frnq.Api.Result;
using Microsoft.EntityFrameworkCore;

namespace DSaladin.Frnq.Api.Quote;

public class QuoteManagement(AuthManagement authManagement, DatabaseContext databaseContext, ProviderRegistry registry, DatabaseProvider databaseProvider)
{
	private readonly Guid userId = authManagement.GetCurrentUserId();

	public async Task<ApiResponse<List<QuoteModel>>> SearchQuotesAsync(string query, string providerId = "yahoo-finance", CancellationToken cancellationToken = default)
	{
		IFinanceProvider? financeProvider = registry.GetProvider(providerId);

		if (financeProvider is null)
			return ApiResponse.Create(ResponseCodes.Quote.ProviderNotFound, System.Net.HttpStatusCode.BadRequest);

		IEnumerable<QuoteModel> results = await financeProvider.SearchAsync(query, cancellationToken);

		// Ignoring CA1862 because of EF Core query translation limitations
#pragma warning disable CA1862 // Use the 'StringComparison' method overloads to perform case-insensitive string comparisons
		// Flavor the results with quotes from the database that match the query (quote symbol, name or custom name)
		// The results should use custom names if they exist
		// and the results should be above the ones from the external provider

		List<QuoteModel> dbQuotes = await databaseContext.Quotes
			.AsNoTracking()
			.Include(q => q.Names.Where(n => n.UserId == userId))
			.Where(q => q.ProviderId == providerId && (q.Symbol.ToLower().Contains(query.ToLower()) || q.Name.ToLower().Contains(query.ToLower()) ||
				q.Names.Any(n => n.UserId == userId && n.CustomName.ToLower().Contains(query.ToLower()))))
			.ToListAsync(cancellationToken);
#pragma warning restore CA1862 // Use the 'StringComparison' method overloads to perform case-insensitive string comparisons

		// Use custom names from the database quotes if they exist
		foreach (QuoteModel dbQuote in dbQuotes)
		{
			QuoteName? customName = dbQuote.Names.FirstOrDefault();

			if (customName is not null)
				dbQuote.Name = customName.CustomName;
		}

		// Filter external results to exclude symbols already present in dbQuotes
		HashSet<string> existingSymbols = [.. dbQuotes.Select(q => q.Symbol)];
		IEnumerable<QuoteModel> externalResults = results.Where(r => !existingSymbols.Contains(r.Symbol));
		results = dbQuotes.Concat(externalResults);

		return ApiResponse.Create(results.ToList(), System.Net.HttpStatusCode.OK);
	}

	public async Task<QuoteModel?> GetQuoteAsync(int quoteId, CancellationToken cancellationToken)
	{
		return await databaseContext.Quotes.FirstOrDefaultAsync(q => q.Id == quoteId, cancellationToken);
	}

	public async Task<QuoteModel?> GetQuoteAsync(string providerId, string symbol, CancellationToken cancellationToken)
	{
		return await databaseContext.Quotes.FirstOrDefaultAsync(q => q.ProviderId == providerId && q.Symbol == symbol, cancellationToken);
	}

	public async Task<QuoteModel?> GetQuoteAsync(InvestmentDto investment, CancellationToken cancellationToken)
	{
		if (investment.QuoteId > 0)
			return await GetQuoteAsync(investment.QuoteId, cancellationToken);

		if (!string.IsNullOrEmpty(investment.ProviderId) && !string.IsNullOrEmpty(investment.QuoteSymbol))
			return await GetQuoteAsync(investment.ProviderId, investment.QuoteSymbol, cancellationToken);

		return null;
	}

	public async Task<ApiResponse<QuoteModel>> GetOrAddQuoteAsync(string providerId, string symbol, CancellationToken cancellationToken)
	{
		QuoteModel? quote = await databaseProvider.GetQuoteAsync(providerId, symbol, cancellationToken);
		if (quote is not null)
			return ApiResponse.Create(quote, System.Net.HttpStatusCode.OK);

		IFinanceProvider? financeProvider = registry.GetProvider(providerId);

		if (financeProvider is null)
			return ApiResponse.Create(ResponseCodes.Quote.ProviderNotFound, System.Net.HttpStatusCode.BadRequest);

		quote = await financeProvider.GetQuoteAsync(symbol, cancellationToken);

		if (quote is null)
			return ApiResponse.Create(ResponseCodes.Quote.SymbolNotFound, System.Net.HttpStatusCode.NotFound);

		await databaseProvider.AddOrUpdateQuoteAsync(quote, cancellationToken);
		return ApiResponse.Create(quote, System.Net.HttpStatusCode.OK);
	}

	public async Task<ApiResponse<List<QuotePrice>>> GetHistoricalPricesAsync(string providerId, string symbol, DateTime from, DateTime to, CancellationToken cancellationToken)
	{
		if (from > to)
			return ApiResponse.Create(ResponseCodes.Quote.InvalidDateRange, System.Net.HttpStatusCode.BadRequest);

		ApiResponse<QuoteModel> quoteResponse = await GetOrAddQuoteAsync(providerId, symbol, cancellationToken);

		if (quoteResponse.Failed)
			return new ApiResponseBuilder(quoteResponse);

		return await GetHistoricalPricesAsync(quoteResponse.Value.Id, from, to, cancellationToken);
	}

	public async Task<ApiResponse<List<QuotePrice>>> GetHistoricalPricesAsync(int quoteId, DateTime from, DateTime to, CancellationToken cancellationToken)
	{
		QuoteModel? quote = await databaseProvider.GetQuoteAsync(quoteId, cancellationToken);

		if (quote is null)
			return ApiResponse.Create(ResponseCodes.Quote.SymbolNotFound, System.Net.HttpStatusCode.NotFound);

		List<QuotePrice> dbPrices = await databaseContext.QuotePrices
			.Where(p => p.QuoteId == quoteId && p.Date >= from && p.Date <= to)
			.ToListAsync(cancellationToken);
#if DEBUG
		if (quote.LastUpdatedPrices < DateTime.UtcNow.AddMinutes(-60))
#else
		if (quote.LastUpdatedPrices < DateTime.UtcNow.AddMinutes(-1))
#endif
		{
			// Always request the full range, because the provider changes past prices as well (current day, splits)
			QuotePrice? oldestStored = dbPrices.MinBy(p => p.Date);
			DateTime? oldestDay = oldestStored?.Date.Date;
			decimal? oldestAdjustedClose = oldestStored?.AdjustedClose;

			ApiResponse<IEnumerable<QuotePrice>> externalPricesResponse = await GetExternalHistoricalPricesAsync(quote, from, to, cancellationToken);

			// Fetched prices come first, so that they win over stored ones below
			if (externalPricesResponse.Success)
			{
				dbPrices.InsertRange(0, externalPricesResponse.Value);

				// A split or dividend changes all earlier prices, so the stored ones from before the range need an update too
				decimal? newAdjustedClose = externalPricesResponse.Value.FirstOrDefault(p => p.Date.Date == oldestDay)?.AdjustedClose;
				if (HasChanged(oldestAdjustedClose, newAdjustedClose))
					await UpdatePricesBeforeAsync(quote, from, cancellationToken);
			}
		}

		List<QuotePrice> allCombined = [.. dbPrices
			.GroupBy(p => p.Date.Date)
			.Select(g => g.First())
			.Where(p => p.Date >= from && p.Date <= to)
			.OrderBy(p => p.Date)];

		return ApiResponse.Create(allCombined, System.Net.HttpStatusCode.OK);
	}

	private static bool HasChanged(decimal? oldPrice, decimal? newPrice)
	{
		const decimal tolerance = 0.0001m;
		return oldPrice > 0 && newPrice is not null && Math.Abs(newPrice.Value / oldPrice.Value - 1) > tolerance;
	}

	private async Task UpdatePricesBeforeAsync(QuoteModel quote, DateTime end, CancellationToken cancellationToken)
	{
		DateTime? firstStored = await databaseContext.QuotePrices
			.Where(p => p.QuoteId == quote.Id && p.Date < end)
			.MinAsync(p => (DateTime?)p.Date, cancellationToken);

		if (firstStored.HasValue)
			await GetExternalHistoricalPricesAsync(quote, firstStored.Value.Date, end, cancellationToken);
	}

	private async Task<ApiResponse<IEnumerable<QuotePrice>>> GetExternalHistoricalPricesAsync(QuoteModel quote, DateTime fetchStart, DateTime fetchEnd, CancellationToken cancellationToken)
	{
		if (fetchStart > fetchEnd)
			return ApiResponse.Create<IEnumerable<QuotePrice>>([], System.Net.HttpStatusCode.OK);

		IFinanceProvider? financeProvider = registry.GetProvider(quote.ProviderId);

		if (financeProvider is null)
			return ApiResponse.Create<IEnumerable<QuotePrice>>(ResponseCodes.Quote.ProviderNotFound, System.Net.HttpStatusCode.BadRequest);

		IEnumerable<QuotePrice> fetched = await financeProvider.GetHistoricalPricesAsync(quote.Symbol, fetchStart, fetchEnd, cancellationToken);

		if (!fetched.Any())
			return ApiResponse.Create<IEnumerable<QuotePrice>>([], System.Net.HttpStatusCode.OK);

		foreach (QuotePrice p in fetched)
			p.QuoteId = quote.Id;

		await databaseProvider.AddOrUpdateQuotePricesAsync(fetched.ToList(), cancellationToken);
		return ApiResponse.Create(fetched, System.Net.HttpStatusCode.OK);
	}

	public async Task<ApiResponse> UpdateCustomNameAsync(int quoteId, string customName, CancellationToken cancellationToken)
	{
		QuoteModel? quote = await databaseContext.Quotes.FirstOrDefaultAsync(q => q.Id == quoteId, cancellationToken);

		if (quote is null)
			return ApiResponses.NotFound404;

		QuoteName? existingName = await databaseContext.QuoteNames.FirstOrDefaultAsync(n => n.UserId == userId && n.QuoteId == quoteId, cancellationToken);
		if (existingName is null)
		{
			existingName = new QuoteName
			{
				UserId = userId,
				QuoteId = quoteId,
				CustomName = customName
			};
			await databaseContext.QuoteNames.AddAsync(existingName, cancellationToken);
		}
		else
			existingName.CustomName = customName;

		await databaseContext.SaveChangesAsync(cancellationToken);
		return ApiResponses.NoContent204;
	}

	public async Task<ApiResponse> DeleteCustomNameAsync(int quoteId, CancellationToken cancellationToken)
	{
		QuoteModel? quote = await databaseContext.Quotes.FirstOrDefaultAsync(q => q.Id == quoteId, cancellationToken);

		if (quote is null)
			return ApiResponses.NotFound404;

		QuoteName? existingName = await databaseContext.QuoteNames.FirstOrDefaultAsync(n => n.UserId == userId && n.QuoteId == quoteId, cancellationToken);

		if (existingName is not null)
		{
			databaseContext.QuoteNames.Remove(existingName);
			await databaseContext.SaveChangesAsync(cancellationToken);
		}

		return ApiResponses.NoContent204;
	}
}