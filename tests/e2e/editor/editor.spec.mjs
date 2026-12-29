// Every test opens the app with a draft of its own, which holds the site that a new user starts from.
import { test, expect } from '../fixtures.mjs';

const png = (blue) => Buffer.concat([
  Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64'),
  Buffer.from([blue]), // Bytes after the end are ignored, and make it another picture.
]);

let editor, site, menu, bar;

test.beforeEach(async ({ page, problems }) => {
  await page.goto('');
  editor = page.locator('.site-editor');
  site = page.locator('.mud-main-content');
  menu = page.locator('.mud-navmenu');
  bar = page.locator('.mud-appbar');
  await expect(editor).toBeVisible();
  expect(problems).toEqual([]);
});

test.afterEach(({ problems }) => expect(problems).toEqual([]));

const field = (name) => editor.getByLabel(name, { exact: true });
const button = (name) => editor.getByRole('button', { name, exact: true });
const tab = (name) => editor.getByRole('tab', { name });

async function fill(name, text) {
  await field(name).fill(text);
  await field(name).blur();
}

async function choose(page, name, option) {
  await field(name).click();
  await page.locator('.mud-popover-open').getByText(option, { exact: true }).click();
  await expect(page.locator('.mud-popover-open')).toHaveCount(0);
}

test('the main page shows edits at once, and undo and redo them', async () => {
  await expect(button('Undo')).toBeDisabled();
  await fill('Title', 'Hello there');
  await expect(site.getByText('Hello there')).toBeVisible();

  await button('Undo').click();
  await expect(site.getByText('About Me')).toBeVisible();
  await expect(field('Title')).toHaveValue('About Me');
  await expect(button('Undo')).toBeDisabled();

  await button('Redo').click();
  await expect(field('Title')).toHaveValue('Hello there');
  await expect(site.getByText('Hello there')).toBeVisible();
});

test('paragraphs can be added, moved and deleted', async () => {
  await button('Add paragraph').click();
  await fill('Text of paragraph 5', 'The last words');
  await expect(site.getByText('The last words')).toBeVisible();

  await button('Move paragraph 5 up').click();
  await expect(field('Text of paragraph 4')).toHaveValue('The last words');
  await expect(site.locator('p.mb-4').nth(3)).toHaveText('The last words');

  await button('Delete paragraph 4').click();
  await expect(site.getByText('The last words')).toHaveCount(0);
  await expect(field('Text of paragraph 5')).toHaveCount(0);
});

test('an edit is kept when the next click leaves the field', async () => {
  await field('Text of paragraph 1').fill('Typed and not left yet');
  await button('Move paragraph 1 down').click();
  await expect(field('Text of paragraph 2')).toHaveValue('Typed and not left yet');
});

test('a picture can be chosen, replaced, removed and chosen again', async ({ page }) => {
  const shown = () => site.locator('img').evaluate((image) => image.complete && image.naturalWidth === 1 && image.getAttribute('src'));
  const upload = async (buffer) => {
    const chooser = page.waitForEvent('filechooser');
    await button('Choose picture').click();
    await (await chooser).setFiles({ name: 'me.png', mimeType: 'image/png', buffer });
  };

  await upload(png(1));
  await expect.poll(shown).toMatch(/^images\/me-/);
  const first = await shown();

  await upload(png(2));
  await expect.poll(async () => ![first, false].includes(await shown())).toBe(true);

  await button('Remove the picture').click();
  await expect(site.locator('img')).toHaveCount(0);
  await upload(png(2));
  await expect.poll(shown).toMatch(/^images\/me-/);

  await upload(Buffer.from('not a picture'));
  await expect(page.getByText('not a PNG or JPG')).toBeVisible();
});

test('a new page gets an address from its first title, and cards', async ({ page }) => {
  await tab('Pages').click();
  await button('Add page').click();
  await expect(page).toHaveURL(/card\/new-page$/);

  await fill('Page title', 'My Talks');
  await expect(page).toHaveURL(/card\/my-talks$/);
  await expect(menu.getByText('My Talks')).toBeVisible();
  await fill('Page title', 'Talks');
  await expect(menu.getByText('Talks', { exact: true })).toBeVisible();
  await expect(page).toHaveURL(/card\/my-talks$/);

  await button('Add card').click();
  await fill('Card title', 'First talk');
  await fill('Learn more link', 'https://example.com/talk');
  await expect(site.getByText('First talk')).toBeVisible();
  await expect(site.getByRole('link', { name: 'Learn More' })).toHaveAttribute('href', 'https://example.com/talk');
  await fill('Learn more link', '');
  await expect(site.getByRole('link', { name: 'Learn More' })).toHaveCount(0);
});

