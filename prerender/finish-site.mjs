// Run after react-snap. Makes the prerendered pages work at the address they are published to.
// The base path is SITE_BASE_PATH if set, "/" for a <user>.github.io repository, and "/<repo>/" for any other.
import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.join(path.dirname(fileURLToPath(import.meta.url)), 'output/wwwroot');

function basePath() {
  const { SITE_BASE_PATH, GITHUB_REPOSITORY } = process.env;
  if (SITE_BASE_PATH) return `/${SITE_BASE_PATH}/`.replace(/\/+/g, '/');
  if (!GITHUB_REPOSITORY) return '/';
  const [owner, repo] = GITHUB_REPOSITORY.split('/');
  return repo.toLowerCase() === `${owner}.github.io`.toLowerCase() ? '/' : `/${repo}/`;
}

const base = basePath();
const files = (await fs.readdir(root, { recursive: true })).filter((file) => file.endsWith('.html'));

for (const file of files) {
  const target = path.join(root, file);
  const html = await fs.readFile(target, 'utf8');
  if (!/<base href="[^"]*"/.test(html)) throw new Error(`${file} has no <base> tag.`);
  await fs.writeFile(target, html
    .replace(/<base href="[^"]*"/, `<base href="${base}"`)
    // react-snap's window is narrow, which closes the menu. Most visitors have it open.
    .replaceAll('mud-drawer-close-responsive-md-left', 'mud-drawer-open-responsive-md-left')
    .replaceAll('mud-drawer--closed', 'mud-drawer--open'));
}
console.log(`Set the base path of ${files.length} pages to ${base}`);
