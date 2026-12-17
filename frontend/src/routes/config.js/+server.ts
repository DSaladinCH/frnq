import { getApiBaseUrl } from '#lib/config.ts';

/**
 * Serves the runtime configuration that app.html loads before the app starts.
 *
 * This has to be a route: adapter-node only serves static files that existed at build time,
 * so a config.js written at container startup would not be found.
 */
export function GET() {
	const config = JSON.stringify({ apiBaseUrl: getApiBaseUrl() });

	return new Response(`window.__APP_CONFIG__ = ${config};\n`, {
		headers: {
			'content-type': 'text/javascript; charset=utf-8',
			'cache-control': 'no-cache'
		}
	});
}
