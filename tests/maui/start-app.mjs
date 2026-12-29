// Starts the published desktop app and checks that its first page renders. The app shows its pages in WebView2,
// which can be asked what is on screen through the same protocol as Chrome.
// It also adds a picture to the app's data folder, as the editor does, and checks that the web view can show it,
// and makes one edit in the editor and undoes it. Then it asks the real GitHub for a sign-in code, and cancels.
// Usage: node start-app.mjs <exe> <screenshot.png>
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';

const [exe, screenshot] = process.argv.slice(2).map((file) => path.resolve(file));
const port = 9222;
const deadline = Date.now() + 90_000;

const app = spawn(exe, {
  env: { ...process.env, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: `--remote-debugging-port=${port}` },
  stdio: 'inherit',
});
let exited;
app.on('error', (error) => { exited = error.message; });
app.on('exit', (code) => { exited = `exit code ${code}`; });

/** Repeats a step until it gives a result. */
async function until(what, step) {
  let last;
  while (Date.now() < deadline) {
    if (exited) throw new Error(`The app stopped: ${exited}`);
    try {
      const result = await step();
      if (result) return result;
    } catch (error) {
      last = error;
    }
    await sleep(500);
  }
  throw new Error(`Timed out waiting for ${what}. ${last ?? ''}`);
}

async function connect(url) {
  const socket = new WebSocket(url);
  await new Promise((resolve, reject) => { socket.onopen = resolve; socket.onerror = () => reject(new Error('No connection')); });
  const waiting = new Map();
  let id = 0;
  socket.onmessage = ({ data }) => {
    const message = JSON.parse(data);
    waiting.get(message.id)?.(message.result);
    waiting.delete(message.id);
  };
  return (method, params = {}) => new Promise((resolve) => {
    waiting.set(++id, resolve);
    socket.send(JSON.stringify({ id, method, params }));
  });
}

/** Finds the draft that the app saved when it started: <local app data>/<publisher>/<ApplicationId>/Data. */
async function findDraftFolder() {
  const root = process.env.LOCALAPPDATA;
  const folders = (await fs.readdir(root)).map((publisher) => path.join(root, publisher, 'com.companyname.customresume.maui', 'Data'));
  for (const folder of folders) {
    if (await fs.access(path.join(folder, 'websiteData.json')).then(() => true, () => false)) return folder;
  }
  throw new Error(`The app saved no draft below ${root}`);
}

let added;
const picture = 'images/ci-check-00000000.png';
const onePixel = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==';
const showPictures = `Promise.all(['${picture}', ...[...document.images].map((image) => image.getAttribute('src'))].map((src) =>
  new Promise((resolve) => {
    const image = new Image();
    image.onload = () => resolve({ src, shown: true });
    image.onerror = () => resolve({ src, shown: false });
    image.src = src;
  })))`;

const read = `(() => {
  const error = document.querySelector('#blazor-error-ui');
  return {
    text: document.querySelector('.mud-main-content')?.innerText.trim() ?? '',
    menu: document.querySelectorAll('.mud-drawer a').length,
    loading: document.body.innerText.includes('Loading'),
    failed: !!error && getComputedStyle(error).display !== 'none',
  };
})()`;

function watchTheme() {
  window.__seen = [];
  const sample = () => {
    if (document.body) {
      const [r, g, b, alpha] = getComputedStyle(document.body).backgroundColor.match(/[\d.]+/g).map(Number);
      const dark = alpha === 0 ? getComputedStyle(document.documentElement).colorScheme === 'dark' : (r + g + b) / 3 < 128;
      const theme = dark ? 'dark' : 'light';
      if (window.__seen.at(-1) !== theme) window.__seen.push(theme);
    }
    requestAnimationFrame(sample);
  };
  requestAnimationFrame(sample);
}

