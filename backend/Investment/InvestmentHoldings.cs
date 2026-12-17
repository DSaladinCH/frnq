namespace DSaladin.Frnq.Api.Investment;

/// <summary>
/// Shared rules for the order in which investments are applied and how they change the number of shares held.
/// </summary>
public static class InvestmentHoldings
{
	/// <summary>
	/// Orders investments by date. At the same timestamp, sells come last so that they can use shares bought at that time.
	/// </summary>
	public static IEnumerable<InvestmentModel> InCalculationOrder(this IEnumerable<InvestmentModel> investments)
	{
		return investments
			.OrderBy(i => i.Date)
			.ThenBy(i => i.Type == InvestmentType.Sell ? 1 : 0)
			.ThenBy(i => i.Id);
	}

	/// <summary>
	/// Calculates the shares held after all investments of a single quote, which must already be adjusted for splits.
	/// Returns null if a sell exceeds the shares held on its date.
	/// </summary>
	public static decimal? Calculate(IEnumerable<InvestmentModel> quoteInvestments)
	{
		decimal holdings = 0;

		foreach (InvestmentModel investment in quoteInvestments.InCalculationOrder())
		{
			switch (investment.Type)
			{
				case InvestmentType.Buy:
					holdings += investment.Amount;
					break;
				case InvestmentType.Sell:
					if (investment.Amount > holdings)
						return null;

					holdings -= investment.Amount;
					break;
			}
		}

		return holdings;
	}
}
