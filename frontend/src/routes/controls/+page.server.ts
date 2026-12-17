import { dev } from "$app/env";
import { error } from "@sveltejs/kit";

export function load() {
	if (!dev) throw error(404);
}