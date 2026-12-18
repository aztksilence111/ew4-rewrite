'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');
const { createRequire } = require('node:module');
const { chromium } = createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base = process.argv[2] || 'http://127.0.0.1:56477';
const output = process.argv[3];
const report = { checks: 0, errors: [], missing: [], device: 'Edge with touch; no physical Android device' };
const check = (value, label) => { assert.ok(value, label); report.checks++; };
(async () => {
  const browser = await chromium.launch({ headless: true, executablePath: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe' });
  const page = await browser.newPage({ viewport: { width: 1280, height: 582 }, hasTouch: true, deviceScaleFactor: 1.5 });
  page.on('pageerror', e => report.errors.push(e.message));
  page.on('response', r => { if (r.status() >= 400) report.missing.push(r.url()); });
  try {
    if (process.argv.includes('--baseline')) for (const name of ['menus.js', 'commander-workflows.js']) {
      await page.route('**/' + name + '?*', route => route.fulfill({ contentType: 'text/javascript', path: path.join(__dirname, '../build/release-0.2.50-20261125/web/wwwroot', name) }));
    }
    if (process.argv.includes('--compat')) await page.route(base + '/', async route => {
      const response = await route.fetch();
      await route.fulfill({ response, body: (await response.text()).replace(/((?:src|href)=")(?!compat\/)([^"/]+\.(?:js|css)\?[^"\s]+")/g, '$1compat/$2') });
    });
    await page.goto(base);
    await page.waitForFunction(() => startupReady);
    await page.locator('#headquarters').tap();
    await page.waitForFunction(() => !menus.pageTransition && menus.data);
    await page.evaluate(async () => {
      while (menus.data.roster.length < 2) {
        if (!menus.data.offers[0].length) await menus.updateAccount({ op: 'refresh', group: 0 });
        const id = menus.data.offers[0][0], d = menus.data.definitions.find(d => d.id === id);
        await menus.updateAccount({ op: d.price > 0 ? 'recruit' : 'recruit_badge', commander: id, group: 0 });
      }
    });
    await page.evaluate(() => {
      window.hqNodes = [...document.querySelectorAll('#hq-roster [data-commander]')];
    });
    for (const selector of ['#hq-roster .commander-open', '#hq-roster .commander-info', '#hq-princess']) {
      await page.locator(selector).first().tap();
      await page.locator('#close-detail').tap();
      check(await page.evaluate(() => hqNodes.every(n => n.parentElement === document.getElementById('hq-roster'))), selector + ' retains headquarters portraits');
    }
    await page.evaluate(() => menus.shop());
    await page.waitForFunction(() => document.querySelector('[data-native-id=grid_seller] .native-item[data-item-id] img')?.naturalWidth);
    const selection = await page.evaluate(async () => {
      const data = await rpc('commerce', { cell: -1 });
      const offer = data.offers.find(o => o.available && data.items.find(i => i.id === o.itemId)?.consumable) || data.offers.find(o => o.available);
      const item = data.items.find(i => i.id === offer.itemId);
      window.shopBefore = data;
      window.shopNodes = { seller: [...document.querySelectorAll('[data-native-id=grid_seller] .native-item')], buyer: [...document.querySelectorAll('[data-native-id=grid_buyer] .native-item')], refresh: document.querySelector('.shop-refresh img') };
      document.querySelector('[data-native-id=grid_seller] [data-item-id="' + item.id + '"]').click();
      return { id: item.id, quantity: item.quantity, price: offer.price };
    });
    const committed = page.waitForResponse(r => new URL(r.url()).pathname === '/api/commerce' && r.request().method() === 'POST');
    await page.locator('[data-native-id=btn_buy]').evaluate(b => { b.click(); b.click(); });
    await committed;
    await page.waitForFunction(() => document.querySelector('[data-native-id=btn_buy]').hidden);
    const purchase = await page.evaluate(async id => {
      const data = await rpc('commerce', { cell: -1 });
      const seller = document.querySelector('[data-native-id=grid_seller]'), buyer = document.querySelector('[data-native-id=grid_buyer]');
      return { seller: shopNodes.seller.every(n => n.parentElement === seller), buyer: shopNodes.buyer.filter(n => n.dataset.itemId).every(n => n.parentElement === buyer), refresh: shopNodes.refresh === document.querySelector('.shop-refresh img'), quantity: data.items.find(i => i.id === id).quantity, medals: data.medals, previousMedals: shopBefore.medals, pressed: document.querySelectorAll('.native-item[aria-pressed=true]').length };
    }, selection.id);
    check(purchase.quantity === selection.quantity + 1 && purchase.medals === purchase.previousMedals - selection.price, 'double click buys exactly once with authoritative quantity and balance');
    check(purchase.seller && purchase.buyer && purchase.refresh, 'purchase retains existing stock, inventory and refresh images');
    check(purchase.pressed === 0, 'purchase clears selection');
    await page.evaluate(id => document.querySelector('[data-native-id=grid_buyer] [data-item-id="' + id + '"]').click(), selection.id);
    const sellEnabled = await page.locator('[data-native-id=btn_buy]').isEnabled();
    check(sellEnabled, 'purchased item can be sold');
    const sold = page.waitForResponse(r => new URL(r.url()).pathname === '/api/commerce');
    await page.locator('[data-native-id=btn_buy]').tap(); await sold;
    await page.waitForFunction(() => document.querySelector('[data-native-id=btn_buy]').hidden);
    check(await page.evaluate(async ({ id, quantity }) => {
      const data = await rpc('commerce', { cell: -1 });
      return data.items.find(i => i.id === id).quantity === quantity && shopNodes.seller.every(n => n.parentElement === document.querySelector('[data-native-id=grid_seller]'));
    }, selection), 'sale updates quantity and retains stock images');
    await page.evaluate(() => {
      window.stockNodes = [...document.querySelector('[data-native-id=grid_seller]').children];
      window.inventoryNodes = [...document.querySelector('[data-native-id=grid_buyer]').children];
      window.decodeCalls = 0;
      const decode = HTMLImageElement.prototype.decode;
      window.restoreDecode = () => { HTMLImageElement.prototype.decode = decode; };
      const gate = new Promise(resolve => { window.releaseDecode = resolve; });
      HTMLImageElement.prototype.decode = function () {
        const decoded = decode.call(this);
        if (!this.isConnected && this.closest('.native-item')) { decodeCalls++; return Promise.all([gate, decoded]); }
        return decoded;
      };
    });
    await page.locator('.shop-refresh').tap();
    await page.waitForFunction(() => decodeCalls > 0);
    check(await page.evaluate(() => stockNodes.every(n => n.parentElement === document.querySelector('[data-native-id=grid_seller]'))), 'stock remains visible while replacement images decode');
    check(await page.locator('.shop-refresh').isDisabled(), 'refresh stays locked through image decoding');
    await page.evaluate(() => { releaseDecode(); restoreDecode(); });
    await page.waitForFunction(() => !document.querySelector('.shop-refresh').disabled);
    check(await page.evaluate(() => inventoryNodes.every(n => n.parentElement === document.querySelector('[data-native-id=grid_buyer]')) && [...document.querySelectorAll('[data-native-id=grid_seller] img')].every(i => i.complete && i.naturalWidth)), 'refresh commits decoded stock and preserves inventory');
    for (const size of [{ width: 844, height: 390 }, { width: 390, height: 844 }]) {
      await page.setViewportSize(size);
      check(await page.locator('.shop-refresh').isVisible(), 'shop refresh visible at ' + size.width);
    }
    await page.evaluate(() => {
      window.decodeCalls = 0;
      const decode = HTMLImageElement.prototype.decode;
      window.restoreDecode = () => { HTMLImageElement.prototype.decode = decode; };
      const gate = new Promise(resolve => { window.releaseDecode = resolve; });
      HTMLImageElement.prototype.decode = function () {
        const decoded = decode.call(this);
        if (!this.isConnected && this.closest('.native-item')) { decodeCalls++; return Promise.all([gate, decoded]); }
        return decoded;
      };
    });
    await page.locator('.shop-refresh').tap();
    await page.waitForFunction(() => decodeCalls > 0);
    await page.locator('#close-detail').tap();
    await page.evaluate(() => { releaseDecode(); restoreDecode(); });
    await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
    check(await page.locator('#detail-modal').isHidden(), 'closing during decode prevents a late stock commit from reopening shop');
    await page.evaluate(() => menus.shop());
    check(await page.evaluate(async () => {
      const data = await rpc('commerce', { cell: -1 });
      return data.offers.every(o => document.querySelector('[data-native-id=grid_seller]').children[o.slot]?.dataset.itemId === o.itemId);
    }), 'reopened shop uses authoritative refreshed stock');
    await page.locator('#close-detail').tap();
    await page.evaluate(() => start('conquest1', 'fra'));
    const unit = await page.evaluate(async () => {
      for (const unit of state.units.filter(u => u.owner === state.playerFaction)) {
        const s = await rpc('action', { op: 'select', cell: unit.cell, unit: unit.id, revision: state.revision });
        if (s.deploy) return unit.id;
      }
      return null;
    });
    check(unit, 'real deployable unit');
    await page.evaluate(() => {
      window.rosterDraws = 0; window.drawAfterCurtain = 0;
      const draw = menus.drawRoster;
      menus.drawRoster = function () { rosterDraws++; if (!this.pageTransition) drawAfterCurtain++; return draw.call(this); };
    });
    await page.evaluate(unit => menus.deployGeneral(unit, state.revision), unit);
    check(await page.evaluate(() => rosterDraws === 1 && drawAfterCurtain === 0), 'deployment draws once under the transition curtain');
    check(await page.evaluate(async () => {
      const available = await rpc('deployment', { unit: menus.deployment, revision: state.revision });
      return menus.data.roster.every(c => c.locked === !available.commanders.includes(c.id)) && [...document.querySelectorAll('#hq-roster img')].every(i => i.complete && i.naturalWidth);
    }), 'deployment eligibility and decoded portraits agree with backend');
    await page.locator('#hq-roster .commander-info').first().tap();
    await page.locator('#close-detail').tap();
    check(await page.evaluate(() => rosterDraws === 1), 'closing deployment details preserves roster');
    await page.locator('#hq-back').tap();
    check(await page.locator('#play').isVisible(), 'deployment returns to battle');
    check(report.errors.length === 0 && report.missing.length === 0, 'no script errors or missing assets');
  } catch (e) { report.failure = e.message; process.exitCode = 1; }
  finally {
    await browser.close();
    if (output) await fs.writeFile(output, JSON.stringify(report, null, 2));
    console.log(JSON.stringify(report));
  }
})();
