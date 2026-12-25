import assert from 'node:assert/strict';
import test from 'node:test';
import { defaultStrategy, readStrategy, ruleSummary, StrategySettings } from '../src/app/home/manual-strategy.ts';

const custom = { ...defaultStrategy, maxRiskPercent: 1, minRewardToRisk: 2.5 };
const memory = () => {
  const values = new Map();
  return {
    getString: (key, fallback) => values.get(key) ?? fallback,
    setString: (key, value) => values.set(key, value),
  };
};

test('the editable default preserves server rules, and edits persist across launches', () => {
  const store = memory();
  const settings = new StrategySettings(store);
  assert.equal(settings.active, 'Default EUR/USD');
  assert.deepEqual(settings.load(settings.active), defaultStrategy);
  settings.save(settings.active, custom, 2);
  const restarted = new StrategySettings(store);
  assert.deepEqual(restarted.load(restarted.active), custom);
  restarted.save(restarted.active, defaultStrategy, null);
  assert.deepEqual(settings.load(settings.active), defaultStrategy);
});

test('copy and import round trip rules only after confirmation', () => {
  const settings = new StrategySettings(memory());
  const json = JSON.stringify(custom);
  assert.deepEqual(readStrategy(json), custom);
  assert.match(ruleSummary(settings.previewImport(json)), /2.5:1/);
  assert.equal(settings.active, 'Default EUR/USD');
  settings.confirmImport('Custom 2', 2);
  assert.equal(settings.active, 'Custom 2');
  assert.deepEqual(settings.load(settings.active), custom);
  settings.select('Default EUR/USD');
  assert.deepEqual(settings.load(settings.active), defaultStrategy);
});

test('cancelled import changes neither the active slot nor saved rules', () => {
  const settings = new StrategySettings(memory());
  settings.save('Custom 1', custom, 2);
  settings.previewImport(JSON.stringify(defaultStrategy));
  settings.cancelImport();
  settings.confirmImport('Custom 1', 2);
  assert.equal(settings.active, 'Custom 1');
  assert.deepEqual(settings.load('Custom 1'), custom);
});

test('reject malformed, unsupported, oversized, and private input fields', () => {
  const valid = JSON.stringify(custom);
  for (const invalid of ['{', '[]', '{}', valid + ' '.repeat(1024),
    valid.replace('"version":1', '"version":2'),
    valid.replace('"version":1', '"version":1,"version":1'),
    valid.replace('"manual-trade"', '"breakout"'),
    valid.replace('EURUSD', 'GBPUSD'),
    valid.replace('2.5', '"2.5"'),
    valid.replace('2.5', '0.00001'),
    valid.replace('2.5', '101'),
    valid.replace('2.5', '1e999'),
    valid.replace('2.5', '2.5,"accountEquity":10000')]) {
    assert.throws(() => readStrategy(invalid), Error, invalid);
  }
});

test('save and import cannot exceed the ready server risk cap', () => {
  const settings = new StrategySettings(memory());
  assert.throws(() => settings.save('Custom 1', custom, null), /Wait/);
  settings.previewImport(JSON.stringify(custom));
  assert.throws(() => settings.confirmImport('Custom 1', 0.75), /server cap/);
  assert.equal(settings.active, 'Default EUR/USD');
  assert.deepEqual(settings.load('Custom 1'), defaultStrategy);
  settings.confirmImport('Custom 1', 1);
  assert.deepEqual(settings.load('Custom 1'), custom);
});

test('switching views loads each saved JSON and only activation changes validation rules', () => {
  const settings = new StrategySettings(memory());
  settings.save('Custom 1', custom, 2);
  settings.save('Custom 2', { ...defaultStrategy, minRewardToRisk: 3 }, 2);
  settings.select('Custom 1');

  assert.deepEqual(readStrategy(settings.editor('Custom 2').json), { ...defaultStrategy, minRewardToRisk: 3 });
  assert.deepEqual(settings.strategyForCheck(), custom);
  settings.select('Custom 2');
  assert.equal(settings.strategyForCheck().minRewardToRisk, 3);
  settings.select('Default EUR/USD');
  assert.equal(settings.strategyForCheck(), undefined);
});

test('renaming requires confirmation and persists per slot without altering exported or submitted rules', () => {
  const store = memory();
  const settings = new StrategySettings(store);
  settings.save('Custom 1', custom, 2);
  const original = settings.editor('Custom 1');
  assert.equal(original.title, 'Custom 1');
  assert.equal(settings.hasUnsavedEdits('Custom 1', original.title, original.json), false);
  assert.equal(settings.hasUnsavedEdits('Custom 1', 'London setup', original.json), true);
  assert.equal(settings.hasUnsavedEdits('Custom 1', original.title, original.json + ' '), true);

  settings.previewImport(original.json);
  settings.cancelImport();
  settings.confirmImport('Custom 1', 2, 'London setup');
  assert.equal(settings.title('Custom 1'), original.title);

  settings.previewImport(original.json);
  assert.throws(() => settings.confirmImport('Custom 1', 2, '   '), /title/);
  assert.equal(settings.title('Custom 1'), original.title);
  settings.confirmImport('Custom 1', 2, ' London setup ');

  const restarted = new StrategySettings(store);
  assert.equal(restarted.active, 'Custom 1');
  assert.equal(restarted.title(restarted.active), 'London setup');
  assert.equal(restarted.title('Custom 2'), 'Custom 2');
  assert.equal(restarted.editor('Custom 1').json, original.json);
  assert.deepEqual(restarted.strategyForCheck(), custom);
});
