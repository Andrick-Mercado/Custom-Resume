import fs from 'node:fs';
import path from 'node:path';
import { test, expect } from '../fixtures.mjs';
import { BASE, SITE_ROOT, cardPages, fullName, routes } from '../site.mjs';

for (const { route, text } of routes) {
  test(`prerendered /${route}`, () => {
    const html = fs.readFileSync(path.join(SITE_ROOT, route, 'index.html'), 'utf8');
    expect(html).toContain(`<base href="${BASE}"`);
    expect(html, 'the app had finished loading').not.toContain('Loading...');
    expect(html).toContain('mud-layout');
  });

  test(`boots /${route}`, async ({ page, open, problems }) => {
    const response = await open(route);
    expect(response.status()).toBe(200);
    await expect(page.locator('.mud-main-content')).toContainText(text);
    await expect(page.locator('.mud-appbar')).toContainText(fullName);
    expect(problems).toEqual([]);
  });
}

test('the menu opens every page', async ({ page, open, isMobile, problems }) => {
  await open('');
  for (const { endpoint, title } of cardPages) {
    if (isMobile) await page.locator('.mud-appbar button').first().click();
    await page.locator('.mud-drawer').getByRole('link', { name: title, exact: true }).first().click();
    await expect(page).toHaveURL(new RegExp(`${BASE}card/${endpoint}/?$`));
    if (isMobile) await expect(page.locator('.mud-drawer--open')).toHaveCount(0);
  }
  expect(problems).toEqual([]);
});

test('an unknown address says so', async ({ page, open }) => {
  const response = await open('nope');
  expect(response.status()).toBe(404);
  await expect(page.getByRole('alert')).toContainText("nothing at this address");
});
