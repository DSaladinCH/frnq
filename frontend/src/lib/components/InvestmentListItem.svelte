<script lang="ts">
	import { InvestmentType, type InvestmentModel } from '#lib/services/investmentService.ts';
	import type { QuoteModel } from '#lib/Models/QuoteModel.ts';
	import Button from './Button.svelte';
	import { ColorStyle } from '#lib/types/ColorStyle.ts';
	import { TextSize } from '#lib/types/TextSize.ts';
	import { ContentWidth } from '#lib/types/ContentSize.ts';
	import { formatDateTime } from '#lib/utils/dateFormat.ts';
	import { formatCurrency, formatNumber } from '#lib/utils/numberFormat.ts';
	import { getTransactionTotal } from '#lib/utils/transactionMath.ts';
	import { userPreferences } from '#lib/stores/userPreferences.ts';
	import { StylePadding } from '#lib/types/StylePadding.ts';

	let {
		investment,
		quote,
		onclick,
		ondelete
	}: {
		investment: InvestmentModel;
		quote: QuoteModel;
		onclick: () => void;
		ondelete: (event: MouseEvent) => Promise<void>;
	} = $props();

	let preferences = $state($userPreferences);
	let isDeleting = $state(false);

	// Invisible instead of hidden, so that the columns stay aligned
	let priceHidden = $derived(investment.type === InvestmentType.Dividend ? 'invisible' : '');

	// Subscribe to user preferences changes
	$effect(() => {
		const unsubscribe = userPreferences.subscribe((prefs) => {
			preferences = prefs;
		});
		return unsubscribe;
	});

	function getInvestmentType(investment: InvestmentModel): string {
		switch (investment.type) {
			case InvestmentType.Dividend:
				return 'DIV';
			default:
				return InvestmentType[investment.type];
		}
	}

	async function deleteInvestment(event: MouseEvent) {
		if (isDeleting) return;

		isDeleting = true;

		event.stopPropagation();
		await ondelete(event);

		isDeleting = false;
	}
</script>

<!-- Type, Name, Date, Market Value, Amount, Fee, Total -->
<button class="btn-fake w-full text-left" {onclick}>
	<div
		class="card card-reactive relative grid grid-cols-[2fr_100px_130px_100px_130px] grid-rows-[auto_1fr] gap-2 text-sm items-center leading-none"
	>
		<div class="row-1 col-1 color-muted flex items-center gap-2">
			<span class="uppercase">{getInvestmentType(investment)}</span>
			<span>•</span>
			<span>{formatDateTime(investment.date, preferences.dateFormat)}</span>
			<span>•</span>
			<span>{quote.currency}</span>
		</div>

		<div class="row-2 col-1 text-base leading-none">
			<span class="font-bold">{quote.customName || quote.name}</span>
		</div>

		<span class="row-1 color-muted">Amount</span>
		<span class="row-2 font-bold">{formatNumber(investment.amount, preferences.numberFormat, { minimumFractionDigits: 2, maximumFractionDigits: 6 })}</span>

		<span class="row-1 color-muted {priceHidden}"
			>Price per Unit</span
		>
		<span class="row-2 font-bold {priceHidden}"
			>{formatCurrency(investment.pricePerUnit, quote.currency, preferences.numberFormat)}</span
		>

		<span class="row-1 color-muted"
			>Total Fees</span
		>
		<span class="row-2 font-bold"
			>{formatCurrency(investment.totalFees, quote.currency, preferences.numberFormat)}</span
		>

		<span class="row-1 color-muted"
			>Total</span
		>
		<span class="row-2 font-bold"
			>{formatCurrency(getTransactionTotal(investment), quote.currency, preferences.numberFormat)}</span
		>

		<div class="row-span-2 -col-1 h-full">
			<Button
				onclick={deleteInvestment}
				disabled={isDeleting}
				isLoading={isDeleting}
				icon="fa-solid fa-trash"
				textSize={TextSize.Small}
				style={ColorStyle.Secondary}
				width={ContentWidth.Full}
				padding={StylePadding.Reduced}
			/>
		</div>
	</div>
</button>
