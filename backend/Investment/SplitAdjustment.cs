using DSaladin.Frnq.Api.Quote;
using Microsoft.EntityFrameworkCore;

namespace DSaladin.Frnq.Api.Investment;

/// <summary>
/// Converts buys and sells from before a stock split into today's shares. The finance provider does the same
/// with its price history. Only the returned copies are changed, stored investments always stay as entered.
/// </summary>
public class SplitAdjustment(DatabaseContext databaseContext)
{
	public async Task<List<InvestmentModel>> AdjustAsync(List<InvestmentModel> investments, CancellationToken cancellationToken)
	{
		List<int> quoteIds = [.. investments.Select(i => i.QuoteId).Distinct()];

		List<int> splitQuoteIds = await databaseContext.QuotePrices
			.Where(p => quoteIds.Contains(p.QuoteId) && p.SplitRatio != null)
			.Select(p => p.QuoteId)
			.Distinct()
			.ToListAsync(cancellationToken);

		if (splitQuoteIds.Count == 0)
			return investments;

		ILookup<int, QuotePrice> prices = (await databaseContext.QuotePrices
			.AsNoTracking()
			.Where(p => splitQuoteIds.Contains(p.QuoteId))
			.OrderBy(p => p.Date)
			.ToListAsync(cancellationToken))
			.ToLookup(p => p.QuoteId);

		return [.. investments.Select(i => Adjust(i, [.. prices[i.QuoteId]]))];
	}

	/// <param name="investment">The investment as entered by the user.</param>
	/// <param name="prices">The price history of the quote in ascending order.</param>
	public static InvestmentModel Adjust(InvestmentModel investment, IReadOnlyList<QuotePrice> prices)
	{
		if (investment.Type == InvestmentType.Dividend)
			return investment;

		DateTime day = investment.Date.Date;
		List<decimal> laterSplits = [.. prices.Where(p => p.SplitRatio != null && p.Date.Date > day).Select(p => p.SplitRatio!.Value)];
		if (laterSplits.Count == 0)
			return investment;

		decimal ratio = GetMissingRatio(investment.PricePerUnit, GetPrice(prices, day), laterSplits);
		if (ratio == 1)
			return investment;

		// Rounding keeps e.g. 30 shares after a 1:3 split at exactly 10. The total price stays the same.
		decimal amount = Math.Round(investment.Amount * ratio, 8);
		if (amount == 0)
			return investment;

		return new InvestmentModel
		{
			Id = investment.Id,
			UserId = investment.UserId,
			QuoteId = investment.QuoteId,
			Date = investment.Date,
			Type = investment.Type,
			Amount = amount,
			PricePerUnit = investment.Amount * investment.PricePerUnit / amount,
			TotalFees = investment.TotalFees,
			ExcludeFromForecast = investment.ExcludeFromForecast,
			Quote = investment.Quote
		};
	}

	/// <summary>
	/// The user may have corrected the investment by hand after some or all of the splits. The entered price
	/// shows which splits are still missing: it is compared with the price of that day before each split.
	/// </summary>
	private static decimal GetMissingRatio(decimal enteredPrice, decimal? adjustedPrice, List<decimal> laterSplits)
	{
		decimal allSplits = laterSplits.Aggregate(1m, (ratio, split) => ratio * split);

		if (enteredPrice <= 0 || adjustedPrice is null or <= 0)
			return allSplits;

		List<decimal> candidates = [allSplits];
		foreach (decimal split in laterSplits)
			candidates.Add(candidates[^1] / split);

		// The last one is 1 except for rounding differences
		candidates[^1] = 1;

		return candidates.MinBy(ratio => Math.Abs(Math.Log((double)(enteredPrice / (adjustedPrice.Value * ratio)))));
	}

	private static decimal? GetPrice(IReadOnlyList<QuotePrice> prices, DateTime day)
	{
		return (prices.LastOrDefault(p => p.Date.Date <= day) ?? prices.FirstOrDefault())?.Close;
	}
}
