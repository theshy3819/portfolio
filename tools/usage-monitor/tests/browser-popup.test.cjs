const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const test = require('node:test');
const code = fs.readFileSync(require.resolve('../browser-extension/popup.js'), 'utf8');

function run(protocol, chrome) {
  const elements = new Map();
  const element = id => {
    if (!elements.has(id)) elements.set(id, {
      hidden: id === 'installation', value: '', checked: false, textContent: '', handlers: {},
      addEventListener(type, handler) { this.handlers[type] = handler; }
    });
    return elements.get(id);
  };
  const context = { document: { getElementById: element }, location: { protocol }, URL, chrome };
  vm.runInNewContext(code, context);
  return element;
}
const settle = () => new Promise(resolve => setImmediate(resolve));

test('Opening popup.html as a file with chrome={} shows installation, no error or active form', () => {
  const el = run('file:', {});
  assert.equal(el('installation').hidden, false);
  assert.equal(el('connection').hidden, true);
  assert.equal(el('connect').handlers.click, undefined);
});

test('Opening the file without any chrome object also shows installation', () => {
  const el = run('file:', undefined);
  assert.equal(el('installation').hidden, false);
});

test('Extension context missing storage shows reload instructions', () => {
  const el = run('chrome-extension:', { runtime: { id: 'test' } });
  assert.match(el('installation-title').textContent, /다시 로드/);
  assert.equal(el('connection').hidden, true);
});

test('Installed extension still loads saved settings and connects a dedicated tab', async () => {
  const values = { pairingKey: 'A'.repeat(64), profileId: 'claude-web', accountLabel: '개인 Pro', autoRefresh: true };
  const saved = [];
  let tabRequests = 0;
  const chrome = {
    runtime: { id: 'test' },
    storage: { local: { async get() { return values; }, async set(data) { saved.push(data); } } },
    tabs: { async create(options) { assert.equal(options.url, 'https://claude.ai/settings/usage'); tabRequests++; return { id: 42 }; } }
  };
  const el = run('chrome-extension:', chrome);
  await settle();
  assert.equal(el('account').value, '개인 Pro');
  assert.equal(el('key').value, values.pairingKey);
  assert.equal(el('installation').hidden, true);
  await el('connect').handlers.click();
  assert.equal(tabRequests, 1);
  assert.equal(saved[1].managedTabId, 42);
});

test('Storage errors on initial load and manual refresh are handled visibly', async () => {
  const chrome = { runtime: { id: 'test' }, storage: { local: { async get() { throw new Error('Storage unavailable'); } } } };
  const el = run('chrome-extension:', chrome);
  await settle();
  assert.match(el('status').textContent, /설정을 불러오지 못했습니다/);
  await el('refresh').handlers.click();
  assert.equal(el('status').textContent, 'Storage unavailable');
});
