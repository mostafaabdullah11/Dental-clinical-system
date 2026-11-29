// Decimal strings without floating point: validates "123", "123.4", "123.45" and normalizes to two decimals.

const pattern = /^\d{1,10}(\.\d{1,2})?$/;

export function isDecimalText(value: string): boolean {
  return pattern.test(value.trim());
}

/**
 * Money for reading only: the whole part grouped by thousands ("52416.68" → "52,416.68"), digits and decimals untouched (no
 * floating point, no rounding). Anything that is not decimal text is shown as it came. Never used to build a request.
 */
export function formatMoney(value: string | null | undefined): string {
  const text = (value ?? '').trim();
  const match = /^(-?)(\d+)(\.\d+)?$/.exec(text);
  if (!match) {
    return value ?? '';
  }
  const [, sign = '', whole = '', fraction = ''] = match;
  return `${sign}${whole.replace(/\B(?=(\d{3})+(?!\d))/g, ',')}${fraction}`;
}

export function toTwoDecimals(value: string): string {
  const text = value.trim();
  const [whole = '0', fraction = ''] = text.split('.');
  return `${whole}.${(fraction + '00').slice(0, 2)}`;
}

// Exact money arithmetic on decimal strings through integer piastres (BigInt): never floating point.
function toPiastres(value: string): bigint {
  const text = value.trim();
  const negative = text.startsWith('-');
  const [whole = '0', fraction = ''] = (negative ? text.slice(1) : text).split('.');
  const piastres = BigInt(whole || '0') * 100n + BigInt((fraction + '00').slice(0, 2));
  return negative ? -piastres : piastres;
}

function fromPiastres(piastres: bigint): string {
  const negative = piastres < 0n;
  const abs = negative ? -piastres : piastres;
  return `${negative ? '-' : ''}${abs / 100n}.${(abs % 100n).toString().padStart(2, '0')}`;
}

export function sumMoney(values: string[]): string {
  return fromPiastres(values.reduce((total, v) => total + toPiastres(v), 0n));
}

export function subtractMoney(a: string, b: string): string {
  return fromPiastres(toPiastres(a) - toPiastres(b));
}

/** The equal monthly amount of a plan (truncated to the piastre; the last month absorbs the rounding, as the API does). */
export function monthlyAmount(total: string, months: number): string {
  if (months < 1) {
    return '0.00';
  }
  return fromPiastres(toPiastres(total) / BigInt(months));
}
