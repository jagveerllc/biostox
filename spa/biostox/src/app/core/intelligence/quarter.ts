/** A calendar quarter, as addresses and the API write it: `2026q3`. */
export type Quarter = `${number}q${1 | 2 | 3 | 4}`;

/** The quarter that `text` names, or null. */
export function readQuarter(text: string | null | undefined): Quarter | null {
  return text && /^20\d\dq[1-4]$/.test(text) ? (text as Quarter) : null;
}

/** `Q3 2026`. */
export function quarterLabel(quarter: Quarter): string {
  const [year, number] = quarter.split('q');
  return `Q${number} ${year}`;
}

/** The quarter that runs on `day`, or `back` quarters before it. Days are UTC, as the API counts them. */
export function quarterOn(day: Date, back = 0): Quarter {
  const quarters = day.getUTCFullYear() * 4 + Math.floor(day.getUTCMonth() / 3) - back;
  return `${Math.floor(quarters / 4)}q${(quarters % 4) + 1}` as Quarter;
}
