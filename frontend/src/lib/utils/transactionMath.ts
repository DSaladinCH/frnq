export interface TransactionValues {
	type: string;
	amount: number;
	pricePerUnit: number;
	totalFees: number;
}

/** The money paid (buy) or received (sell, dividend) including fees. */
export function getTransactionTotal({ type, amount, pricePerUnit, totalFees }: TransactionValues): number {
	switch (type.toLowerCase()) {
		case 'buy':
			return amount * pricePerUnit + totalFees;
		case 'sell':
			return amount * pricePerUnit - totalFees;
		case 'dividend':
			return amount - totalFees;
		default:
			return 0;
	}
}

/**
 * A dividend is stored as one total amount. CSV files usually contain shares × dividend per share,
 * or only the total without a unit price.
 */
export function normalizeImportedTransaction(values: TransactionValues): TransactionValues {
	if (values.type.toLowerCase() !== 'dividend') return values;

	const total = values.pricePerUnit > 0 ? values.amount * values.pricePerUnit : values.amount;
	return { ...values, amount: Number(total.toFixed(8)), pricePerUnit: 0 };
}
