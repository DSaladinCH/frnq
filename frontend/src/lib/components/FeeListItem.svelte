<script lang="ts">
	import type { GeneralFeeModel } from '#lib/services/feeService.ts';
	import type { QuoteGroup } from '#lib/Models/QuoteGroup.ts';
	import Button from './Button.svelte';
	import { ColorStyle } from '#lib/types/ColorStyle.ts';
	import { TextSize } from '#lib/types/TextSize.ts';
	import { ContentWidth } from '#lib/types/ContentSize.ts';
	import { formatDate, DateFormatType, formatDateTime } from '#lib/utils/dateFormat.ts';
	import { formatCurrency } from '#lib/utils/numberFormat.ts';
	import { StylePadding } from '#lib/types/StylePadding.ts';
	import { userPreferences } from '#lib/stores/userPreferences.ts';

	let {
		fee,
		groups = [],
		onEdit,
		onDelete
	}: {
		fee: GeneralFeeModel;
		groups?: QuoteGroup[];
		onEdit: () => void;
		onDelete: (event: MouseEvent) => Promise<void>;
	} = $props();

	let preferences = $state($userPreferences);
	let isDeleting = $state(false);

	function getGroupName(groupId: number | null): string {
		if (!groupId) return 'Portfolio-Level';
		const group = groups.find(g => g.id === groupId);
		return group?.name || 'Unknown Group';
	}

	async function deleteFee(event: MouseEvent) {
		if (isDeleting) return;

		isDeleting = true;

		event.stopPropagation();
		await onDelete(event);

		isDeleting = false;
	}
</script>

<button class="btn-fake w-full text-left" onclick={onEdit}>
	<div class="card card-reactive relative grid grid-cols-[2fr_130px_auto] grid-rows-[auto_1fr] gap-2 text-sm items-center leading-none">
		<div class="row-1 col-1 color-muted flex items-center gap-2">
			<span>{formatDateTime(fee.date, preferences.dateFormat)}</span>
			<span>•</span>
			<span class="text-xs uppercase color-accent font-semibold"
					>{getGroupName(fee.groupId)}</span
				>
		</div>

		<div class="row-2 col-1 text-base leading-none">
			<span class="font-bold">{fee.description}</span>
		</div>

		<span class="row-1 color-muted">Amount</span>
		<span class="row-2 font-bold">{formatCurrency(fee.amount, 'CHF', preferences.numberFormat)}</span>

		<div class="row-span-2 -col-1 h-10 w-10">
			<Button
				onclick={deleteFee}
				disabled={isDeleting}
				isLoading={isDeleting}
				icon="fa-solid fa-trash"
				textSize={TextSize.Small}
				style={ColorStyle.Secondary}
				padding={StylePadding.None}
				width={ContentWidth.Full}
			/>
		</div>
	</div>
</button>

<style>
	.btn-fake {
		border: none;
		background: none;
		cursor: pointer;
		padding: 0;
		font-family: inherit;
	}

	.card-reactive {
		transition: all 0.2s ease;
	}

	:global(.card-reactive:hover) {
		transform: translateY(-2px);
	}

	.row-1 {
		grid-row: 1;
	}

	.row-2 {
		grid-row: 2;
	}

	.row-span-2 {
		grid-row: 1 / span 2;
	}

	.-col-1 {
		grid-column: -1;
	}
</style>
