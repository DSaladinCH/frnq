import { test } from 'node:test';
import assert from 'node:assert/strict';
import { aggregateByDay, calculatePeriod, filterFrom, getPeriodStart } from './portfolioMath.ts';

type Values = [value: number, invested: number, realizedGain: number, moneyIn: number, moneyOut: number];

function position(quoteId: number, firstDay: number, values: Values[]) {
	return values.map(([currentValue, invested, realizedGain, totalInvestedCash, realizedCash], i) => ({
		quoteId,
		date: `2026-03-${String(firstDay + i).padStart(2, '0')}T00:00:00Z`,
		currentValue,
		invested,
		realizedGain,
		totalInvestedCash,
		realizedCash
	})) as Parameters<typeof aggregateByDay>[0];
}

function round(result: { profit: number; percent: number | null }) {
	return {
		profit: +result.profit.toFixed(2),
		percent: result.percent === null ? null : +result.percent.toFixed(2)
	};
}

// Worked example from docs/portfolio-calculation.md, values from the backend
const example = position(1, 1, [
	[1000, 1010, 0, 1010, 0],
	[2400, 2220, 0, 2220, 0],
	[650, 605, 320, 2220, 1935],
	[625, 605, 340, 2220, 1955],
	[0, 0, 360, 2220, 2580],
	[2500, 2500, 360, 4720, 2580]
]);

test('total profit per day', () => {
	assert.deepEqual(
		aggregateByDay(example).map((d) => d.totalProfit),
		[-10, 180, 365, 360, 360, 360]
	);
});

test('all time counts from zero and does not count reinvested money twice', () => {
	const days = aggregateByDay(example);
	assert.deepEqual(round(calculatePeriod(days, null)), { profit: 360, percent: 16.22 });
});

test('a position sold before the period stays in the total but adds nothing to the period', () => {
	const held = position(1, 1, [
		[1000, 1000, 0, 1000, 0],
		[1000, 1000, 0, 1000, 0],
		[1100, 1000, 0, 1000, 0]
	]);
	const sold = position(2, 1, [
		[500, 500, 0, 500, 0],
		[0, 0, 200, 500, 700],
		[0, 0, 200, 500, 700]
	]);
	const days = aggregateByDay([...held, ...sold]);

	assert.equal(days.at(-1)!.totalProfit, 300);
	assert.deepEqual(round(calculatePeriod(days, '2026-03-02')), { profit: 100, percent: 10 });
	assert.deepEqual(round(calculatePeriod(days, '2026-03-01')), { profit: 300, percent: 20 });
});

test('fees only reduce the period in which they were paid', () => {
	const days = aggregateByDay(
		position(1, 3, [
			[1000, 1000, 0, 1000, 0],
			[1000, 1000, 0, 1000, 0],
			[1080, 1000, 0, 1000, 0]
		]),
		[
			{ date: '2026-03-04T10:00:00Z', amount: 20 },
			{ date: '2026-03-01T00:00:00Z', amount: 500 }
		]
	);

	assert.deepEqual(days.map((d) => d.totalProfit), [-500, -520, -440]);
	assert.equal(calculatePeriod(days, '2026-03-04').profit, 80);
	assert.equal(calculatePeriod(days, '2026-03-03').profit, 60);
	assert.equal(calculatePeriod(days, null).profit, -440);
});

test('a position opened during the period is compared with its purchase', () => {
	const days = aggregateByDay(
		position(1, 1, [
			[0, 0, 0, 0, 0],
			[1000, 1000, 0, 1000, 0],
			[1100, 1000, 0, 1000, 0]
		])
	);

	assert.equal(days[0].date, '2026-03-02');
	assert.deepEqual(calculatePeriod(days, '2026-03-01'), { profit: 100, percent: 10 });
});

test('switching from one position to another on the same day is not new money', () => {
	const days = aggregateByDay([
		...position(1, 1, [
			[1000, 1000, 0, 1000, 0],
			[0, 0, 0, 1000, 1000],
			[0, 0, 0, 1000, 1000]
		]),
		...position(2, 1, [
			[0, 0, 0, 0, 0],
			[1000, 1000, 0, 1000, 0],
			[1050, 1000, 0, 1000, 0]
		])
	]);

	assert.deepEqual(calculatePeriod(days, '2026-03-01'), { profit: 50, percent: 5 });
});

test('a period without any holdings has no percentage', () => {
	const days = aggregateByDay(example.slice(0, 5));
	assert.deepEqual(calculatePeriod(days, '2026-03-05'), { profit: 0, percent: null });
	assert.deepEqual(calculatePeriod([], null), { profit: 0, percent: null });
});

test('period start', () => {
	const now = new Date(2026, 4, 31, 15);
	assert.equal(getPeriodStart('1w', now), '2026-05-24');
	assert.equal(getPeriodStart('1m', now), '2026-04-30');
	assert.equal(getPeriodStart('3m', now), '2026-02-28');
	assert.equal(getPeriodStart('ytd', now), '2026-01-01');
	assert.equal(getPeriodStart('all', now), null);
	assert.equal(filterFrom(aggregateByDay(example), '2026-03-05').length, 2);
});
