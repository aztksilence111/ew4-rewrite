'use strict';
// Run against an isolated profile with MacDonald 49/4901 plus two other commanders.
const assert = require('node:assert/strict'), fs = require('node:fs'), path = require('node:path');
const {createRequire} = require('node:module');
const {chromium} = createRequire('C:/Users/WIN11/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/_probe.cjs')('playwright');
const base = process.argv[2], output = path.resolve(process.argv[3]);
(async () => {
  const browser = await chromium.launch({headless: true, executablePath: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  const report = {checks: 0, errors: [], missing: []};
  const check = (value, label) => {assert.ok(value, label); report.checks++;};
  try {
    for (const compat of [false, true]) for (const viewport of [{width: 1280, height: 720}, {width: 844, height: 390}]) {
      const page = await browser.newPage({viewport, hasTouch: true});
      page.on('pageerror', error => report.errors.push(error.message));
      page.on('response', response => {if (response.status() >= 400) report.missing.push(response.url());});
      if (compat) await page.route(base + '/', async route => {
        const response = await route.fetch();
        await route.fulfill({response, body: (await response.text()).replace(/((?:src|href)=")(?!compat\/)([^"/]+\.(?:js|css)\?[^"\s]+")/g, '$1compat/$2')});
      });
      await page.goto(base); await page.waitForFunction(() => startupReady);
      await page.locator('#main-settings').click(); await page.locator('#commander-records-open').click();
      await page.waitForFunction(() => commanderRecords.entries?.length === 3);
      const names = await page.locator('.commander-records-card span').allTextContents();
      check(names.length === 3 && new Set(names).size === 3, 'one card per name');
      check(names.filter(name => name === '麦克唐纳').length === 1, 'reported MacDonald duplicate merged');
      await page.locator('.commander-records-card').filter({hasText: '麦克唐纳'}).click();
      check(JSON.stringify(await page.locator('#commander-records-detail [data-record-value]').allTextContents()) === JSON.stringify(['10', '90', '6', '4']), 'detail combines both IDs and takes maximum damage');
      await page.locator('#commander-records-detail .close-icon').click();
      for (const field of ['', 'defeatedTroops', 'maximumDamage', 'stagesCleared', 'conquestsCleared']) {
        await page.locator('#commander-records-sort').click();
        await page.locator('[data-record-sort="' + field + '"]').click();
        const actual = await page.locator('.commander-records-card span').allTextContents();
        const entries = await page.evaluate(() => commanderRecords.entries);
        const expected = [...entries]; if (field) expected.sort((a, b) => b.stats[field] - a.stats[field]);
        check(JSON.stringify(actual) === JSON.stringify(expected.map(entry => entry.name)), 'sort ' + field + ' uses merged totals');
        check(actual.filter(name => name === '麦克唐纳').length === 1, 'sort preserves unique card');
      }
      await page.locator('#commander-records-close').click(); await page.locator('#commander-records-open').click();
      await page.waitForFunction(() => commanderRecords.entries?.length === 3);
      check(await page.evaluate(() => commanderRecords.entries.find(entry => entry.name === '麦克唐纳').stats.defeatedTroops === 10), 'reopening does not add totals twice');
      await page.close();
    }
    check(report.errors.length === 0 && report.missing.length === 0, 'no script errors or missing resources');
    fs.writeFileSync(output, JSON.stringify(report, null, 2) + '\n'); console.log(JSON.stringify(report));
  } finally {await browser.close();}
})().catch(error => {console.error(error.message); process.exitCode = 1;});
