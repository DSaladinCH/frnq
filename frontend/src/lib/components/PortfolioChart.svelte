<script lang="ts">
	import { onMount } from 'svelte';
	import Chart from 'chart.js/auto';
	import type { PositionSnapshot } from '../services/positionService';
	import PillToggle from './PillToggle.svelte';
	import DropDown from './DropDown.svelte';
	import { formatCurrency, formatNumber } from '#lib/utils/numberFormat.ts';
	import { formatDate } from '#lib/utils/dateFormat.ts';
	import { userPreferences } from '#lib/stores/userPreferences.ts';
	import {
		aggregateByDay,
		calculatePeriod,
		filterFrom,
		getPeriodStart,
		type DatedFee,
		type Period
	} from '#lib/utils/portfolioMath.ts';

	let preferences = $state($userPreferences);

	// Subscribe to user preferences changes
	$effect(() => {
		const unsubscribe = userPreferences.subscribe((prefs) => {
			preferences = prefs;
		});
		return unsubscribe;
	});

	let {
		snapshots,
		onPeriodChange,
		fees = []
	}: {
		snapshots: PositionSnapshot[];
		onPeriodChange?: (period: Period) => void;
		fees?: DatedFee[];
	} = $props();
	let canvas: HTMLCanvasElement;
	let chart: Chart;
	let tooltipEl: HTMLDivElement;

	const periodOptions: { value: Period; label: string }[] = [
		{ value: '1w', label: '1 Week' },
		{ value: '1m', label: '1 Month' },
		{ value: '3m', label: '3 Month' },
		{ value: 'ytd', label: 'This Year' },
		{ value: 'all', label: 'All Time' }
	];

	const periodDescriptions: Record<Period, string> = {
		'1w': 'Past week',
		'1m': 'Past month',
		'3m': 'Past 3 months',
		ytd: 'This year',
		all: 'All time'
	};

	const PERIOD_STORAGE_KEY = 'portfolioChart.selectedPeriod';
	let selectedPeriod: Period = $state('3m');

	// Chart option variables and handlers
	const chartOptionOptions = [
		{ value: 'totalValue', label: 'Value' },
		{ value: 'profitOnly', label: 'Profit' }
	] as const;

	type ChartOption = (typeof chartOptionOptions)[number]['value'];
	const CHART_OPTION_STORAGE_KEY = 'portfolioChart.chartOption';
	let chartOption = $state<ChartOption>('totalValue');

	function getOrCreateTooltip(chart: Chart) {
		let tooltip = document.getElementById('chartjs-custom-tooltip') as HTMLDivElement;
		if (!tooltip) {
			tooltip = document.createElement('div');
			tooltip.id = 'chartjs-custom-tooltip';
			tooltip.className = 'chartjs-tooltip';
			tooltip.style.opacity = '0';
			tooltip.style.pointerEvents = 'none';
			document.body.appendChild(tooltip);
		}
		return tooltip;
	}

	function externalTooltipHandler(context: any) {
		// Tooltip Element
		const { chart, tooltip } = context;
		const tooltipEl = getOrCreateTooltip(chart);

		// Hide if no tooltip
		if (tooltip.opacity === 0) {
			tooltipEl.style.opacity = '0';
			tooltipEl.style.left = '-9999px';
			tooltipEl.style.top = '-9999px';
			return;
		}

		// Set caret position
		tooltipEl.classList.remove('above', 'below', 'no-transform');
		if (tooltip.yAlign) {
			tooltipEl.classList.add(tooltip.yAlign);
		} else {
			tooltipEl.classList.add('no-transform');
		}

		// Set HTML content
		if (tooltip.body) {
			const titleLines = tooltip.title || [];
			const bodyLines = tooltip.body.map((b: any) => b.lines);
			// Use tooltip.dataPoints to get the dataset color directly
			const dataPoints = tooltip.dataPoints || [];
			let innerHtml = `<div class="tooltip-title">${titleLines.join('<br>')}</div>`;
			innerHtml += '<div class="tooltip-body">';
			for (let i = 0; i < bodyLines.length; i++) {
				let color = '#888';
				if (dataPoints[i]) {
					color =
						dataPoints[i].dataset.borderColor || dataPoints[i].dataset.backgroundColor || '#888';
					if (Array.isArray(color)) {
						color = `rgba(${color.join(',')})`;
					} else if (
						typeof color === 'object' &&
						color !== null &&
						'r' in color &&
						'g' in color &&
						'b' in color
					) {
						const { r, g, b, a } = color;
						color = typeof a !== 'undefined' ? `rgba(${r},${g},${b},${a})` : `rgb(${r},${g},${b})`;
					}
				}
				// Split label and value for alignment
				let label = dataPoints[i]?.dataset?.label || '';
				let value = dataPoints[i]?.raw;

				const num = parseFloat(value);
				if (!isNaN(num)) {
					value = num.toFixed(2);
				}

				innerHtml += `<div class="tooltip-item-flex"><span class="tooltip-color" style="background:${color}"></span><span class="tooltip-label">${label}: </span><span class="tooltip-value">${value}</span></div>`;
			}
			innerHtml += '</div>';
			tooltipEl.innerHTML = innerHtml;
		}

		// Use mouse position for fixed positioning, fallback to chart area if not available
		let left = 0;
		const margin = 40;
		const tooltipWidth = tooltipEl.offsetWidth || 200; // fallback width
		let pointX = 0;
		const mouseEvent = tooltip._event;
		const rect = chart.canvas.getBoundingClientRect();
		if (mouseEvent && mouseEvent.clientX) {
			pointX = mouseEvent.clientX;
		} else if (tooltip.caretX !== undefined) {
			pointX = rect.left + window.scrollX + tooltip.caretX;
		}
		// Default: right of point
		left = pointX + margin;
		// If would overflow right, show to the left
		if (left + tooltipWidth > window.innerWidth - margin) {
			left = pointX - tooltipWidth - margin;
		}
		// Fixed top position relative to canvas
		const fixedOffset = 40; // px below the top of the canvas
		const top = rect.top + window.scrollY + fixedOffset;
		tooltipEl.style.left = left + 'px';
		tooltipEl.style.top = top + 'px';
		tooltipEl.style.opacity = '1';

		// Adjust tooltip height based on number of datasets shown
		if (chartOption === 'profitOnly') {
			tooltipEl.style.height = '85px';
		} else {
			tooltipEl.style.height = '115px';
		}

		tooltipEl.style.overflowY = 'auto';
	}

	onMount(() => {
		if (chart) chart.destroy();
		if (!snapshots.length) return;

		chart = new Chart(canvas, {
			type: 'line',
			data: {
				labels: [],
				datasets: [
					{
						label: 'Current Value',
						data: [],
						fill: true,
						tension: 0.3,
						pointRadius: 0,
						pointHoverRadius: 6,
						borderWidth: -1,
						order: 1,
						pointBorderColor: '#222',
						pointStyle: 'circle'
					},
					{
						label: 'Invested',
						data: [],
						fill: true,
						tension: 0.3,
						pointRadius: 0,
						pointHoverRadius: 6,
						borderWidth: -1,
						order: 2,
						pointBorderColor: '#222',
						pointStyle: 'circle'
					}
				]
			},
			options: {
				responsive: true,
				maintainAspectRatio: false,
				plugins: {
					legend: { display: false },
					title: { display: false },
					tooltip: {
						enabled: false,
						external: externalTooltipHandler
					}
				},
				hover: {
					mode: 'index',
					intersect: false,
					axis: 'x'
				},
				interaction: {
					mode: 'index',
					intersect: false,
					axis: 'x'
				},
				scales: {
					x: {
						display: false,
						grid: { display: false }
					},
					xAxis: { display: false },
					y: {
						display: false,
						grid: { display: false }
					},
					yAxis: { display: false }
				}
			}
		});
		
		return () => {
			chart?.destroy();
			// Remove tooltip element on destroy
			const el = document.getElementById('chartjs-custom-tooltip');
			if (el) el.remove();
		};
	});

	// The total covers all positions, so it stays the same in every period
	let allDays = $derived(aggregateByDay(snapshots, fees));
	let totalProfit = $derived(allDays.at(-1)?.totalProfit ?? 0);

	let periodStart = $derived(getPeriodStart(selectedPeriod));
	let chartDays = $derived(filterFrom(allDays, periodStart));
	let periodResult = $derived(calculatePeriod(allDays, periodStart));

	// Null if everything since the first investment counts
	let comparedSince = $derived(
		periodStart !== null && allDays.length > 0 && allDays[0].date <= periodStart
			? formatDate(`${periodStart}T00:00`, preferences.dateFormat)
			: null
	);
	let profitTooltip = $derived(
		comparedSince
			? `Gained or lost since ${comparedSince}`
			: 'Gained or lost since your first investment'
	);
	let percentTooltip = $derived(
		comparedSince
			? `Gained or lost since ${comparedSince}, compared with your portfolio's value on that day plus the money you added since`
			: 'Gained or lost since your first investment, compared with the money you put in'
	);

	function getProfitColor(value: number) {
		const rounded = roundValue(value);
		return rounded > 0 ? 'green' : rounded < 0 ? 'red' : 'gray';
	}

	function formatSigned(value: number) {
		return (value >= 0 ? '+' : '') + formatCurrency(value, 'CHF', preferences.numberFormat);
	}

	// Dynamic background fade color based on chartOption
	let fadeColor = $derived(chartOption === 'profitOnly' ? '#44223f' : '#6b2b67');

	function updateChartData() {
		if (!chart) return;

		chart.data.labels = chartDays.map((day) => day.date);

		// Update first dataset based on chartOption
		const dataset0 = chart.data.datasets[0] as any;
		const dataset1 = chart.data.datasets[1] as any;

		dataset0.borderColor = '#c14bac'; // Purple
		dataset0.backgroundColor = '#c14bac49';
		dataset0.pointBackgroundColor = '#c14bac';

		// Start at zero, so that the height shows how much is invested. The profit may be negative.
		(chart.options.scales!.y as any).beginAtZero = chartOption === 'totalValue';

		if (chartOption === 'profitOnly') {
			dataset0.label = 'Total Profit';
			dataset0.data = chartDays.map((day) => roundValue(day.totalProfit));
			dataset1.hidden = true; // Hide invested line
		} else {
			// What the shares are worth against what was paid for them
			dataset0.label = 'Current Value';
			dataset0.data = chartDays.map((day) => roundValue(day.currentValue));

			dataset1.label = 'Invested';
			dataset1.data = chartDays.map((day) => roundValue(day.invested));
			dataset1.borderColor = '#7a2b7d';
			dataset1.backgroundColor = '#7a2b7d88';
			dataset1.pointBackgroundColor = '#7a2b7d';
			dataset1.hidden = false;
		}

		chart.update();
	}

	$effect(() => {
		updateChartData();
	});

	function roundValue(val: number) {
		return Math.round(val * 100) / 100;
	}

	function selectPeriod(val: string) {
		selectedPeriod = val as Period;
		// Save to localStorage
		try {
			localStorage.setItem(PERIOD_STORAGE_KEY, selectedPeriod);
		} catch {}
		// Notify parent component
		if (onPeriodChange) {
			onPeriodChange(selectedPeriod);
		}
	}

	function selectChartOption(val: string) {
		chartOption = val as ChartOption;
		// Save to localStorage
		try {
			localStorage.setItem(CHART_OPTION_STORAGE_KEY, chartOption);
		} catch {}
	}

	// On mount, restore from localStorage if available
	onMount(() => {
		// Restore chartOption
		try {
			const storedChartOption = localStorage.getItem(CHART_OPTION_STORAGE_KEY);
			if (storedChartOption && chartOptionOptions.some((opt) => opt.value === storedChartOption)) {
				chartOption = storedChartOption as ChartOption;
			}
		} catch {}
		// Restore selectedPeriod
		try {
			const storedPeriod = localStorage.getItem(PERIOD_STORAGE_KEY);
			if (storedPeriod && periodOptions.some((opt) => opt.value === storedPeriod)) {
				selectedPeriod = storedPeriod as Period;
			}
		} catch {}
		// Notify parent component of initial period
		if (onPeriodChange) {
			onPeriodChange(selectedPeriod);
		}
	});
