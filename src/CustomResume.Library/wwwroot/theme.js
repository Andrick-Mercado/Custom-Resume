// Runs in the head, before anything is painted, so that the first frame already has the right theme.
// The visitor's own choice wins, then the operating system. ProfileService asks the same functions, so the
// running app always agrees with what is decided here.
(function () {
    var root = document.documentElement;
    var preloadDarkClass = 'mud-preload-dark'; // ThemeManager.PreloadDarkClass

    // Storage can be blocked, or hold something unreadable.
    function read(key) {
        try {
            return JSON.parse(localStorage.getItem(key));
        } catch (e) {
            return null;
        }
    }

    function write(key, value) {
        try {
            localStorage.setItem(key, JSON.stringify(value));
        } catch (e) {
            // The choice lasts until the page is closed.
        }
    }

    window.siteTheme = {
        /** True or false once the visitor has used the theme button, null before that. */
        choice: function () {
            var preferences = read('Preferences');
            return preferences && typeof preferences.DarkMode === 'boolean' ? preferences.DarkMode : null;
        },
        choose: function (dark) {
            write('Preferences', { DarkMode: dark });
        },
        systemIsDark: function () {
            return window.matchMedia('(prefers-color-scheme: dark)').matches;
        },
        /** Remembers whether the site offers dark mode at all. Prerendered pages carry the answer in their HTML. */
        setEnabled: function (enabled) {
            root.dataset.darkMode = enabled;
            write('DarkModeEnabled', enabled);
        },
        /** Called once the app has rendered the theme itself. */
        release: function () {
            root.classList.remove(preloadDarkClass);
        }
    };

    var enabled = root.dataset.darkMode ? root.dataset.darkMode === 'true' : read('DarkModeEnabled') !== false;
    var choice = window.siteTheme.choice();
    if (enabled && (choice === null ? window.siteTheme.systemIsDark() : choice)) {
        root.classList.add(preloadDarkClass);
    }
})();
