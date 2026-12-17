<script lang="ts">
	import {
		InvestmentType,
		investmentValuesValid,
		type InvestmentModel
	} from '#lib/services/investmentService.ts';
	import { ColorStyle } from '#lib/types/ColorStyle.ts';
	import type { QuoteModel } from '#lib/Models/QuoteModel.ts';
	import Button from './Button.svelte';
	import SearchableDropDown from './SearchableDropDown.svelte';
	import Input from './Input.svelte';
	import { ContentWidth } from '#lib/types/ContentSize.ts';
	import { notify } from '#lib/services/notificationService.ts';
	import { StylePadding } from '#lib/types/StylePadding.ts';
	import PillToggle from './PillToggle.svelte';
	import { formatCurrency } from '#lib/utils/numberFormat.ts';
	import { userPreferences } from '#lib/stores/userPreferences.ts';
	import { getTransactionTotal } from '#lib/utils/transactionMath.ts';

	type InvestmentTypeIcon = { type: InvestmentType; faIcon: string };
	let isLoading1 = $state(false);
	let isLoading2 = $state(false);

	let preferences = $state($userPreferences);

	// Subscribe to user preferences changes
	$effect(() => {
		const unsubscribe = userPreferences.subscribe((prefs) => {
			preferences = prefs;
		});
		return unsubscribe;
	});

	let {
		investment = $bindable({
			id: 0,
			quoteId: 0,
			providerId: undefined,
			quoteSymbol: undefined,
			type: InvestmentType.Buy,
			pricePerUnit: 0,
			amount: 0,
			totalFees: 0,
			excludeFromForecast: false,
			date: getLocalDateTimeString(new Date())
		}),
		quote = $bindable(null),
		saveInvestment
	}: {
		investment?: InvestmentModel;
		quote?: QuoteModel | null;
		saveInvestment: (investment: InvestmentModel, createNew: boolean) => Promise<void>;
	} = $props();

	// Update investment fields when quote changes
	$effect(() => {
		if (quote) {
			// Check if the quote exists in database (has a valid ID > 0)
			if (quote.id > 0) {
				investment.quoteId = quote.id;
				investment.providerId = quote.providerId;
				investment.quoteSymbol = quote.symbol;
			} else {
				// Quote doesn't exist in database yet, use providerId and symbol
				investment.quoteId = 0;
				investment.providerId = quote.providerId;
				investment.quoteSymbol = quote.symbol;
			}
		} else {
			// Clear quote fields if no quote selected
			investment.quoteId = 0;
			investment.providerId = undefined;
			investment.quoteSymbol = undefined;
		}
	});

	function getLocalDateTimeString(date: Date): string {
		// Returns YYYY-MM-DDTHH:MM
		const pad = (n: number) => n.toString().padStart(2, '0');
		return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
	}

	let isDividend = $derived(investment.type === InvestmentType.Dividend);

	let totalInvestment: number = $derived(getTransactionTotal(investment));

	const investmentTypes: InvestmentTypeIcon[] = [
		{ type: InvestmentType.Buy, faIcon: 'fa-solid fa-plus-circle' },
		{ type: InvestmentType.Sell, faIcon: 'fa-solid fa-minus-circle' },
		{ type: InvestmentType.Dividend, faIcon: 'fa-solid fa-money-bills' }
	];

	function selectType(type: InvestmentType) {
		investment.type = type;
	}

	async function saveChanges(createNew: boolean = false) {
		if (!investmentValuesValid(investment)) {
			let errorMsg = 'Please fix the following issues:\n';
			if (!investmentValuesValid(investment)) {
				notify.error(errorMsg);
				return;
			}
		}

		// Create a snapshot of the investment to prevent reactive updates from affecting the saved data
		const investmentSnapshot = { ...investment };

		// The price is hidden for dividends
		if (isDividend) investmentSnapshot.pricePerUnit = 0;

		if (createNew) { isLoading2 = true; } else { isLoading1 = true; }

		await saveInvestment(investmentSnapshot, createNew);

		isLoading1 = false;
		isLoading2 = false;
	}
