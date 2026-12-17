using Microsoft.EntityFrameworkCore;

namespace DSaladin.Frnq.Api.Quote.Providers;

public class DatabaseProvider(DatabaseContext databaseContext)
{
	public string InternalId => "database";
	public string Name => "Database";

	public async Task<QuoteModel?> GetQuoteAsync(int quoteId, CancellationToken cancellationToken)
	{
		return await databaseContext.Quotes
			.FirstOrDefaultAsync(q => q.Id == quoteId, cancellationToken);
	}

	public async Task<QuoteModel?> GetQuoteAsync(string providerId, string symbol, CancellationToken cancellationToken)
	{
		return await databaseContext.Quotes
			.FirstOrDefaultAsync(q => q.ProviderId == providerId && q.Symbol == symbol, cancellationToken);
	}

	public async Task<IEnumerable<QuoteModel>> SearchAsync(string query, CancellationToken cancellationToken)
	{
		return await databaseContext.Quotes
			.AsNoTracking()
			.Where(q => q.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || q.Symbol.Contains(query, StringComparison.OrdinalIgnoreCase))
			.ToListAsync(cancellationToken);
	}

	public async Task<IEnumerable<QuotePrice>> GetHistoricalPricesAsync(int quoteId, DateTime from, DateTime to, CancellationToken cancellationToken)
	{
		return await databaseContext.QuotePrices
			.AsNoTracking()
			.Where(qp => qp.QuoteId == quoteId && qp.Date >= from && qp.Date <= to)
			.OrderBy(qp => qp.Date)
			.ToListAsync(cancellationToken);
	}

	public async Task<QuoteModel?> AddOrUpdateQuoteAsync(QuoteModel? quote, CancellationToken cancellationToken)
	{
		if (quote is null)
			return null;

		QuoteModel? existing = await GetQuoteAsync(quote.ProviderId, quote.Symbol, cancellationToken);

		if (existing is not null)
		{
			quote.Id = existing.Id;
			quote.LastUpdatedPrices = existing.LastUpdatedPrices;
			databaseContext.Entry(existing).CurrentValues.SetValues(quote);
		}
		else
			await databaseContext.Quotes.AddAsync(quote, cancellationToken);

		await databaseContext.SaveChangesAsync(cancellationToken);
		return quote;
	}

	public async Task AddOrUpdateQuotePricesAsync(IEnumerable<QuotePrice> prices, CancellationToken cancellationToken)
	{
		if (!prices.Any())
			return;

		QuoteModel? quote = await GetQuoteAsync(prices.First().QuoteId, cancellationToken);

		if (quote is null)
			return;

		// Get existing prices for the same dates (date only, ignoring time)
		List<DateTime> priceDates = prices.Select(x => x.Date.Date).Distinct().ToList();
		List<QuotePrice> existingPrices = await databaseContext.QuotePrices
			.Where(p => p.QuoteId == quote.Id && priceDates.Contains(p.Date.Date))
			.ToListAsync(cancellationToken);

		// Group existing prices by date (date only) to handle multiple entries per day
		Dictionary<DateTime, List<QuotePrice>> existingByDate = existingPrices
			.GroupBy(p => p.Date.Date)
			.ToDictionary(g => g.Key, g => g.ToList());

		List<QuotePrice> newPrices = [];

		// Use only the latest price per day from the provider
		foreach (QuotePrice price in prices.GroupBy(p => p.Date.Date).Select(g => g.MaxBy(p => p.Date)!))
		{
			if (!existingByDate.TryGetValue(price.Date.Date, out List<QuotePrice>? existingForDate))
			{
				newPrices.Add(price);
				continue;
			}

			// The provider keeps the same timestamp while a price is still changing during the day and
			// rewrites old prices after a split. Its latest answer therefore always replaces the stored price.
			QuotePrice existing = existingForDate.MaxBy(p => p.Date)!;
			existing.Date = price.Date;
			existing.Open = price.Open;
			existing.Close = price.Close;
			existing.Low = price.Low;
			existing.High = price.High;
			existing.AdjustedClose = price.AdjustedClose;
			existing.SplitRatio = price.SplitRatio;

			databaseContext.QuotePrices.RemoveRange(existingForDate.Where(p => p != existing));
		}

		if (newPrices.Count > 0)
			await databaseContext.QuotePrices.AddRangeAsync(newPrices, cancellationToken);

		if (string.IsNullOrEmpty(quote.Currency) && prices.First().Currency is not null)
			quote.Currency = prices.First().Currency;

		quote.LastUpdatedPrices = DateTime.UtcNow;
		databaseContext.Entry(quote).State = EntityState.Modified;

		await databaseContext.SaveChangesAsync(cancellationToken);
	}
}