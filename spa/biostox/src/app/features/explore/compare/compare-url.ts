/** The most studies that the page shows side by side. */
export const MAX_COMPARED = 4;

/** The records in `?records=a,b`, each once. */
export function comparedIds(records: string | null): string[] {
  const ids = (records ?? '').split(',').map((id) => id.trim());
  return [...new Set(ids.filter(Boolean))].slice(0, MAX_COMPARED);
}

/** The record of a study by its registry number, "NCT01234567", or null for other text. */
export function studyId(text: string): string | null {
  const number = /^\s*(NCT\d{8})\s*$/i.exec(text)?.[1];
  return number ? 'ctg-' + number.toLowerCase() : null;
}
