const positiveDecimal = /^(?:\d+(?:\.\d*)?|\.\d+)$/;

export function validRiskDefault(value: string, cap: number): boolean {
  const percent = Number(value);
  return positiveDecimal.test(value) && percent > 0 && percent <= cap;
}

export function defaultRiskAmount(equity: string, percent: string): string {
  if (!positiveDecimal.test(equity) || !positiveDecimal.test(percent) ||
      !Number.isFinite(Number(equity)) || Number(equity) <= 0)
    return '';

  // Multiplying a dollar amount by a percentage gives cents directly before rounding.
  const [equityWhole, equityFraction = ''] = equity.split('.');
  const [percentWhole, percentFraction = ''] = percent.split('.');
  const scale = BigInt(equityFraction.length + percentFraction.length);
  const cents = BigInt(equityWhole + equityFraction) * BigInt(percentWhole + percentFraction) / 10n ** scale;
  return (cents / 100n).toString() + '.' + (cents % 100n).toString().padStart(2, '0');
}

export function riskDefaultWithinCap(saved: string, cap: number | null): string {
  const limit = cap ?? 100;
  return validRiskDefault(saved, limit) ? saved : String(Math.min(1, limit));
}
