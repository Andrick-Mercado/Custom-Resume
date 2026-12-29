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
- **Dark Mode without a Flash:** Follows the operating system until the visitor picks a theme, and remembers that choice in the browser. The right theme is there from the first frame, before the app has loaded. Set `enableDarkMode` to `false` in `websiteData.json` for a site that is always light.

## Build and release

| Workflow | Runs on | Does |
| --- | --- | --- |
| `ci.yml` | Pull requests | Builds the site, runs the unit tests, prerenders the pages and tests them and the editor in a browser |
| `maui.yml` | Pull requests | Builds the Windows app, starts it and checks that its first page, an added picture and an edit show |
| `deploy.yml` | Pushes to `main` | Runs `ci.yml` and publishes the tested site to GitHub Pages |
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

The editor also runs without Windows: `dotnet run --project tests/CustomResume.EditorHost` shows the desktop app's pages at http://127.0.0.1:8591, with a new draft on every visit.
