import { test } from 'node:test';
import assert from 'node:assert/strict';
import { getTransactionTotal, normalizeImportedTransaction } from './transactionMath.ts';

const values = { amount: 10, pricePerUnit: 100, totalFees: 5 };

test('fees increase the cost of a buy and reduce the proceeds of a sell', () => {
	assert.equal(getTransactionTotal({ ...values, type: 'Buy' }), 1005);
	assert.equal(getTransactionTotal({ ...values, type: 'Sell' }), 995);
});

test('imported dividends use shares × dividend per share', () => {
	const dividend = { type: 'DIVIDEND', amount: 50, pricePerUnit: 0.8, totalFees: 14 };
	const imported = normalizeImportedTransaction(dividend);

	assert.deepEqual(imported, { type: 'DIVIDEND', amount: 40, pricePerUnit: 0, totalFees: 14 });
	assert.equal(getTransactionTotal(imported), 26);
});

test('imported dividends without a unit price are already the total', () => {
	assert.equal(normalizeImportedTransaction({ type: 'DIVIDEND', amount: 40, pricePerUnit: 0, totalFees: 0 }).amount, 40);
});
