(() => {
    const key = "energytwin-theme";
    const accentKey = "energytwin-accent";
    const primaryKey = "energytwin-primary";
    const modes = ["system", "light", "dark"];
    const legacy = { forest: ["light", "#25744f"], amber: ["light", "#a35a19"], midnight: ["dark", "#7753aa"] };
    let current = "system";
    let accent = "#086075";
    let primary = "#5c728b";

    function apply(mode) {
        current = modes.includes(mode) ? mode : "system";
        document.documentElement.dataset.theme = current;
    }

    function applyAccent(color) {
        accent = /^#[0-9a-f]{6}$/i.test(color ?? "") ? color.toLowerCase() : "#086075";
        document.documentElement.style.setProperty("--accent-choice", accent);
    }

    function applyPrimary(color) {
        primary = /^#[0-9a-f]{6}$/i.test(color ?? "") ? color.toLowerCase() : "#5c728b";
        document.documentElement.style.setProperty("--primary-choice", primary);
    }

    function persist(key, value) {
        try { localStorage.setItem(key, value); } catch { /* Auswahl gilt weiterhin in diesem Tab. */ }
    }

    try {
        const saved = localStorage.getItem(key);
        const previous = Object.hasOwn(legacy, saved) ? legacy[saved] : null;
        apply(previous?.[0] ?? saved);
        applyAccent(localStorage.getItem(accentKey) ?? previous?.[1]);
        applyPrimary(localStorage.getItem(primaryKey));
        if (previous) { persist(key, current); persist(accentKey, accent); }
    } catch {
        apply("system");
        applyAccent(null);
        applyPrimary(null);
    }

    window.energyTwinTheme = {
        get: () => current,
        getAccent: () => accent,
        getPrimary: () => primary,
        set(mode) {
            apply(mode);
            persist(key, current);
        },
        setAccent(color) {
            applyAccent(color);
            persist(accentKey, accent);
        },
        setPrimary(color) {
            applyPrimary(color);
            persist(primaryKey, primary);
        }
    };
})();
