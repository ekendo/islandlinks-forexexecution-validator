import assert from 'node:assert/strict';
import test from 'node:test';
import { ValidatorStartup } from '../src/app/home/validator-startup.ts';
import { defaultRiskAmount, riskDefaultWithinCap } from '../src/app/home/risk-default.ts';
import { validatorOrigin } from '../build-profile.cjs';

const ready = { service: 'ForexExecution.Validator', version: 1, status: 'ready', maxRiskPercent: 0.75 };

function harness(probe) {
  const states = [];
  let clock = 0;
  const session = new ValidatorStartup(probe, (status, response) => states.push({ status, response }),
    () => clock, async delay => { clock += delay; }, 6000);
  return { session, states };
}

test('delayed startup sends one check after a valid readiness response despite duplicate taps', async () => {
  const first = Promise.withResolvers();
  let probes = 0;
  let checks = 0;
  const { session, states } = harness(async timeout => {
    assert.ok(timeout <= 5000);
    if (++probes === 1)
      return first.promise;
    return ready;
  });
  const run = session.start();
  session.queueCheck(() => checks++);
  session.queueCheck(() => checks++);
  assert.equal(checks, 0);
  first.resolve({ status: 'starting' });
  await run;
  assert.equal(checks, 1);
  assert.deepEqual(states.at(-1), { status: 'ready', response: ready });
});

for (const response of [
  'HTML from a host proxy',
  { ...ready, service: 'ForexExecution.Api' },
  { ...ready, version: 2 },
  { ...ready, maxRiskPercent: '2' },
  { ...ready, maxRiskPercent: 101 },
]) {
  test('an unrelated or malformed 200 response times out without submitting ' + JSON.stringify(response), async () => {
    let checks = 0;
    const { session, states } = harness(async () => response);
    const run = session.start();
    session.queueCheck(() => checks++);
    await run;
    assert.equal(checks, 0);
    assert.equal(states.at(-1).status, 'unavailable');
  });
}

test('Retry preserves the pending check and its entered inputs', async () => {
  let available = false;
  const trade = { entry: '1.1000', stop: '1.0900' };
  const completed = [];
  const { session, states } = harness(async () => available ? ready : null);
  const run = session.start();
  session.queueCheck(() => completed.push(trade));
  await run;
  assert.equal(states.at(-1).status, 'unavailable');
  assert.deepEqual(completed, []);
  available = true;
  await session.start();
  assert.deepEqual(completed, [{ entry: '1.1000', stop: '1.0900' }]);
});

test('an edit during startup discards the queued check', async () => {
  let checked = false;
  const deferred = Promise.withResolvers();
  const { session } = harness(() => deferred.promise);
  const run = session.start();
  session.queueCheck(() => { checked = true; });
  session.clearCheck();
  deferred.resolve(ready);
  await run;
  assert.equal(checked, false);
});

test('a lower server cap only changes the effective default for a fresh form', () => {
  const savedDefault = '2';
  const currentRisk = defaultRiskAmount('10000', savedDefault);
  assert.equal(currentRisk, '200.00');
  const updatedDefault = riskDefaultWithinCap(savedDefault, ready.maxRiskPercent);
  assert.equal(updatedDefault, '0.75');
  assert.equal(defaultRiskAmount('10000', updatedDefault), '75.00');
});

test('hosted profile requires HTTPS and rejects local origins', () => {
  assert.equal(validatorOrigin('local'), 'http://127.0.0.1:5081');
  assert.equal(validatorOrigin('local', 'http://10.0.2.2:5081'), 'http://10.0.2.2:5081');
  assert.equal(validatorOrigin('hosted', 'https://validator-beta.onrender.com'), 'https://validator-beta.onrender.com');
  for (const origin of [undefined, 'http://validator-beta.onrender.com', 'https://localhost', 'https://127.0.0.1',
    'https://10.0.2.2', 'https://[::1]', 'https://validator.local', 'https://name:pass@validator-beta.onrender.com'])
    assert.throws(() => validatorOrigin('hosted', origin));
});