</script>

<div
	class="text-lg m-5 grid max-w-full grid-cols-[1fr] grid-rows-[auto_35px] justify-items-center md:max-w-md
			md:grid-cols-[auto_120px] md:grid-rows-[1fr] md:justify-items-start"
>
	{#if allDays.length}
		<div class="flex flex-wrap">
			<div
				class="text-xs color-muted mb-1 w-full text-center md:text-left"
				title="Everything gained or lost so far, including sold positions, dividends and fees"
			>
				Total Profit
			</div>
			<div class="text-4xl font-bold flex w-full justify-center md:justify-start">
				<span class="text-left" style="color: {getProfitColor(totalProfit)}"
					>{formatSigned(totalProfit)}</span
				>
			</div>

			<div class="flex items-center gap-3 w-full justify-center md:justify-start mt-1">
				<span class="text-sm color-muted">{periodDescriptions[selectedPeriod]}</span>

				<!-- For all time, the amount is the total profit above -->
				{#if selectedPeriod !== 'all'}
					<span
						class="text-base font-semibold"
						style="color: {getProfitColor(periodResult.profit)}"
						title={profitTooltip}>{formatSigned(periodResult.profit)}</span
					>
				{/if}

				{#if periodResult.percent !== null}
					{#if selectedPeriod !== 'all'}
						<div class="border-l border-button h-3.5"></div>
					{/if}
					<span
						class="text-base font-semibold"
						style="color: {getProfitColor(periodResult.percent)}"
						title={percentTooltip}
						>{periodResult.percent >= 0 ? '+' : ''}{formatNumber(
							periodResult.percent,
							preferences.numberFormat,
							{ minimumFractionDigits: 2, maximumFractionDigits: 2 }
						)}%</span
					>
				{/if}
			</div>
		</div>

		<div class="max-md:pt-2 block">
			<PillToggle
				options={chartOptionOptions.map((opt) => ({ value: opt.value, label: opt.label }))}
				selected={chartOption}
				onSelect={selectChartOption}
				direction="horizontal"
			/>
		</div>
	{/if}
</div>

<div style="position: relative; width: 100%; height: 400px;">
	<canvas bind:this={canvas} class="w-screen max-w-full block" style="height: 400px;"></canvas>
</div>

<div
	class="background-fade flex h-20 -mt-2.5 w-full pointer-events-none z-1 relative"
	style="--fade-color: {fadeColor}"
>
	<div
		class="flex justify-center items-center mt-5 absolute w-full left-0 top-0 z-1 pointer-events-auto"
	>
		<div class="hidden sm:block">
			<PillToggle
				options={periodOptions.map((opt) => ({ value: opt.value, label: opt.label }))}
				selected={selectedPeriod}
				onSelect={selectPeriod}
				direction="horizontal"
			/>
		</div>
		<div class="block sm:hidden">
			<DropDown
				options={periodOptions.map((opt) => ({ value: opt.value, label: opt.label }))}
				value={selectedPeriod}
				onchange={selectPeriod}
				placeholder="Select period"
			/>
		</div>
	</div>
</div>

<style>
	.background-fade {
		background: linear-gradient(to bottom, transparent 0px, var(--fade-color) 10%, transparent 20%);
	}
</style>
