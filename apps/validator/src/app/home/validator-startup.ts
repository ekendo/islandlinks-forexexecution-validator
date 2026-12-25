export type StartupStatus = 'starting' | 'ready' | 'unavailable';

export interface Readiness {
  service: 'ForexExecution.Validator';
  version: 1;
  status: 'ready';
  maxRiskPercent: number;
  strategyVersion?: 1;
}

function isReadiness(value: unknown): value is Readiness {
  if (typeof value !== 'object' || value === null)
    return false;

  const response = value as Partial<Readiness>;
  return response.service === 'ForexExecution.Validator' && response.version === 1 &&
    response.status === 'ready' && typeof response.maxRiskPercent === 'number' &&
    response.maxRiskPercent > 0 && response.maxRiskPercent <= 100;
}

export class ValidatorStartup {
  private readyAt = -Infinity;
  private starting = false;
  private disposed = false;
  private check?: () => void;

  constructor(
    private readonly probe: (timeoutMs: number) => Promise<unknown>,
    private readonly update: (status: StartupStatus, readiness?: Readiness) => void,
    private readonly now = () => performance.now(),
    private readonly delay = (ms: number) => new Promise<void>(resolve => setTimeout(resolve, ms)),
    private readonly waitMs = 60_000,
  ) {}

  queueCheck(check: () => void): void {
    if (this.disposed || this.check)
      return;

    if (this.now() - this.readyAt < 10_000) {
      check();
      return;
    }

    this.check = check;
    void this.start();
  }

  clearCheck(): void {
    this.check = undefined;
  }

  dispose(): void {
    this.disposed = true;
    this.clearCheck();
  }

  async start(): Promise<void> {
    if (this.starting || this.disposed)
      return;

    this.starting = true;
    this.readyAt = -Infinity;
    this.update('starting');
    const deadline = this.now() + this.waitMs;

    try {
      while (!this.disposed && this.now() < deadline) {
        let response: unknown;
        try {
          response = await this.probe(Math.min(5_000, deadline - this.now()));
        } catch {
          // A sleeping host can fail several short probes before its app answers.
        }

        if (!this.disposed && this.now() < deadline && isReadiness(response)) {
          this.readyAt = this.now();
          this.update('ready', response);
          const check = this.check;
          this.clearCheck();
          check?.();
          return;
        }

        const remaining = deadline - this.now();
        if (!this.disposed && remaining > 0)
          await this.delay(Math.min(2_000, remaining));
      }

      if (!this.disposed)
        this.update('unavailable');
    } finally {
      this.starting = false;
    }
  }
}
