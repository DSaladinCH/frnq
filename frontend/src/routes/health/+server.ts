/**
 * Health check endpoint used by the Docker HEALTHCHECK.
 *
 * It only reports whether this Node server answers requests. It does not check the API:
 * the browser calls the API directly, so the frontend works independently of it.
 */
export function GET() {
	return new Response('ok', {
		headers: {
			'content-type': 'text/plain; charset=utf-8',
			'cache-control': 'no-store'
		}
	});
}