test('undoing a new address keeps the page in the preview', async ({ page }) => {
  await menu.getByText('Skills').click();
  await fill('Address', 'what-i-know');
  await expect(page).toHaveURL(/card\/what-i-know$/);
  await button('Undo').click();
  await expect(page).toHaveURL(/card\/skills$/);
  await expect(site.getByText('Python')).toBeVisible();
  await expect(field('Address')).toHaveValue('skills');
});

test('pages can be moved and deleted', async ({ page }) => {
  await menu.getByText('Skills').click();
  await button('All pages').click();
  await button('Move Skills up').click();
  await expect(menu.locator('a')).toHaveText(['About', 'Experience', 'Skills', 'Activities', 'Resume']);

  await button('Delete Skills').click();
  await expect(menu.locator('a')).toHaveText(['About', 'Experience', 'Activities', 'Resume']);
  await expect(page, 'the deleted page is not left in the preview').toHaveURL(/8591\/$|:\d+\/$/);

  await button('Undo').click();
  await expect(menu.locator('a')).toHaveText(['About', 'Experience', 'Skills', 'Activities', 'Resume']);
});

test('a page can become a link and a page again', async ({ page }) => {
  await menu.getByText('Experience').click();
  await choose(page, 'Kind of page', 'External link');
  await expect(editor.getByRole('status')).toContainText('needs a link');
  await fill('Link', 'https://example.com');
  await expect(editor.getByRole('status')).toContainText('saved on this computer');
  await expect(menu.getByRole('link', { name: 'Experience' })).toHaveAttribute('href', 'https://example.com');

  await choose(page, 'Kind of page', 'Project');
  await expect(field('Address')).toHaveValue('experience');
  await expect(menu.getByRole('link', { name: 'Experience' })).toHaveAttribute('href', 'card/experience');
});

test('skills have groups and icons, and cards keep open when they move', async ({ page }) => {
  await menu.getByText('Skills').click();
  await button('Python').click();
  await fill('Group', 'Snakes');
  await expect(site.getByText('Snakes')).toBeVisible();
  await choose(page, 'Card icon', 'Construction');
  await expect(field('Card icon')).toHaveValue('Construction');

  await button('Move Python down').click();
  await expect(site.locator('.mud-card h5').first()).toHaveText('C#');
  await expect(button('Move C# up'), 'the list has moved too').toBeDisabled();
  await expect(field('Card title')).toHaveValue('Python');
  await button('Delete C#').click();
  await expect(field('Card title')).toHaveValue('Python');
  await expect(site.getByText('C#', { exact: true })).toHaveCount(0);
});

test('the editor follows the page that is opened in the preview', async () => {
  await tab('Theme').click();
  await menu.getByText('Activities').click();
  await expect(field('Page title')).toHaveValue('Activities');
  await menu.getByText('About').click();
  await expect(field('Menu heading')).toBeVisible();
});

test('the profile fills the bar at the top', async () => {
  await tab('Profile').click();
  await fill('Full name', 'Ada Lovelace');
  await expect(bar).toContainText('Ada Lovelace');

  await fill('LinkedIn user name', 'https://www.linkedin.com/in/ada/');
  await expect(field('LinkedIn user name')).toHaveValue('ada');
  await expect(bar.locator('a[href="https://www.linkedin.com/in/ada/"]')).toBeVisible();
  await fill('Twitter user name', '');
  await expect(bar.locator('a[href*="twitter"]')).toHaveCount(0);

  await fill('Full name', '');
  await expect(editor.getByRole('status')).toContainText('Enter your full name.');
});

test.describe('on a dark computer', () => {
  test.use({ colorScheme: 'dark' });

  test('the theme changes at once', async ({ page }) => {
    const background = () => page.evaluate(() => getComputedStyle(document.body).backgroundColor);
    const themeButton = bar.getByRole('button', { name: 'Dark theme' });
    const dark = await background();

    await tab('Theme').click();
    await editor.getByRole('switch').click();
    await expect(themeButton).toHaveCount(0);
    await expect.poll(background).toBe('rgb(245, 255, 245)');
    await editor.getByRole('switch').click();
    await expect(themeButton).toBeVisible();
    await expect.poll(background).toBe(dark);

    await choose(page, 'Colors', 'Blue');
    await expect.poll(background).toBe('rgb(0, 21, 36)');
  });
});

test('the editor can be closed and opened', async () => {
  await button('Close the editor').click();
  await expect(editor).not.toBeInViewport();
  await bar.getByRole('button', { name: 'Edit the site' }).click();
  await expect(editor).toBeInViewport();
});

