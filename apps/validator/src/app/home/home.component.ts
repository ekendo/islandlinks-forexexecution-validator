import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, NO_ERRORS_SCHEMA, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { NativeScriptCommonModule, NativeScriptFormsModule } from '@nativescript/angular';
import { Application, ApplicationSettings, Dialogs } from '@nativescript/core';
import { firstValueFrom, timeout } from 'rxjs';
import { defaultRiskAmount, riskDefaultWithinCap, validRiskDefault } from './risk-default';
import { defaultStrategy, ManualStrategy, ruleSummary, StrategySettings, strategySlots, StrategySlot } from './manual-strategy';
import { StartupStatus, ValidatorStartup } from './validator-startup';

declare const VALIDATOR_API_BASE_URL: string;

const riskSetting = 'validatorDefaultRiskPercent';

type Side = 'buy' | 'sell';
const tradeFields = {
  entryPrice: 'Entry price',
  stopLoss: 'Stop loss',
  takeProfit: 'Take profit',
  accountEquity: 'Account equity',
  proposedRisk: 'Planned risk',
} as const;
type TradeField = keyof typeof tradeFields;

interface Validation {
  isValid: boolean;
  errors: { field: string; message: string }[];
  sizing: { positionUnits: number; estimatedRisk: number } | null;
}

@Component({
  selector: 'Home',
  templateUrl: './home.component.html',
  imports: [NativeScriptCommonModule, NativeScriptFormsModule],
  schemas: [NO_ERRORS_SCHEMA],
})
export class HomeComponent implements OnInit, OnDestroy {
  private readonly http = inject(HttpClient);
  private revision = 0;
  private riskEdited = false;
  private readonly strategies = new StrategySettings(ApplicationSettings);
  private supportsStrategies = false;
  readonly slots = strategySlots;
  readonly activeSlot = signal(this.strategies.active);
  readonly activeTitle = signal(this.strategies.title(this.activeSlot()));
  readonly selectedSlot = signal(this.activeSlot());
  readonly importPreview = signal<ManualStrategy | null>(null);
  readonly strategyMessage = signal('');
  readonly strategyError = signal('');
  readonly describe = ruleSummary;
  strategyTitle = '';
  strategyJson = '';

  readonly fields = Object.entries(tradeFields) as [TradeField, string][];
  readonly side = signal<Side>('buy');
  readonly busy = signal(false);
  readonly result = signal<Validation | null>(null);
  readonly requestError = signal('');
  readonly input: Record<TradeField, string> = {
    entryPrice: '', stopLoss: '', takeProfit: '', accountEquity: '', proposedRisk: '',
  };
  readonly settingsOpen = signal(false);
  readonly settingsError = signal('');
  readonly maxRiskPercent = signal<number | null>(null);
  readonly defaultPercent = signal(ApplicationSettings.getString(riskSetting, '1'));
  readonly startupStatus = signal<StartupStatus>('starting');

  private readonly startup = new ValidatorStartup(
    timeoutMs => firstValueFrom(this.http.get<unknown>(VALIDATOR_API_BASE_URL + '/ready').pipe(timeout(timeoutMs))),
    (status, readiness) => {
      this.supportsStrategies = readiness?.strategyVersion === 1;
      this.startupStatus.set(status);
      this.maxRiskPercent.set(readiness?.maxRiskPercent ?? null);
    },
    () => android.os.SystemClock.elapsedRealtime(),
  );
  riskDraft = '';

  ngOnInit(): void {
    void this.startup.start();
  }

  ngOnDestroy(): void {
    this.startup.dispose();
    this.invalidate();
  }

  retry(): void {
    void this.startup.start();
  }

  openSettings(): void {
    this.riskDraft = riskDefaultWithinCap(this.defaultPercent(), this.maxRiskPercent());
    this.settingsError.set('');
    this.loadEditor(this.activeSlot());
    this.settingsOpen.set(true);
  }

  async saveSettings(): Promise<void> {
    const percent = this.riskDraft.trim();
    const cap = this.maxRiskPercent();
    if (cap === null)
      return;

    if (!validRiskDefault(percent, cap)) {
      this.settingsError.set('Enter a percentage greater than 0 and at most ' + cap + '.');
      return;
    }

    if (!await this.confirmDiscard())
      return;

    ApplicationSettings.setString(riskSetting, percent);
    this.defaultPercent.set(percent);
    if (this.input.proposedRisk)
      this.riskEdited = true;
    this.settingsOpen.set(false);
  }

  strategyLabel(slot: StrategySlot): string {
    const title = this.strategies.title(slot);
    return title === slot ? slot : title + ' (' + slot + ')';
  }

  async viewStrategy(slot: StrategySlot): Promise<void> {
    if (slot !== this.selectedSlot() && await this.confirmDiscard())
      this.loadEditor(slot);
  }

  async closeSettings(): Promise<void> {
    if (await this.confirmDiscard())
      this.settingsOpen.set(false);
  }

  private async confirmDiscard(): Promise<boolean> {
    if (!this.strategies.hasUnsavedEdits(this.selectedSlot(), this.strategyTitle, this.strategyJson))
      return true;

    return Dialogs.confirm({
      title: 'Discard unsaved strategy edits?',
      message: 'Your saved strategy will stay as it is.',
      okButtonText: 'Discard edits',
      cancelButtonText: 'Keep editing',
    });
  }

