export function attach(tabList) {
    const handleKey = event => {
        if (event.target?.getAttribute('role') === 'tab' &&
            ['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) event.preventDefault();
    };
    tabList.addEventListener('keydown', handleKey);
    tabList.dataset.twTabsReady = 'true';
    return { dispose() {
        tabList.removeEventListener('keydown', handleKey);
        delete tabList.dataset.twTabsReady;
    } };
}
