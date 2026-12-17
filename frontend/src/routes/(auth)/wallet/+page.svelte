<script lang="ts">
	import Button from '#lib/components/Button.svelte';
	import Input from '#lib/components/Input.svelte';
	import Modal from '#lib/components/Modal.svelte';
	import PageHead from '#lib/components/PageHead.svelte';
	import PageTitle from '#lib/components/PageTitle.svelte';
	import QuoteCard from '#lib/components/QuoteCard.svelte';
	import type { QuoteModel } from '#lib/Models/QuoteModel.ts';
	import type { PositionSnapshot } from '#lib/services/positionService.ts';
	import { aggregateByDay, calculatePeriod } from '#lib/utils/portfolioMath.ts';
	import { dataStore } from '#lib/stores/dataStore.ts';
	import { ColorStyle } from '#lib/types/ColorStyle.ts';
	import { ContentWidth } from '#lib/types/ContentSize.ts';
	import { TextSize } from '#lib/types/TextSize.ts';

	// Use $state for reactive tracking and explicit subscription for reliable updates
	let quotes = $state(dataStore.quotes);
	let snapshots = $state(dataStore.snapshots);
	let groups = $state(dataStore.groups);
	let secondaryLoading = $state(dataStore.secondaryLoading);

	// Subscribe to store changes for reliable reactivity
	$effect(() => {
		const unsubscribeData = dataStore.subscribe(() => {
			quotes = dataStore.quotes;
			snapshots = dataStore.snapshots;
			groups = dataStore.groups;
			secondaryLoading = dataStore.secondaryLoading;
		});

		return () => {
			unsubscribeData();
		};
	});

	// Latest snapshot and total return per quote
	let positions = $derived.by(() => {
		const snapshotsByQuote = new Map<number, PositionSnapshot[]>();
		for (const snapshot of snapshots) {
			const quoteSnapshots = snapshotsByQuote.get(snapshot.quoteId);
			if (quoteSnapshots) quoteSnapshots.push(snapshot);
			else snapshotsByQuote.set(snapshot.quoteId, [snapshot]);
		}

		return new Map(
			[...snapshotsByQuote].map(([quoteId, quoteSnapshots]) => [
				quoteId,
				{
					latest: quoteSnapshots.reduce((a, b) => (b.date > a.date ? b : a)),
					totalReturnPct: calculatePeriod(aggregateByDay(quoteSnapshots), null).percent
				}
			])
		);
	});

	let assignGroupQuote = $state<QuoteModel | null>(null);
	let assignGroupModalOpen = $state(false);
	let assignGroupId = $state<number | null>(null);

	let customNameInput = $state('');
	let customNameModalOpen = $state(false);
	let customNameQuote = $state<QuoteModel | null>(null);

	//#region Group Assignment Handlers
	function handleAssignGroup(quote: QuoteModel) {
		assignGroupQuote = quote;
		assignGroupModalOpen = true;
	}

	function closeAssignGroup() {
		assignGroupQuote = null;
		assignGroupModalOpen = false;
		assignGroupId = null;
	}

	async function handleAssignGroupToQuote(groupId: number) {
		if (assignGroupQuote === null) return;
		if (secondaryLoading) return;

		try {
			assignGroupId = groupId;
			await dataStore.assignQuoteToGroup(assignGroupQuote, groupId);
		} catch (error) {
			alert('Error updating quote group: ' + error);
			console.error('Error updating quote group:', error);
		} finally {
			closeAssignGroup();
		}
	}

	async function removeGroup(quote: QuoteModel) {
		assignGroupQuote = quote;
		await handleAssignGroupToQuote(0);
	}
	//#endregion

	//#region Custom Name Handlers
	function handleUpdateCustomName(quote: QuoteModel) {
		customNameInput = quote.customName || '';
		customNameModalOpen = true;
		customNameQuote = quote;
	}

	function closeCustomNameModal() {
		customNameModalOpen = false;
		customNameInput = '';
		customNameQuote = null;
	}

	async function handleSaveCustomName() {
		if (customNameInput.trim() && customNameQuote) {
			customNameQuote.customName = customNameInput.trim();
			await dataStore.updateQuoteCustomName(customNameQuote.id, customNameInput.trim());
		}

		customNameModalOpen = false;
		customNameInput = '';
	}

	async function removeCustomName(quote: QuoteModel) {
		quote.customName = undefined;
		await dataStore.removeQuoteCustomName(quote.id);
	}
	//#endregion
</script>

<PageHead title="Wallet" />

<div class="xs:p-8 p-4">
	<PageTitle title="Wallet" icon="fa-solid fa-wallet" />

	<div
		class="investments-list 3xl:grid-cols-4 grid gap-2 py-1 pr-1 lg:grid-cols-2 2xl:grid-cols-3"
	>
		{#each quotes as quote (quote.id)}
			{@const position = positions.get(quote.id)}
			{#if position}
				<QuoteCard
					{quote}
					snapshot={position.latest}
					totalReturnPct={position.totalReturnPct}
					onAssignGroup={() => handleAssignGroup(quote)}
					onRemoveGroup={() => removeGroup(quote)}
					onUpdateCustomName={() => handleUpdateCustomName(quote)}
					onRemoveCustomName={() => removeCustomName(quote)}
				/>
			{/if}
		{/each}
	</div>
</div>

<Modal showModal={assignGroupModalOpen} onClose={closeAssignGroup} title="Assign Group">
	<div class="flex flex-col gap-4">
		{#each groups.filter((g) => g.id !== assignGroupQuote?.group?.id) as group}
			<div class="group-item h-10">
				<Button
					text={group.name}
					icon=""
					textSize={TextSize.Medium}
					style={ColorStyle.Secondary}
					width={ContentWidth.Full}
					isLoading={assignGroupId === group.id ? true : false}
					onclick={() => handleAssignGroupToQuote(group.id)}
				/>
			</div>
		{/each}
	</div>
</Modal>

<Modal bind:showModal={customNameModalOpen} onClose={closeCustomNameModal} title="Custom Name">
	<div class="flex min-w-75 flex-col gap-4">
		<div>
			<Input
				type="text"
				id="customName"
				placeholder="Enter custom name..."
				title="Enter a custom name for {customNameQuote?.name}"
				onkeypress={(e) => e.key === 'Enter' && handleSaveCustomName()}
				bind:value={customNameInput}
			/>
		</div>
		<div class="flex justify-end gap-2">
			<Button
				text="Cancel"
				icon=""
				textSize={TextSize.Medium}
				style={ColorStyle.Secondary}
				width={ContentWidth.Full}
				onclick={closeCustomNameModal}
			/>

			<Button
				text="Save"
				icon=""
				textSize={TextSize.Medium}
				style={ColorStyle.Success}
				width={ContentWidth.Full}
				isLoading={secondaryLoading}
				onclick={handleSaveCustomName}
			/>
		</div>
	</div>
</Modal>
