import { format, startOfYear, subDays, subMonths } from 'date-fns';
import type { PositionSnapshot } from '#lib/services/positionService.ts';

export type Period = '1w' | '1m' | '3m' | 'ytd' | 'all';

/** A general fee with the date it was paid. */
export interface DatedFee {
	date: string;
	amount: number;
}

/** All positions of one day added together. */
export interface PortfolioDay {
	date: string; // YYYY-MM-DD
	/** What the shares are worth on this day */
	currentValue: number;
	/** What was paid for the shares still held */
	invested: number;
	/** Lifetime profit up to this day, including sold positions, dividends and general fees */
	totalProfit: number;
	/** Money put in (+) or taken out (−) on this day: buys − sells − dividends */
	netInflow: number;
}

export interface PeriodResult {
	profit: number;
	/** Profit relative to the most own money invested at one time, or null if nothing was invested */
	percent: number | null;
}

/** First day of a period as YYYY-MM-DD, or null for all time. */
export function getPeriodStart(period: Period, now: Date = new Date()): string | null {
	const toDay = (date: Date) => format(date, 'yyyy-MM-dd');

	switch (period) {
		case '1w':
			return toDay(subDays(now, 7));
		case '1m':
			return toDay(subMonths(now, 1));
		case '3m':
			return toDay(subMonths(now, 3));
		case 'ytd':
			return toDay(startOfYear(now));
		case 'all':
			return null;
	}
}

/**
 * Adds the snapshots of all positions together, one entry per day in ascending order.
 * Starts on the day of the first investment.
 */
export function aggregateByDay(snapshots: PositionSnapshot[], fees: DatedFee[] = []): PortfolioDay[] {
	const totals = new Map<
		string,
		{ currentValue: number; invested: number; realizedGain: number; moneyIn: number; moneyOut: number }
	>();

	for (const snapshot of snapshots) {
		const date = snapshot.date.slice(0, 10);
		let day = totals.get(date);
		if (!day) {
			day = { currentValue: 0, invested: 0, realizedGain: 0, moneyIn: 0, moneyOut: 0 };
			totals.set(date, day);
		}
		day.currentValue += snapshot.currentValue;
		day.invested += snapshot.invested;
		day.realizedGain += snapshot.realizedGain;
		day.moneyIn += snapshot.totalInvestedCash;
		day.moneyOut += snapshot.realizedCash;
	}

	const sortedFees = fees
		.map((fee) => ({ date: fee.date.slice(0, 10), amount: fee.amount }))
		.sort((a, b) => a.date.localeCompare(b.date));

	const result: PortfolioDay[] = [];
	let feeIndex = 0;
	let feesSoFar = 0;
	let previousNetMoney = 0;

	for (const [date, day] of [...totals].sort(([a], [b]) => a.localeCompare(b))) {
		// Days before the first investment only exist because another position started earlier
		if (result.length === 0 && day.moneyIn === 0 && day.moneyOut === 0) continue;

		while (feeIndex < sortedFees.length && sortedFees[feeIndex].date <= date) {
			feesSoFar += sortedFees[feeIndex].amount;
			feeIndex++;
		}

		const netMoney = day.moneyIn - day.moneyOut;
		result.push({
			date,
			currentValue: day.currentValue,
			invested: day.invested,
			totalProfit: day.currentValue - day.invested + day.realizedGain - feesSoFar,
			netInflow: netMoney - previousNetMoney
		});
		previousNetMoney = netMoney;
	}

	return result;
}

export function filterFrom(days: PortfolioDay[], start: string | null): PortfolioDay[] {
	return start === null ? days : days.filter((day) => day.date >= start);
}

/**
 * Profit made since the end of the start day. Without a start, or if the first investment
 * was made later, everything since the first investment counts.
 */
export function calculatePeriod(days: PortfolioDay[], start: string | null): PeriodResult {
	const baseline = start === null ? undefined : days.findLast((day) => day.date <= start);
	const daysInPeriod = baseline ? days.filter((day) => day.date > baseline.date) : days;

	const profit = (days.at(-1)?.totalProfit ?? 0) - (baseline?.totalProfit ?? 0);

	// Money that was taken out and put back in is not counted twice
	let ownMoney = baseline?.currentValue ?? 0;
	let mostOwnMoney = ownMoney;
	for (const day of daysInPeriod) {
		ownMoney += day.netInflow;
		mostOwnMoney = Math.max(mostOwnMoney, ownMoney);
	}

	return { profit, percent: mostOwnMoney > 0.005 ? (profit / mostOwnMoney) * 100 : null };
}