try {
  const target = await until('the web view', async () =>
    (await (await fetch(`http://127.0.0.1:${port}/json`)).json()).find((one) => one.type === 'page'));
  const send = await connect(target.webSocketDebuggerUrl);

  try {
    const page = await until('the first page', async () => {
      const { result } = await send('Runtime.evaluate', { expression: read, returnByValue: true });
      if (result.value.failed) throw new Error(`The app reports an error: ${JSON.stringify(result.value)}`);
      return result.value.text && result.value.menu > 1 && !result.value.loading && result.value;
    });
    console.log(`The app shows ${page.menu} menu entries and this page:\n${page.text.slice(0, 200)}`);

    added = path.join(await findDraftFolder(), picture);
    await fs.mkdir(path.dirname(added), { recursive: true });
    await fs.writeFile(added, Buffer.from(onePixel, 'base64'));
    const { result } = await send('Runtime.evaluate', { expression: showPictures, returnByValue: true, awaitPromise: true });
    console.log(`Pictures: ${JSON.stringify(result.value)}`);
    if (!result.value.every((one) => one.shown)) throw new Error('A picture does not show in the app.');

    const evaluate = async (expression) => (await send('Runtime.evaluate', { expression, returnByValue: true })).result.value;

    // The first field is the heading of the menu. Leaving a field saves it.
    const heading = await evaluate(`document.querySelector('.mud-drawer-header').innerText.trim()`);
    const headingIs = (text) => evaluate(`document.querySelector('.mud-drawer-header').innerText.trim() === ${JSON.stringify(text)}`);
    await evaluate(`(() => {
      const field = document.querySelector('.site-editor input[type=text]');
      field.value = 'Edited by CI';
      field.dispatchEvent(new Event('input', { bubbles: true }));
      field.dispatchEvent(new Event('change', { bubbles: true }));
      field.dispatchEvent(new FocusEvent('blur'));
    })()`);
    await until('the edit in the preview', () => headingIs('Edited by CI'));
    await until('the undo button', () => evaluate(`!document.querySelector('.site-editor [aria-label="Undo"]').disabled`));
    await evaluate(`document.querySelector('.site-editor [aria-label="Undo"]').click()`);
    await until('the undone edit in the preview', () => headingIs(heading));
    console.log('An edit showed in the preview and was undone.');

    // Nobody approves the code, so this ends without an account. It shows that the app's client ID and the device
    // sign-in work, which cannot be tested without GitHub. The code itself stays out of the log.
    const click = (selector, text) => until(`"${text}"`, () => evaluate(`(() => {
      const found = [...document.querySelectorAll('.site-editor ${selector}')].find((one) => one.innerText.trim().toLowerCase() === ${JSON.stringify(text.toLowerCase())});
      found?.click();
      return !!found;
    })()`));
    await click('[role=tab]', 'Publish');
    await click('button', 'Sign in with GitHub');
    const signIn = await until('an answer to the sign-in', () => evaluate(`(() => {
      const error = document.querySelector('.publish-form [role=alert]')?.innerText;
      const code = document.querySelector('.publish-form [data-testid=code]')?.innerText;
      const link = document.querySelector('.publish-form a')?.href;
      return error ? { error } : code && { hasCode: /^[A-Z0-9]{4}-[A-Z0-9]{4}$/.test(code), link };
    })()`));
    console.log(`Sign-in: ${JSON.stringify(signIn)}`);
    if (!signIn.hasCode || signIn.link !== 'https://github.com/login/device') throw new Error('GitHub gave no sign-in code.');
    await click('button', 'Cancel');
    await until('the end of the sign-in', () => evaluate(`!document.querySelector('.publish-form [data-testid=code]')`));

    // The page looks at its own colours on every frame, from before anything is painted.
    await send('Page.enable');
    await send('Page.addScriptToEvaluateOnNewDocument', { source: `(${watchTheme})()` });
    const button = `document.querySelector('[aria-label="Dark theme"]')`;
    for (const theme of ['first', 'dark', 'light', 'dark']) {
      if (theme !== 'first') {
        await evaluate(`${button}.title.includes('${theme}') && ${button}.click()`);
        await until(`the ${theme} theme`, () => evaluate(`!${button}.title.includes('${theme}')`));
      }
      await evaluate('window.__old = true');
      await send('Page.reload');
      await until('the page after a reload', () => evaluate(`!window.__old && !!${button}`));
      await sleep(500);
      const seen = await evaluate('window.__seen');
      console.log(`Themes on screen after choosing ${theme}: ${seen}`);
      if (seen.length !== 1 || theme !== 'first' && seen[0] !== theme) throw new Error(`The theme flashed: ${seen}`);
    }
  } finally {
    const { data } = await send('Page.captureScreenshot');
    await fs.writeFile(screenshot, Buffer.from(data, 'base64'));
  }
} catch (error) {
  console.error(error.message);
  const processes = "Get-CimInstance Win32_Process -Filter \"Name = 'msedgewebview2.exe'\" | Select-Object -First 3 -ExpandProperty CommandLine";
  console.error(`Web view processes:\n${spawnSync('pwsh', ['-NoProfile', '-Command', processes], { encoding: 'utf8' }).stdout}`);
  process.exitCode = 1;
} finally {
  app.kill();
  // The app keeps the picture open until it has closed, and leaving it behind is not a failure of the app.
  if (added) await fs.rm(added, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 }).catch((error) => console.warn(error.message));
}
process.exit();
