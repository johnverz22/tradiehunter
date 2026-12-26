/**
 * Every link built from server data goes through here. Only absolute http(s) URLs are
 * followed; anything else (`javascript:`, `data:`, a relative path) gives an <a> with no href.
 */
export function safeHref(url: string | null | undefined): string | undefined {
  if (!url) return undefined;
  try {
    const { protocol } = new URL(url);
    return protocol === 'https:' || protocol === 'http:' ? url : undefined;
  } catch {
    return undefined;
  }
}
