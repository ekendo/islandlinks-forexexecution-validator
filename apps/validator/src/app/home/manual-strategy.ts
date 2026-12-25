export interface ManualStrategy {
  version: 1;
  type: 'manual-trade';
  symbol: 'EURUSD';
  maxRiskPercent: number | null;
  minRewardToRisk: number | null;
}

export const defaultStrategy: ManualStrategy = {
  version: 1, type: 'manual-trade', symbol: 'EURUSD', maxRiskPercent: null, minRewardToRisk: null,
};

export const strategySlots = ['Default EUR/USD', 'Custom 1', 'Custom 2', 'Custom 3'] as const;
export type StrategySlot = typeof strategySlots[number];
export const strategyJsonLimit = 1024;

export function readStrategy(json: string): ManualStrategy {
  if (json.length > strategyJsonLimit || /[^\x00-\x7F]/.test(json))
    throw new Error('Use ASCII strategy JSON, up to 1,024 bytes.');
  let data: unknown;
  try {
    data = JSON.parse(json);
  } catch {
    throw new Error('Enter valid strategy JSON.');
  }
  if (typeof data !== 'object' || data === null || Array.isArray(data))
    throw new Error('Expected a strategy JSON object.');
  const fields = Object.keys(defaultStrategy);
  const keyCount = [...json.matchAll(/"(?:[^"\\]|\\.)*"\s*(:)?/g)].filter(match => match[1]).length;
  if (keyCount !== fields.length || Object.keys(data).length !== fields.length ||
      fields.some(field => !Object.hasOwn(data, field)))
    throw new Error('Include exactly the five documented strategy fields, once each.');
  const { version, type, symbol, maxRiskPercent, minRewardToRisk } = data as Partial<ManualStrategy>;
  if (version !== 1 || type !== 'manual-trade' || symbol !== 'EURUSD')
    throw new Error('Use version 1, type manual-trade, and symbol EURUSD.');
  if (!isRule(maxRiskPercent) || !isRule(minRewardToRisk))
    throw new Error('Each rule must be null or a number from 0.0001 to 100 with up to four decimal places.');
  return { version, type, symbol, maxRiskPercent, minRewardToRisk };
}

function isRule(value: unknown): value is number | null {
  return value === null || (typeof value === 'number' && value >= 0.0001 && value <= 100 &&
    Number(value.toFixed(4)) === value);
}

export function ruleSummary(strategy: ManualStrategy): string {
  const risk = strategy.maxRiskPercent === null ? 'Server risk cap' : 'At most ' + strategy.maxRiskPercent + '% of equity';
  const reward = strategy.minRewardToRisk === null ? 'No minimum reward-to-risk' : 'Reward-to-risk at least ' + strategy.minRewardToRisk + ':1';
  return risk + '. ' + reward + '. Stop and target must be on the correct sides of entry.';
}

interface Store {
  getString(key: string, fallback: string): string;
  setString(key: string, value: string): void;
}

export class StrategySettings {
  private preview: ManualStrategy | null = null;
  private readonly activeKey = 'validatorActiveStrategy';

  constructor(private readonly store: Store) {}

  get active(): StrategySlot {
    const stored = this.store.getString(this.activeKey, '');
    return strategySlots.find(slot => slot === stored) ?? strategySlots[0];
  }

  load(slot: StrategySlot): ManualStrategy {
    try {
      return readStrategy(this.store.getString('validatorStrategy:' + slot, JSON.stringify(defaultStrategy)));
    } catch {
      return { ...defaultStrategy };
    }
  }

  title(slot: StrategySlot): string {
    return this.store.getString('validatorStrategyTitle:' + slot, slot);
  }

  editor(slot: StrategySlot): { title: string; json: string } {
    return { title: this.title(slot), json: JSON.stringify(this.load(slot), null, 2) };
  }

  hasUnsavedEdits(slot: StrategySlot, title: string, json: string): boolean {
    const saved = this.editor(slot);
    return title !== saved.title || json !== saved.json;
  }

  strategyForCheck(): ManualStrategy | undefined {
    const rules = this.load(this.active);
    return rules.maxRiskPercent !== null || rules.minRewardToRisk !== null ? rules : undefined;
  }

  select(slot: StrategySlot): void {
    this.store.setString(this.activeKey, slot);
  }

  save(slot: StrategySlot, rules: ManualStrategy, serverCap: number | null, title = this.title(slot)): void {
    const trimmedTitle = title.trim();
    if (!trimmedTitle || trimmedTitle.length > 60 || /[\x00-\x1f\x7f]/.test(trimmedTitle))
      throw new Error('Enter a title from 1 to 60 characters on one line.');
    if (rules.maxRiskPercent !== null && (serverCap === null || rules.maxRiskPercent > serverCap))
      throw new Error(serverCap === null ? 'Wait for the server risk cap before saving a custom limit.' :
        'The strategy risk limit cannot exceed the server cap of ' + serverCap + '%.');
    this.store.setString('validatorStrategy:' + slot, JSON.stringify(rules));
    this.store.setString('validatorStrategyTitle:' + slot, trimmedTitle);
    this.select(slot);
  }

  previewImport(json: string): ManualStrategy {
    this.preview = null;
    this.preview = readStrategy(json);
    return this.preview;
  }

  confirmImport(slot: StrategySlot, serverCap: number | null, title = this.title(slot)): void {
    if (this.preview === null)
      return;
    this.save(slot, this.preview, serverCap, title);
    this.cancelImport();
  }

  cancelImport(): void {
    this.preview = null;
  }
}
