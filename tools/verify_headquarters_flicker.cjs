'use strict';
const assert = require('node:assert/strict');
const { createRequire } = require('node:module');
const { chromium } = createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base = process.argv[2] || 'http://127.0.0.1:56323';

(async () => {
  const browser = await chromium.launch({ headless: true, executablePath: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe' });
  const page = await browser.newPage({ viewport: { width: 1280, height: 582 }, hasTouch: true, deviceScaleFactor: 1.5 });
  const errors = [], missing = [];
  page.on('pageerror', error => errors.push(error.message));
  page.on('response', response => { if (response.status() >= 400) missing.push(response.url()); });
  try {
    if (process.argv.includes('--compat')) await page.route(base + '/', async route => {
      const response = await route.fetch();
      const body = (await response.text()).replace(/((?:src|href)=")(?!compat\/)([^"/]+\.(?:js|css)\?[^"\s]+")/g, '$1compat/$2');
      await route.fulfill({ response, body });
    });
    await page.goto(base);
    await page.waitForFunction(() => startupReady);
    await page.locator('#headquarters').tap();
    await page.locator('#hq-recruit').waitFor();
    await page.waitForFunction(() => !menus.pageTransition);
    await page.evaluate(async () => {
      if (menus.data.roster.length) return;
      const id = menus.data.offers[0][0];
      const definition = menus.data.definitions.find(candidate => candidate.id === id);
      await menus.updateAccount({ op: definition.price > 0 ? 'recruit' : 'recruit_badge', commander: id, group: 0 });
      if (!menus.data.offers[0].length) await menus.updateAccount({ op: 'refresh', group: 0 });
    });
    await page.locator('#hq-recruit').tap();
    await page.waitForFunction(() => document.querySelector('#hq-roster [data-offer] img')?.naturalWidth);
    await page.waitForFunction(() => !menus.pageTransition);
    const academy = await page.evaluate(async () => {
      const roster = document.getElementById('hq-roster');
      const tabs = [...document.querySelectorAll('#hq-filters [role=tab]')];
      const refresh = document.getElementById('hq-refresh');
      const originalCards = [...roster.children];
      const retained = () => originalCards.every((card, index) => card === roster.children[index]);
      const frame = () => new Promise(resolve => requestAnimationFrame(resolve));
      const offer = roster.querySelector('[data-offer] .commander-open');
      offer.click();
      const initialSelection = menus.offer;
      tabs[0].click();
      const sameSection = retained() && menus.offer === initialSelection;
      const decode = HTMLImageElement.prototype.decode;
      let release;
      const pending = new Promise(resolve => { release = resolve; });
      HTMLImageElement.prototype.decode = function () {
        const decoded = decode.call(this);
        return this.closest('[data-offer]') && !this.isConnected ? Promise.all([pending, decoded]) : decoded;
      };
      let oldSectionWhileLoading, tabsRetained, latestSectionWins, decodedAtCommit;
      try {
        tabs[1].click();
        await frame();
        oldSectionWhileLoading = retained() && menus.rating === 0;
        document.querySelectorAll('#hq-filters [role=tab]')[2].click();
        await frame();
        release();
        const deadline = performance.now() + 3000;
        while (menus.rating !== 2 && performance.now() < deadline) await frame();
        latestSectionWins = menus.rating === 2 && roster.dataset.count === '2';
        tabsRetained = tabs.every((tab, index) => tab === document.querySelectorAll('#hq-filters [role=tab]')[index])
          && refresh === document.getElementById('hq-refresh') && tabs[2].getAttribute('aria-selected') === 'true';
        decodedAtCommit = [...roster.querySelectorAll('[data-offer] img')].every(image => image.complete && image.naturalWidth);
      } finally {
        release();
        HTMLImageElement.prototype.decode = decode;
      }
      return { sameSection, oldSectionWhileLoading, latestSectionWins, tabsRetained, decodedAtCommit };
    });
    await page.locator('#hq-back').tap();
    await page.locator('#hq-shop').waitFor();
    await page.waitForFunction(() => !menus.pageTransition);
    await page.locator('#hq-shop').tap();
    await page.locator('[data-layout=form_shop]').waitFor();
    await page.evaluate(() => {
      window.hqPortraits = [...document.querySelectorAll('#hq-roster [data-commander]')].map(card => [card, card.querySelector('img')]);
      window.hqBalance = document.querySelector('#hq-medals').children[1];
    });
    const headquarters = () => page.waitForResponse(response => new URL(response.url()).pathname === '/api/headquarters');
    const closed = headquarters();
    await page.locator('#close-detail').tap();
    await closed;
    await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
    const shop = await page.evaluate(() => ({
      rosterRetained: hqPortraits.every(([card, image]) => card.parentElement?.id === 'hq-roster' && card.contains(image) && image.complete && image.naturalWidth),
      balanceRetained: hqBalance === document.querySelector('#hq-medals').children[1],
      closed: document.getElementById('detail-modal').hidden
    }));
    const result = { ...academy, ...shop, errors, missing };
    console.log(JSON.stringify(result));
    assert(Object.values({ ...academy, ...shop }).every(Boolean), 'headquarters kept a continuous view');
    assert.deepEqual(errors, []);
    assert.deepEqual(missing, []);
  } finally {
    await browser.close();
  }
})().catch(error => {
  console.error(error.message);
  process.exitCode = 1;
});
