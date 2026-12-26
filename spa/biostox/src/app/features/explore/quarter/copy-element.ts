/** A cell keeps the columns and rows it covers. */
const KEPT = new Set(['colspan', 'rowspan']);

/**
 * Copies what `element` shows, for a slide, a document or a sheet: as HTML with its tables and links, and as text. What
 * has `data-not-copied` stays behind. False when the browser doesn't allow it.
 */
export async function copyElement(element: HTMLElement): Promise<boolean> {
  const copy = element.cloneNode(true) as HTMLElement;
  for (const part of copy.querySelectorAll('[data-not-copied], .sr-only')) part.remove();
  for (const part of copy.querySelectorAll('*')) {
    // The property is the whole address, where the attribute has only its path.
    const href = part instanceof HTMLAnchorElement ? part.href : null;
    for (const name of part.getAttributeNames()) if (!KEPT.has(name)) part.removeAttribute(name);
    if (href) part.setAttribute('href', href);
  }
  const plain = textOf(copy);
  const blob = (type: string, text: string) => ({ [type]: new Blob([text], { type }) });
  try {
    await navigator.clipboard.write([
      new ClipboardItem({
        ...blob('text/html', copy.innerHTML),
        ...blob('text/plain', plain),
      }),
    ]);
    return true;
  } catch {
    return false;
  }
}

/** The text as the page would show it: `innerText` gives rows, cells and lists their breaks only in a page. */
function textOf(copy: HTMLElement): string {
  const place = document.createElement('div');
  place.style.cssText = 'position: fixed; left: -9999px; width: 800px';
  place.inert = true;
  place.append(copy);
  document.body.append(place);
  try {
    return copy.innerText;
  } finally {
    place.remove();
  }
}
