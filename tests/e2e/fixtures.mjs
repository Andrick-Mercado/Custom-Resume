import { test as base, expect } from '@playwright/test';

export { expect };

export const test = base.extend({
  /** Requests that leave the site are answered with an empty stub, so nothing reaches the network. */
  stubbed: [async ({ context, baseURL }, use) => {
    const { host } = new URL(baseURL);
    await context.route((url) => url.host !== host, (route) => route.fulfill({ body: '' }));
    await use();
  }, { auto: true }],

  /** Console errors, uncaught exceptions and failed same-site requests seen so far. */
  problems: async ({ page, baseURL }, use) => {
    const problems = [];
    const { origin } = new URL(baseURL);
    page.on('console', (message) => message.type() === 'error' && problems.push(`console: ${message.text()}`));
    page.on('pageerror', (error) => problems.push(`pageerror: ${error}`));
    page.on('response', (response) => {
      if (response.url().startsWith(origin) && response.status() >= 400) problems.push(`${response.status()}: ${response.url()}`);
    });
    await use(problems);
  },

  /** Opens a page and waits until the live app has replaced the prerendered markup. */
  open: async ({ page }, use) => {
    await page.addInitScript(() => {
      document.addEventListener('DOMContentLoaded', () => {
        window.__prerendered = document.querySelector('#app > *');
      });
    });
    await use(async (route) => {
      const response = await page.goto(route);
      await page.waitForFunction(() => {
        const app = document.querySelector('#app');
        return window.__prerendered !== undefined && !window.__prerendered?.isConnected
          && app.querySelector('.mud-layout') && !app.innerText.includes('Loading');
      }, undefined, { timeout: 30_000 });
      return response;
    });
  },
});
