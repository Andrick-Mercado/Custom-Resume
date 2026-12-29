# Custom Resume - .NET 10 Blazor WASM Portfolio Website

![Build Status](https://github.com/Andrick-Mercado/Custom-Resume/actions/workflows/deploy.yml/badge.svg)
[![GitHub issues](https://img.shields.io/github/issues/Andrick-Mercado/Custom-Resume)](https://github.com/Andrick-Mercado/Custom-Resume/issues)

This is a personal portfolio website built with .NET 10 Blazor WebAssembly. It serves as a customizable resume and portfolio to showcase your skills and projects.

## Demo

Check out the live demo: [Custom Resume Demo](https://andrick-mercado.github.io/Custom-Resume/)

## Features

- **Blazor WebAssembly:** Utilizes the power of .NET 10 Blazor WASM for a smooth and responsive single-page application.
- **Responsive Design with MudBlazor:** Implements a responsive design using [MudBlazor](https://mudblazor.com/), ensuring a seamless experience on various devices, from desktops to mobile phones.
- **Prerendering with react-snap:** Enhances performance by prerendering the application using [react-snap](https://github.com/stereobooster/react-snap).
- **Desktop Editor:** The Windows app shows the site next to forms for its text, pictures, menu pages, cards and theme. Every edit shows on the site at once, is saved on your computer and can be undone.
- **Publishing to GitHub:** The app creates a repository in your account, uploads the site and turns on GitHub Pages. It can open a published site again on any computer, and update its code to the newest version.
- **Dark Mode without a Flash:** Follows the operating system until the visitor picks a theme, and remembers that choice in the browser. The right theme is there from the first frame, before the app has loaded. Set `enableDarkMode` to `false` in `websiteData.json` for a site that is always light.

## Make your own site

You need Windows and a free [GitHub account](https://github.com/signup).

1. Download the zip from the [latest release](https://github.com/Andrick-Mercado/Custom-Resume/releases/latest), unzip it and run `CustomResume.Maui.exe`. The app is not signed, so Windows asks for confirmation the first time: choose **More info**, then **Run anyway**.
2. Edit the site in the panel on the right. The pages beside it show every change.
3. Open **Publish**, choose **Sign in with GitHub** and type the code from the app on the page that opens.
4. Pick a name for the repository and choose **Publish**. The app creates a public repository in your account from this template, uploads your content, waits until GitHub has built and tested the site, and turns on GitHub Pages. This takes some minutes.

A repository named `<your user name>.github.io` puts the site at `https://<your user name>.github.io/`. Any other name puts it at `https://<your user name>.github.io/<name>/`.

To change the site later, edit it in the app and publish again. The app remembers the repository. It changes only the site's content and its own pictures, so other changes that you make on GitHub stay.

To edit a site from another computer, or another one of your sites, sign in, choose its repository under **Publish to** and then **Open in the editor**. The app has one site open at a time. If the repository has content that the app does not know, for example from your other computer, it asks before it replaces anything.

A site keeps the code it was made with. To give it the newest features and fixes, choose its repository and then **Look for an update**. The update keeps your content and the files that only you changed, and lists the files that it would replace. GitHub tests the updated site first, and your site stays as it was if a test fails.

The app keeps the sign-in encrypted on your computer. **Sign out** forgets it there, and [your GitHub settings](https://github.com/settings/applications) take the app's access away.

### Without the app

1. Choose **Use this template** at the top of this repository and create a public repository.
2. Edit `src/CustomResume.Blazor/wwwroot/database/websiteData.json` there, and put your pictures in `src/CustomResume.Blazor/wwwroot/images`. Delete `.github/dependabot.yml`, unless you want pull requests for package updates.
3. When the **Deploy** workflow has finished, open **Settings**, then **Pages**, and choose the branch `deployment-branch` with the folder `/ (root)`.

## Build and release

| Workflow | Runs on | Does |
| --- | --- | --- |
| `ci.yml` | Pull requests | Builds the site, runs the unit tests, prerenders the pages and tests them and the editor in a browser |
| `maui.yml` | Pull requests | Builds the Windows app, starts it and checks that its first page, an added picture and an edit show, and that GitHub answers the sign-in |
| `deploy.yml` | Pushes to `main` | Runs `ci.yml` and publishes the tested site to GitHub Pages. Skips the first push of a new repository, which still has this template's content |
| `release.yml` | Tags such as `v1.2.3` | Builds the Windows app with that version and attaches it to a GitHub release |

The site is published under `/<repository>/`, or `/` for a `<user>.github.io` repository. If it has its own domain, set the repository variable `SITE_BASE_PATH` to `/`.

To run the tests on your machine:

```bash
dotnet workload install wasm-tools
dotnet test --project tests/CustomResume.Library.Tests
dotnet publish src/CustomResume.Blazor -c Release -o prerender/output
(cd prerender && npx react-snap@1.23.0 && node finish-site.mjs)
(cd tests/e2e && npm ci && npx playwright install chromium && npm test && npm run test:editor)
```

The editor also runs without Windows: `dotnet run --project tests/CustomResume.EditorHost` shows the desktop app's pages at http://127.0.0.1:8591, with a new draft on every visit. Publishing goes to a pretended GitHub there.
