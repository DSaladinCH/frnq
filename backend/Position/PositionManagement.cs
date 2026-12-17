using DSaladin.Frnq.Api.Auth;
using DSaladin.Frnq.Api.Investment;
using DSaladin.Frnq.Api.Quote;
using DSaladin.Frnq.Api.Result;
using DSaladin.Frnq.Api.GeneralFee;
using Microsoft.EntityFrameworkCore;

namespace DSaladin.Frnq.Api.Position;

public class PositionManagement(DatabaseContext databaseContext, IServiceProvider serviceProvider, AuthManagement authManagement, SplitAdjustment splitAdjustment)
{
	private readonly Guid userId = authManagement.GetCurrentUserId();

	public async Task<ApiResponse<PositionsResponse>> GetPositionsAsync(DateTime? from, DateTime? to, CancellationToken cancellationToken)
	{
		to ??= DateTime.UtcNow;

		to = DateTime.SpecifyKind(to.Value.Date.AddDays(1).AddTicks(-1), DateTimeKind.Utc);

		// Get all investments up to the requested 'to' date
		List<InvestmentModel> investments = await databaseContext.Investments
			.AsNoTracking()
			.Where(i => userId == i.UserId && i.Date <= to)
			.OrderBy(i => i.Date)
			.Include(i => i.Quote)
				.ThenInclude(q => q.Mappings.Where(m => m.UserId == userId))
					.ThenInclude(m => m.Group)
			.Include(i => i.Quote)
				.ThenInclude(q => q.Names.Where(n => n.UserId == userId))
			.ToListAsync(cancellationToken);

		// Get all quotes that have been invested in
		if (investments.Count == 0)
			return ApiResponse.Create(new PositionsResponse { Snapshots = [], Quotes = [] }, System.Net.HttpStatusCode.OK);

		DateTime calculationStart = investments.Min(i => i.Date.Date);
		bool allTime = from is null;
		from ??= calculationStart;
		from = DateTime.SpecifyKind(from.Value, DateTimeKind.Utc);
		if (from > to)
			return ApiResponse.Create("INVALID_DATE_RANGE", "The from date must not be after the to date.", System.Net.HttpStatusCode.BadRequest);

		HashSet<int> quoteIds = investments.Select(i => i.QuoteId).ToHashSet();

		// Update historical prices with any missing data. Always up to now, because a split changes all earlier prices.
		DateTime fetchEnd = to.Value > DateTime.UtcNow ? to.Value : DateTime.UtcNow;
		await Parallel.ForEachAsync(quoteIds, new ParallelOptions() { MaxDegreeOfParallelism = 2 }, async (quoteId, ct) =>
		{
			// Create a new scope for each parallel operation
			using IServiceScope scope = serviceProvider.CreateScope();
			QuoteManagement scopedQuoteManagement = scope.ServiceProvider.GetRequiredService<QuoteManagement>();

			await scopedQuoteManagement.GetHistoricalPricesAsync(quoteId, calculationStart, fetchEnd, ct);
		});

		investments = await splitAdjustment.AdjustAsync(investments, cancellationToken);

		// Get all prices up to the requested 'to' date
		List<QuotePrice> prices = await databaseContext.QuotePrices
			.AsNoTracking()
			.Where(qp => quoteIds.Contains(qp.QuoteId))
			.Where(qp => qp.Date >= calculationStart && qp.Date <= to)
			.ToListAsync(cancellationToken);

		Dictionary<int, Dictionary<DateTime, QuotePrice>> priceLookup = prices
			.GroupBy(qp => qp.QuoteId)
			.ToDictionary(
				g => g.Key,
				g => g.GroupBy(p => p.Date.Date)
					.ToDictionary(day => day.Key, day => day.OrderByDescending(p => p.Date).First()));

		List<PositionSnapshot> allSnapshots = [];
		IEnumerable<IGrouping<(Guid UserId, int QuoteId), InvestmentModel>> investmentGroups =
		investments.GroupBy(i => (i.UserId, i.QuoteId));

		foreach (IGrouping<(Guid UserId, int QuoteId), InvestmentModel> group in investmentGroups)
		{
			decimal totalFees = 0;           // lifetime fees for info
			decimal realizedCash = 0;        // net dividends + net sell proceeds
			decimal realizedGain = 0;        // actual profit from sells and dividends
			decimal totalInvestedCash = 0;   // all cash ever invested (including reinvested)
			Queue<(decimal Amount, decimal PricePerUnit)> lots = new();

			int invIndex = 0;
			List<InvestmentModel> invs = [.. group.InCalculationOrder()];
			QuoteModel quote = invs.First().Quote;
			QuotePrice? lastKnownPrice = null;

			for (DateTime day = calculationStart; day <= ((DateTime)to).Date; day = day.AddDays(1))
			{
				// Apply all investments on this day
				while (invIndex < invs.Count && invs[invIndex].Date.Date == day)
				{
					InvestmentModel inv = invs[invIndex];

					if (inv.Type == InvestmentType.Buy)
					{
						totalFees += inv.TotalFees;
						totalInvestedCash += (inv.Amount * inv.PricePerUnit) + inv.TotalFees;

						// track cost basis for remaining shares
						decimal effectivePrice = inv.PricePerUnit + (inv.TotalFees / inv.Amount);
						lots.Enqueue((inv.Amount, effectivePrice));
					}
					else if (inv.Type == InvestmentType.Sell)
					{
						decimal sellAmount = inv.Amount;
						decimal grossProceeds = sellAmount * inv.PricePerUnit;
						decimal netProceeds = grossProceeds - inv.TotalFees;

						realizedCash += netProceeds;
						totalFees += inv.TotalFees;

						// update remaining shares (FIFO) and track cost basis
						decimal toSell = sellAmount;
						decimal totalCostBasis = 0;
						while (toSell > 0 && lots.Count > 0)
						{
							(decimal Amount, decimal PricePerUnit) lot = lots.Peek();
							decimal used = Math.Min(lot.Amount, toSell);

							// Track the cost basis of shares being sold
							totalCostBasis += used * lot.PricePerUnit;

							if (used == lot.Amount)
							{
								lots.Dequeue();
							}
							else
							{
								lots.Dequeue();
								lots = new Queue<(decimal, decimal)>(
									new[] { (lot.Amount - used, lot.PricePerUnit) }
									.Concat(lots)
								);
							}

							toSell -= used;
						}

						// Calculate actual gain/loss from this sell
						// Gain = net proceeds - cost basis of shares sold
						realizedGain += netProceeds - totalCostBasis;
					}
					else if (inv.Type == InvestmentType.Dividend)
					{
						decimal netDividend = inv.Amount - inv.TotalFees;

						realizedCash += netDividend;  // pure cash in
						realizedGain += netDividend;  // dividends are pure profit
						totalFees += inv.TotalFees;
					}

					invIndex++;
				}

				// Get price for this day
				QuotePrice? price = null;
				if (priceLookup.TryGetValue(group.Key.QuoteId, out Dictionary<DateTime, QuotePrice>? priceDict))
					priceDict.TryGetValue(day, out price);

				if (price == null && lastKnownPrice == null)
					continue;

				if (price == null)
					price = lastKnownPrice;
				else
					lastKnownPrice = price;

				decimal marketPrice = price?.Close ?? 0m;
				decimal currentShares = lots.Sum(l => l.Amount);

				// Calculate invested amount from remaining lots (cost basis of current holdings)
				decimal investedCash = lots.Sum(l => l.Amount * l.PricePerUnit);

				if (day >= from.Value.Date)
				{
					allSnapshots.Add(new PositionSnapshot
					{
						UserId = group.Key.UserId.ToString(),
						QuoteId = group.Key.QuoteId,
						Date = day,
						Currency = quote.Currency,
						Amount = currentShares,
						Invested = investedCash,
						TotalFees = totalFees,
						MarketPricePerUnit = marketPrice,
						RealizedGain = realizedGain,
						RealizedCash = realizedCash,
						TotalInvestedCash = totalInvestedCash
					});
				}
			}
		}

		// Get unique quotes used in the investments
		List<QuoteModel> uniqueQuotes = [.. investments
			.Select(i => i.Quote)
			.Where(q => q != null)
			.GroupBy(q => q.Id)
			.Select(g => g.First())];

		// Load general fees for the requested date range
		// Without a requested start, fees from before the first investment (e.g. account opening) count as well
		DateTime fromDate = allTime ? DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc) : from.Value;
		DateTime toDate = (DateTime)to;
		List<GeneralFee.GeneralFeeModel> generalFees = await databaseContext.GeneralFees
			.AsNoTracking()
			.Where(f => f.UserId == userId && f.Date >= fromDate && f.Date <= toDate)
			.Include<GeneralFee.GeneralFeeModel, Group.QuoteGroup>(f => f.Group)
			.ToListAsync(cancellationToken);

