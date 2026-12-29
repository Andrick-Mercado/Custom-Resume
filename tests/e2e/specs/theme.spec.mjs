import fs from 'node:fs';
import path from 'node:path';
import { test, expect } from '../fixtures.mjs';
import { SITE_ROOT, database, routes } from '../site.mjs';

const enabled = database.configurations.enableDarkMode;
const themeButton = (page) => page.getByRole('button', { name: 'Dark theme' });

/** Every theme that was on screen since the page was opened, prerendered markup included. */
const seen = (page) => page.evaluate(() => window.__seen);

test.beforeEach(async ({ page }) => {
  // Looks at every frame and compares brightness, so that the colours of the site do not matter.
  await page.addInitScript(() => {
    window.__seen = [];
    let wasFilled = false;
    const sample = () => {
      const body = document.body && getComputedStyle(document.body);
      const [r, g, b, alpha] = body?.backgroundColor.match(/[\d.]+/g).map(Number) ?? [];
      // Without a colour of its own the page has that of the browser, which follows color-scheme.
      const dark = alpha === 0 || !body
        ? getComputedStyle(document.documentElement).colorScheme === 'dark'
        : (r + g + b) / 3 < 128;
      const icons = [...document.querySelectorAll('[aria-label="Dark theme"]')].filter((button) => button.checkVisibility()).length;
      const filled = !!document.querySelector('.mud-layout');
      const state = `${dark ? 'dark' : 'light'}${icons > 1 ? ' with two buttons' : ''}${wasFilled && !filled ? ' and empty' : ''}`;
      wasFilled ||= filled;
      if (document.body && window.__seen.at(-1) !== state) window.__seen.push(state);
      requestAnimationFrame(sample);
    };
    requestAnimationFrame(sample);
  });
});

// A page can be painted before all of it has arrived. Were the light colours first, a dark page could start light.
test('prerendered pages carry the dark colours ahead of the light ones', () => {
  test.skip(!enabled, 'the owner turned dark mode off');
  for (const { route } of routes) {
    const html = fs.readFileSync(path.join(SITE_ROOT, route, 'index.html'), 'utf8');
    const dark = html.indexOf(':root.mud-preload-dark{--mud-palette-black');
    expect(dark, `/${route}`).toBeGreaterThan(0);
    expect(dark, `/${route}`).toBeLessThan(html.indexOf(':root{--mud-palette-black'));
  }
});

for (const system of ['light', 'dark']) {
  const other = system === 'dark' ? 'light' : 'dark';

  test.describe(`with a ${system} operating system`, () => {
    test.use({ colorScheme: system });

    test('the theme follows it until the visitor chooses, and never flashes', async ({ page, open, problems }) => {
      test.skip(!enabled, 'the owner turned dark mode off');
      await open('');
      expect(await seen(page)).toEqual([system]);

      for (const chosen of [other, system]) {
        await themeButton(page).click();
        await expect.poll(async () => (await seen(page)).at(-1)).toBe(chosen);
        await open('');
        await expect(themeButton(page)).toHaveCount(1);
        expect(await seen(page)).toEqual([chosen]);
      }
      expect(problems).toEqual([]);
    });

    test('the page has the right theme without the app', async ({ page }) => {
      test.skip(!enabled, 'the owner turned dark mode off');
      await page.route('**/_framework/**', (route) => route.abort());
      await page.addInitScript((dark) => localStorage.setItem('Preferences', JSON.stringify({ DarkMode: dark })), other === 'dark');
      for (const { route } of routes) {
        await page.goto(route);
        await expect(page.locator('.mud-layout')).toBeVisible();
        await expect(themeButton(page)).toHaveCount(1);
        await expect(themeButton(page)).toHaveAttribute('title', `Switch to ${system} theme`);
        expect(await seen(page), `/${route}`).toEqual([other]);
      }
    });

    test('a site without dark mode is always light', async ({ page, open }) => {
      test.skip(enabled, 'the owner turned dark mode on');
      await page.addInitScript(() => localStorage.setItem('Preferences', '{"DarkMode":true}'));
      await open('');
      await expect(themeButton(page)).toHaveCount(0);
      expect(await seen(page)).toEqual(['light']);
    });
  });
}
