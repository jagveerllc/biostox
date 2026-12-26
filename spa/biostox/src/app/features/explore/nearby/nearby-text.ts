import { formatNumber } from '@jagveerllc/platform/i18n';
import type { NearbyTrials } from '@/core/intelligence/explore.types';

/** `50 km (31 mi)`. */
export function distance(kilometers: number): string {
  return `${formatNumber(kilometers)} km (${formatNumber(Math.round(kilometers / 1.609344))} mi)`;
}

/** Who can join by age and sex: `Ages 18 to 65, female only`, or null when the registry entry gives neither. */
export function whoCanJoin(trial: NearbyTrials['items'][number]): string | null {
  const [from, to] = [trial.minimumAge, trial.maximumAge].map(age);
  const ages =
    from && to
      ? `ages ${from} to ${to}`
      : from
        ? `ages ${from} and up`
        : to
          ? `up to age ${to}`
          : '';
  const sex = { FEMALE: 'female only', MALE: 'male only' }[trial.sex ?? ''] ?? '';
  const text = [ages, sex].filter(Boolean).join(', ');
  return text ? text[0].toUpperCase() + text.slice(1) : null;
}

/** `18 Years` as `18`; months and shorter keep their unit. */
function age(value: string | null): string {
  return (value ?? '').replace(/ Years?$/, '').toLowerCase();
}
