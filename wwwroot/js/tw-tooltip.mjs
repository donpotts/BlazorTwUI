const focusable = 'a[href],button,input,select,textarea,[tabindex],[contenteditable="true"]';

export function attach(root, id) {
    const bubble = document.getElementById(id);
    if (!bubble) throw new Error('Tooltip content was not found.');
    let timer;
    let hover = false, focus = false, touch = false, dismissed = false, touchFocus = false;
    const associated = new Set();
    const update = () => { bubble.style.opacity = !dismissed && (hover || focus || touch) ? '1' : '0'; };
    const associate = () => {
        for (const element of root.querySelectorAll(focusable)) {
            if (element.closest('[data-tw-tooltip]') !== root) continue;
            const ids = (element.getAttribute('aria-describedby') || '').split(/\s+/).filter(Boolean);
            if (!ids.includes(id)) element.setAttribute('aria-describedby', [...ids, id].join(' '));
            associated.add(element);
        }
    };
    const observer = new MutationObserver(associate);
    associate();
    observer.observe(root, { subtree: true, childList: true, attributes: true, attributeFilter: ['aria-describedby', 'tabindex', 'href', 'contenteditable'] });
    const enter = event => {
        if (event.pointerType === 'touch') return;
        hover = true; dismissed = false; update();
    };
    const leave = event => { if (event.pointerType !== 'touch') { hover = false; update(); } };
    const focusIn = () => { focus = !touchFocus; if (focus) dismissed = false; update(); };
    const focusOut = event => {
        if (!root.contains(event.relatedTarget)) { focus = false; touchFocus = false; update(); }
    };
    const down = event => {
        if (event.pointerType !== 'touch') return;
        touchFocus = true; touch = true; focus = false; hover = false; dismissed = false;
        clearTimeout(timer);
        update();
        timer = setTimeout(() => { touch = false; touchFocus = false; update(); }, 2500);
    };
    const key = event => {
        if (event.key === 'Escape') { dismissed = true; touch = false; clearTimeout(timer); update(); }
    };
    root.addEventListener('pointerenter', enter);
    root.addEventListener('pointerleave', leave);
    root.addEventListener('pointerdown', down);
    root.addEventListener('focusin', focusIn);
    root.addEventListener('focusout', focusOut);
    root.addEventListener('keydown', key);
    update();
    return {
        dispose() {
            clearTimeout(timer);
            observer.disconnect();
            root.removeEventListener('pointerenter', enter);
            root.removeEventListener('pointerleave', leave);
            root.removeEventListener('pointerdown', down);
            root.removeEventListener('focusin', focusIn);
            root.removeEventListener('focusout', focusOut);
            root.removeEventListener('keydown', key);
            for (const element of associated) {
                const ids = (element.getAttribute('aria-describedby') || '').split(/\s+/).filter(value => value && value !== id);
                if (ids.length) element.setAttribute('aria-describedby', ids.join(' '));
                else element.removeAttribute('aria-describedby');
            }
        }
    };
}
