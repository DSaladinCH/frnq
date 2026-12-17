<script lang="ts">
	import { goto } from '$app/navigation';
	import { onMount } from 'svelte';

	onMount(() => {
		goto('/portfolio', { replace: true });
	});
</script>

<!-- This page automatically redirects to /portfolio -->