  private loadEditor(slot: StrategySlot): void {
    this.cancelImport();
    this.selectedSlot.set(slot);
    const saved = this.strategies.editor(slot);
    this.strategyTitle = saved.title;
    this.strategyJson = saved.json;
    this.strategyMessage.set('');
  }

  private applyStrategy(change: () => void, message: string): void {
    this.strategyMessage.set('');
    this.strategyError.set('');
    try {
      change();
      this.activeSlot.set(this.strategies.active);
      this.activeTitle.set(this.strategies.title(this.strategies.active));
      this.loadEditor(this.strategies.active);
      this.invalidate();
      this.strategyMessage.set(message);
    } catch (error) {
      this.strategyError.set((error as Error).message);
    }
  }

  async selectStrategy(): Promise<void> {
    if (await this.confirmDiscard())
      this.applyStrategy(() => this.strategies.select(this.selectedSlot()), 'Strategy activated.');
  }

  async resetStrategy(): Promise<void> {
    if (await this.confirmDiscard())
      this.applyStrategy(() => this.strategies.save(this.selectedSlot(), defaultStrategy, null),
        'Strategy reset to standard Validator rules and activated.');
  }

  copyStrategy(): void {
    const json = this.strategies.editor(this.selectedSlot()).json;
    const clipboard = Application.android.context.getSystemService(android.content.Context.CLIPBOARD_SERVICE) as android.content.ClipboardManager;
    clipboard.setPrimaryClip(android.content.ClipData.newPlainText('ForexExecution strategy', json));
    this.strategyMessage.set('Saved strategy JSON copied.');
  }

  previewImport(): void {
    this.cancelImport();
    this.strategyMessage.set('');
    try {
      this.importPreview.set(this.strategies.previewImport(this.strategyJson));
    } catch (error) {
      this.strategyError.set((error as Error).message);
    }
  }

  currentStrategyDescription(): string {
    return ruleSummary(this.strategies.load(this.selectedSlot()));
  }

  confirmImport(): void {
    this.applyStrategy(() => this.strategies.confirmImport(this.selectedSlot(), this.maxRiskPercent(), this.strategyTitle),
      'Strategy saved and activated.');
  }

  cancelImport(): void {
    this.strategies.cancelImport();
    this.importPreview.set(null);
    this.strategyError.set('');
  }

  newCheck(): void {
    for (const [field] of this.fields)
      this.input[field] = '';

    this.riskEdited = false;
    this.invalidate();
  }

  edit(field: TradeField, value: string): void {
    this.input[field] = value;
    if (field === 'proposedRisk')
      this.riskEdited = true;
    if (field === 'accountEquity' && !this.riskEdited)
      this.input.proposedRisk = defaultRiskAmount(value.trim(), riskDefaultWithinCap(this.defaultPercent(), this.maxRiskPercent()));
    this.invalidate();
  }

  chooseSide(side: Side): void {
    if (this.side() !== side) {
      this.side.set(side);
      this.invalidate();
    }
  }

  invalidate(): void {
    this.revision++;
    this.startup.clearCheck();
    this.result.set(null);
    this.requestError.set('');
  }

  label(field: string): string {
    return tradeFields[field as TradeField] ?? field;
  }

  check(): void {
    if (this.busy())
      return;

    this.result.set(null);
    this.requestError.set('');
    const revision = this.revision;
    const errors: Validation['errors'] = [];
    const pricesAndAmounts: Partial<Record<TradeField, number>> = {};
    for (const [field] of this.fields) {
      const value = this.input[field].trim();
      const parsed = Number(value);
      if (!/^-?(?:\d+(?:\.\d*)?|\.\d+)$/.test(value) || !Number.isFinite(parsed)) {
        errors.push({ field, message: value ? 'Enter a decimal number using a dot.' : 'Enter a value.' });
      } else {
        pricesAndAmounts[field] = parsed;
      }
    }

    if (errors.length > 0) {
      this.result.set({ isValid: false, errors, sizing: null });
      return;
    }

    this.startup.queueCheck(() => void this.submit(revision, pricesAndAmounts));
  }

  private async submit(revision: number, pricesAndAmounts: Partial<Record<TradeField, number>>): Promise<void> {
    if (this.revision !== revision)
      return;

    const strategy = this.strategies.strategyForCheck();
    if (strategy && !this.supportsStrategies) {
      this.requestError.set('This server does not support manual strategy rules yet. Try again after the Validator API is updated.');
      return;
    }

    this.busy.set(true);
    try {
      const result = await firstValueFrom(this.http.post<Validation>(VALIDATOR_API_BASE_URL + '/orders/validate', {
        symbol: 'EURUSD',
        direction: this.side(),
        accountCurrency: 'USD',
        ...pricesAndAmounts,
        ...(strategy ? { strategy } : {}),
      }).pipe(timeout(5000)));

      if (this.revision === revision)
        this.result.set(result);
    } catch (error) {
      if (this.revision === revision) {
        this.requestError.set(error instanceof HttpErrorResponse && error.status === 400
          ? 'Each price and amount must fit the validator’s decimal range.'
          : error instanceof HttpErrorResponse && error.status === 429
            ? 'Too many checks. Wait a moment and try again.'
            : 'Could not check the setup within the request timeout. Try Check Trade again.');
      }
    } finally {
      this.busy.set(false);
    }
  }
}
