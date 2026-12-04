// Dynamic UI: applies a person's saved appearance to the page. Light/dark, accent and contrast stay with theme.js;
// this file owns design style, spacing, text size, reading direction, motion and layout.
// The browser copy is only a cache so the page paints right on the first frame; the account copy is the truth.
window.btuiDynamic = {
    storageKey: 'btui-dynamic-ui',

    // Same shape as AppearanceChoice; only these keys are ever written, and only known values are applied.
    allowed: {
        look: ['twui', 'fluent', 'material', 'glass'],
        density: ['compact', 'comfortable', 'spacious'],
        direction: ['ltr', 'rtl'],
        motion: ['system', 'reduced', 'full'],
        layout: ['sidebar', 'top', 'dock'],
        textScale: ['0.85', '0.9', '1', '1.1', '1.2', '1.35']
    },

    pick: function (value, list, fallback) {
        return list.indexOf(String(value)) >= 0 ? String(value) : fallback;
    },

    apply: function (c) {
        if (!c) return;
        const root = document.documentElement;
        const a = this.allowed;
        root.setAttribute('data-look', this.pick(c.look, a.look, 'twui'));
        root.setAttribute('data-density', this.pick(c.density, a.density, 'comfortable'));
        root.setAttribute('data-layout', this.pick(c.layout, a.layout, 'sidebar'));
        root.setAttribute('data-motion', this.pick(c.motion, a.motion, 'system'));
        root.setAttribute('dir', this.pick(c.direction, a.direction, 'ltr'));
        root.style.setProperty('--btui-text-scale', this.pick(c.textScale, a.textScale, '1'));
    },

    // Cache the whole effective choice for the next first paint.
    cache: function (c) {
        try { localStorage.setItem(this.storageKey, JSON.stringify(c)); } catch (e) { /* storage blocked: the account copy still applies */ }
    },

    readCache: function () {
        try { return JSON.parse(localStorage.getItem(this.storageKey) || 'null'); } catch (e) { return null; }
    },

    init: function () {
        const c = this.readCache();
        if (c) this.apply(c);
        return c;
    },

    // Unit-testable: the effective values currently on the page.
    current: function () {
        const root = document.documentElement;
        return {
            look: root.getAttribute('data-look'),
            density: root.getAttribute('data-density'),
            layout: root.getAttribute('data-layout'),
            motion: root.getAttribute('data-motion'),
            direction: root.getAttribute('dir'),
            textScale: root.style.getPropertyValue('--btui-text-scale')
        };
    }
};