		// Aggregate fees by group and calculate overall fees
		List<GroupFeesSummaryDto> groupFeesSummaries = [];
		decimal overallFees = 0;
		List<GeneralFeeViewDto> overallFeeDetails = [];

		// Group fees by GroupId
		var feesByGroup = generalFees.GroupBy(f => f.GroupId);
		foreach (var group in feesByGroup)
		{
			if (group.Key == null)
			{
				// Portfolio-level fees
				overallFees = group.Sum(f => f.Amount);
				overallFeeDetails = [.. group.Select(GeneralFeeViewDto.FromModel)];
			}
			else
			{
				// Group-level fees
				var groupModel = group.First().Group;
				var groupSummary = new GroupFeesSummaryDto
				{
					GroupId = group.Key,
					GroupName = groupModel?.Name ?? string.Empty,
					TotalGeneralFees = group.Sum(f => f.Amount),
					FeeDetails = group.Select(f => GeneralFeeViewDto.FromModel(f)).ToList()
				};
				groupFeesSummaries.Add(groupSummary);
			}
		}

		return ApiResponse.Create(new PositionsResponse
		{
			Snapshots = allSnapshots,
			Quotes = [.. uniqueQuotes.Select(QuoteViewDto.FromModel)],
			GroupFeesSummaries = groupFeesSummaries,
			OverallFees = overallFees,
			OverallFeeDetails = overallFeeDetails
		}, System.Net.HttpStatusCode.OK);
	}
}