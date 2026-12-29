// Starts the published desktop app and checks that its first page renders. The app shows its pages in WebView2,
// which can be asked what is on screen through the same protocol as Chrome.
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

const read = `(() => {
  const error = document.querySelector('#blazor-error-ui');
  return {
    text: document.querySelector('.mud-main-content')?.innerText.trim() ?? '',
    menu: document.querySelectorAll('.mud-drawer a').length,
    loading: document.body.innerText.includes('Loading'),
    failed: !!error && getComputedStyle(error).display !== 'none',
  };
})()`;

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
}
process.exit();
