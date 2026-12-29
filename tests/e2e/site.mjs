// Everything the suite knows about the site is read from the published files, so it keeps passing when the
// owner of the site changes the content.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));

export const SITE_ROOT = path.resolve(here, process.env.SITE_ROOT || '../../prerender/output/wwwroot');
export const PORT = Number(process.env.E2E_PORT || 8590);

const index = path.join(SITE_ROOT, 'index.html');
if (!fs.existsSync(index)) {
  throw new Error(`No index.html in ${SITE_ROOT}. Publish and prerender the site first, or set SITE_ROOT.`);
}

/** The path the site is published to, such as "/Custom-Resume/". */
export const BASE = /<base href="([^"]+)"/.exec(fs.readFileSync(index, 'utf8'))[1];

export const database = JSON.parse(fs.readFileSync(path.join(SITE_ROOT, 'database/websiteData.json'), 'utf8').replace(/^\uFEFF/, ''));
export const fullName = database.personalInformation.person.fullName;
export const mainPage = database.websiteData.mainPage;
export const cardPages = database.websiteData.otherPages.filter((page) => page.pageFormat !== 'ExternalLink');

/** Every page of the site: its address relative to the base path, and a text that shows it has rendered. */
export const routes = [
  { route: '', text: mainPage.title },
  ...cardPages.map((page) => ({ route: `card/${page.endpoint}`, text: page.cards[0]?.title ?? '' })),
];