async function signIn(page) {
  await tab('Publish').click();
  await button('Sign in with GitHub').click();
  await expect(editor.getByTestId('code')).toHaveText(/^[0-9A-F]{4}-[0-9A-F]{4}$/);
  const opened = page.waitForEvent('popup');
  await editor.getByRole('link', { name: 'Open GitHub' }).click();
  await (await opened).close();
  await expect(editor.getByText('Signed in to GitHub as me')).toBeVisible();
}

test('a new site is published, and then updated', async ({ page }) => {
  await signIn(page);
  await expect(field('Name of the new repository'), 'me.github.io is taken').toHaveValue('my-site');
  await expect(editor.getByText('https://me.github.io/my-site/')).toBeVisible();
  await button('Publish').click();
  await expect(editor.getByRole('list', { name: 'Progress' }).getByRole('listitem')).toHaveCount(4);

  // Publishing goes on behind the other forms.
  await expect(button('Stop waiting')).toBeVisible();
  await tab('Main').click();
  await fill('Title', 'Hello there');
  await tab('Publish').click();
  await expect(editor.getByText('Your site is published at')).toBeVisible();
  await expect(editor.getByRole('link', { name: 'https://me.github.io/my-site/' })).toBeVisible();

  await expect(field('Publish to')).toHaveValue('my-site');
  await expect(editor.getByText('Publishing replaces the content')).toBeVisible();
  await button('Publish').click();
  await expect(button('Stop waiting')).toBeVisible();
  await expect(editor.getByRole('list', { name: 'Progress' }).getByRole('listitem')).toHaveCount(3);
  await expect(editor.getByText('Your site is published at')).toBeVisible();
});

test('a site from another computer is opened, and not overwritten', async ({ page }) => {
  await signIn(page);
  await choose(page, 'Publish to', 'me.github.io');
  await button('Publish').click();
  await expect(editor.getByRole('alert')).toContainText('Publishing would replace it');

  await button('Edit that site').click();
  await expect(editor.getByText('You are now editing me/me.github.io')).toBeVisible();
  await expect(site.getByText('Made on my laptop')).toBeVisible();
  await expect(button('Undo')).toBeDisabled();

  await tab('Main').click();
  await fill('Title', 'Changed here');
  await tab('Publish').click();
  await button('Open in the editor').click();
  await expect(editor.getByRole('alert')).toContainText('not published');
  await button('Keep them').click();
  await expect(editor.getByRole('alert')).toHaveCount(0);
  await expect(site.getByText('Changed here')).toBeVisible();

  await button('Open in the editor').click();
  await button('Delete them and open').click();
  await expect(site.getByText('Made on my laptop')).toBeVisible();
});

test('the code of a published site is updated', async ({ page }) => {
  await signIn(page);
  await expect(button('Look for an update')).toHaveCount(0);
  await choose(page, 'Publish to', 'me.github.io');
  await button('Look for an update').click();
  await expect(editor.getByText('There is an update for this site.')).toBeVisible();
  await expect(editor.getByRole('listitem')).toHaveText(['src/CustomResume.Blazor/App.razor']);

  await button('Update the site').click();
  await expect(editor.getByRole('list', { name: 'Progress' })).toContainText("Update the site's code");
  await expect(editor.getByText('Your site is published at')).toBeVisible();
  await button('Look for an update').click();
  await expect(editor.getByText('This site is up to date.')).toBeVisible();
});

test('a site that cannot be published says why', async ({ page }) => {
  await signIn(page);
  await fill('Name of the new repository', 'taken');
  await button('Publish').click();
  await expect(editor.getByRole('alert')).toContainText('Name already exists on this account');

  await choose(page, 'Publish to', 'taken');
  await expect(editor.getByRole('alert')).toHaveCount(0);

  await tab('Main').click();
  await fill('Title', '');
  await tab('Publish').click();
  await expect(button('Publish')).toBeDisabled();
  await expect(editor.getByRole('status')).toContainText('Enter a title');

  await button('Sign out').click();
  await expect(button('Sign in with GitHub')).toBeVisible();
});

test('a sign-in can be cancelled, and its code copied', async ({ page, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await tab('Publish').click();
  await button('Sign in with GitHub').click();
  await button('Copy the code').click();
  await expect(page.getByText('Copied')).toBeVisible();
  expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(await editor.getByTestId('code').textContent());
  await button('Cancel').click();
  await expect(button('Sign in with GitHub')).toBeVisible();
});