</script>

<div class="grid gap-4 pr-1">
	<div class="grid gap-3 md:grid-cols-[2fr_1fr]">
		<div class="xs:grid-cols-2 grid gap-3 sm:grid-cols-3">
			{#each investmentTypes as type}
				<button class="btn-fake" onclick={() => selectType(type.type)}>
					<div
						class="investment-type card card-reactive h-15 xs:h-22 xs:flex-col xs:gap-2 flex items-center justify-center gap-4"
						class:selected={investment.type === type.type}
					>
						<i class="{type.faIcon} xs:text-3xl text-2xl"></i>
						<span class="xs:text-xl text-lg font-bold">{InvestmentType[type.type]}</span>
					</div>
				</button>
			{/each}
		</div>

		<div></div>
	</div>

	<div>
		<label for="quote-search" class="mb-1 block text-lg font-bold leading-none">Quote</label>
		<SearchableDropDown
			bind:selectedQuote={quote}
			placeholder="Search for a quote (e.g., Apple, AAPL)..."
		/>
	</div>

	<div class="xs:grid-cols-2 grid grid-cols-1 gap-4 sm:grid-cols-3">
		<div class="flex flex-col {isDividend ? 'hidden' : ''}">
			<Input
				title="Market"
				type="number"
				step="any"
				min={0}
				required
				bind:value={investment.pricePerUnit}
			/>
		</div>
		<div class="flex flex-col">
			<Input
				title="Amount"
				type="number"
				step="any"
				min={0}
				required
				bind:value={investment.amount}
			/>
		</div>
		<div class="flex flex-col">
			<Input
				title={isDividend ? 'Tax and Fees' : 'Fees'}
				type="number"
				step="any"
				min={0}
				required
				bind:value={investment.totalFees}
			/>
		</div>
		<div class="flex flex-col">
			<Input
				title="Date"
				type="datetime-local"
				locale="de-CH"
				required
				bind:value={investment.date}
			/>
		</div>
		<div
			class="flex flex-col items-start justify-center {investment.type === InvestmentType.Buy
				? ''
				: 'hidden'}"
		>
			<PillToggle
				title="Forecast"
				options={[
					{ label: 'Exclude', value: 'exclude' },
					{ label: 'Include', value: 'include' }
				]}
				selected={investment.excludeFromForecast ? 'exclude' : 'include'}
				onSelect={(value) => (investment.excludeFromForecast = value === 'exclude')}
			/>
		</div>
		<!-- Empty placeholder -->
		<div
			class="max-sm:hidden {investment.type === InvestmentType.Sell ? '' : 'hidden'}"
		></div>
		<div class="flex flex-col">
			<span class="text-lg font-bold">Total</span>
			<span class="grow text-(--color-success) flex items-center text-xl font-bold">
				{#if totalInvestment === 0}
					<span class="text-(--color-error)">-</span>
				{:else}
					{formatCurrency(totalInvestment, 'CHF', preferences.numberFormat)}
				{/if}
			</span>
		</div>
	</div>

	<div class="grid {investment.id === 0 ? 'xs:grid-cols-2' : 'xs:grid-cols-1'} gap-2">
		<Button
			icon={investment.id === 0 ? 'fa-solid fa-plus' : 'fa-solid fa-floppy-disk'}
			text={investment.id === 0 ? 'Create' : 'Save Changes'}
			style={ColorStyle.Success}
			width={ContentWidth.Full}
			padding={StylePadding.Reduced}
			isLoading={isLoading1}
			disabled={isLoading2}
			onclick={() => saveChanges()}
		/>

		{#if investment.id === 0}
			<Button
				icon="fa-solid fa-plus"
				text="Create and New"
				style={ColorStyle.Secondary}
				width={ContentWidth.Full}
				padding={StylePadding.Reduced}
				isLoading={isLoading2}
				disabled={isLoading1}
				onclick={() => saveChanges(true)}
			/>
		{/if}
	</div>
</div>

<style>
	.title {
		font-size: 1.5em;
		font-weight: bold;
		margin-bottom: 1em;
	}
</style>
