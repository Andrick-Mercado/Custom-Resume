// Static server that behaves like GitHub Pages: the site lives under its base path, a directory without a
// trailing slash redirects, and an unknown address gets 404.html with a real 404 status.
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { BASE, PORT, SITE_ROOT } from './site.mjs';

const types = {
  html: 'text/html; charset=utf-8', js: 'text/javascript', css: 'text/css', json: 'application/json',
  wasm: 'application/wasm', svg: 'image/svg+xml', webp: 'image/webp', png: 'image/png', jpg: 'image/jpeg',
  ico: 'image/x-icon', woff: 'font/woff', woff2: 'font/woff2',
};
const stat = (file) => fs.statSync(file, { throwIfNoEntry: false });

http.createServer((request, response) => {
  const { pathname } = new URL(request.url, 'http://localhost');
  let file = path.join(SITE_ROOT, '404.html');
  let status = 404;

  if (pathname.startsWith(BASE)) {
    let wanted = path.join(SITE_ROOT, decodeURIComponent(pathname.slice(BASE.length)));
    if (stat(wanted)?.isDirectory()) {
      if (!pathname.endsWith('/')) {
        response.writeHead(301, { location: `${pathname}/` }).end();
        return;
      }
      wanted = path.join(wanted, 'index.html');
    }
    if (wanted.startsWith(SITE_ROOT) && stat(wanted)?.isFile()) {
      file = wanted;
      status = 200;
    }
  }

  response.writeHead(status, { 'content-type': types[path.extname(file).slice(1)] ?? 'application/octet-stream' });
  fs.createReadStream(file).pipe(response);
}).listen(PORT, '127.0.0.1', () => console.log(`http://127.0.0.1:${PORT}${BASE}`));
