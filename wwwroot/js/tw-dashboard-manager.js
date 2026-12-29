// Tailwind Blazor Dashboard Manager (Mobile-First, Draggable & Resizable Grid Coordinator)
let gridInstances = new Map();

export function init(containerSelector, dotNetHelper, layoutData, isLocked, cellHeight = 75) {
    const container = document.querySelector(containerSelector);
    if (!container) {
        console.warn('TwDashboard: Container not found', containerSelector);
        return;
    }

    const gridEl = container.querySelector('.grid-stack');
    if (!gridEl) {
        console.warn('TwDashboard: .grid-stack element not found in', containerSelector);
        return;
    }

    // Check if GridStack library is loaded
    if (typeof GridStack === 'undefined') {
        console.error('TwDashboard: GridStack is not defined. Ensure gridstack-all.js is loaded.');
        return;
    }

    // Patch GridStack's fixed container lookup to prevent scrolled drag-helper offset bug
    if (GridStack.Utils && !GridStack.Utils._fixedContainerPatched) {
        GridStack.Utils._fixedContainerPatched = true;
        GridStack.Utils.getContainerForPositionFixedElement = function (el) {
            let curr = el;
            while (curr && curr !== document.documentElement && curr.parentElement) {
                const s = window.getComputedStyle(curr);
                if (s.transform !== 'none' || s.perspective !== 'none' || s.filter !== 'none' || s.backdropFilter !== 'none') {
                    return curr;
                }
                curr = curr.parentElement;
            }
            return {
                getBoundingClientRect: () => ({
                    left: 0,
                    top: 0,
                    right: window.innerWidth,
                    bottom: window.innerHeight,
                    width: window.innerWidth,
                    height: window.innerHeight,
                    x: 0,
                    y: 0
                })
            };
        };
    }

    // Destroy existing instance if any (re-init after a re-render must not leak the old grid or its listener)
    teardown(containerSelector);

    // Check screen width for mobile-first defaults
    const isMobile = window.innerWidth < 768;

    const options = {
        float: true,
        cellHeight: isMobile ? Math.max(cellHeight, 95) : cellHeight,
        handle: '.move-handle',
        disableOneColumnMode: false,
        margin: 12,
        animate: true,
        staticGrid: isLocked,
        draggable: {
            handle: '.move-handle',
            scroll: false,
            appendTo: 'body'
        },
        resizable: {
            handles: 'e, se, s, sw, w'
        }
    };

    const grid = GridStack.init(options, gridEl);

    // Mobile resize listener to adapt cell height if orientation changes. Kept on the instance so destroy()
    // can remove it; a stale listener firing on a destroyed grid throws inside GridStack.
    const onResize = () => {
        if (grid && !grid.destroyed) {
            grid.cellHeight(window.innerWidth < 768 ? Math.max(cellHeight, 95) : cellHeight);
        }
    };
    window.addEventListener('resize', onResize);
    const placeholders = container.querySelector('.tw-card-content-placeholders');
    const observer = new MutationObserver(() => {
        populateGridContent(gridEl);
        configureDragHandles(gridEl);
    });
    if (placeholders) observer.observe(placeholders, { childList: true, subtree: true });
    gridInstances.set(containerSelector, { grid, dotNetHelper, onResize, observer });

    // Load initial layout
    if (layoutData && layoutData.length > 0) {
        grid.load(layoutData);
    }

    // Populate content placeholders into GridStack elements
    setupDashboardKeyboard(container, grid);
    const frame = requestAnimationFrame(() => {
        populateGridContent(gridEl);
        configureDragHandles(gridEl);
    });
    gridInstances.get(containerSelector).frame = frame;

    // Listen for drag/resize changes
    grid.on('change', (event, items) => {
        if (!items || !dotNetHelper) return;
        const newLayout = items.map(item => ({
            id: item.id || item.el?.getAttribute('gs-id'),
            x: item.x,
            y: item.y,
            w: item.w,
            h: item.h
        }));
        dotNetHelper.invokeMethodAsync('OnLayoutUpdatedFromJS', newLayout)
            .catch(error => console.error('TwDashboard: could not save layout', error));
    });

    return true;
}

export function populateGridContent(gridEl) {
    if (!gridEl) return;
    const items = gridEl.querySelectorAll('.grid-stack-item');
    items.forEach(item => {
        const id = item.getAttribute('gs-id');
        if (!id) return;

        const container = gridEl.closest('.tw-dashboard-root');
        const placeholder = [...container.querySelectorAll('[data-card-placeholder]')]
            .find(element => element.dataset.cardPlaceholder === id);
        const contentHost = item.querySelector('.grid-stack-item-content');

        if (placeholder && contentHost && contentHost.children.length === 0) {
            while (placeholder.firstChild) {
                contentHost.appendChild(placeholder.firstChild);
            }
        }
    });
}

export function configureDragHandles(gridEl) {
    if (!gridEl) return;
    const handles = gridEl.querySelectorAll('.move-handle');
    handles.forEach(handle => {
        handle.style.touchAction = 'none';
        handle.style.cursor = 'grab';
    });
}

export function addCard(containerSelector, cardData) {
    const instance = gridInstances.get(containerSelector);
    if (!instance || !instance.grid) return;

    const grid = instance.grid;
    const maxCols = grid.getColumn();
    if (cardData.x + cardData.w > maxCols) {
        cardData.x = Math.max(0, maxCols - cardData.w);
    }

    grid.addWidget(cardData);
    requestAnimationFrame(() => {
        const gridEl = grid.el;
        populateGridContent(gridEl);
        configureDragHandles(gridEl);
    });
}

export function removeCard(containerSelector, cardId) {
    const instance = gridInstances.get(containerSelector);
    if (!instance || !instance.grid) return;

    const el = instance.grid.el.querySelector(`[gs-id="${cardId}"]`);
    if (el) {
        instance.grid.removeWidget(el);
    }
}

export function loadData(containerSelector, layoutData) {
    const instance = gridInstances.get(containerSelector);
    if (!instance || !instance.grid) return;

    instance.grid.load(layoutData);
    requestAnimationFrame(() => {
        populateGridContent(instance.grid.el);
        configureDragHandles(instance.grid.el);
    });
}

export function setLocked(containerSelector, isLocked) {
    const instance = gridInstances.get(containerSelector);
    if (!instance || !instance.grid) return;
    instance.grid.setStatic(isLocked);
}

export function compact(containerSelector) {
    const instance = gridInstances.get(containerSelector);
    if (!instance || !instance.grid) return;
    instance.grid.compact();
}

export function moveRelative(containerSelector, cardId, direction) {
    const grid = gridInstances.get(containerSelector)?.grid;
    if (!grid || grid.opts.staticGrid) return;
    const ordered = [...grid.engine.nodes].sort((a, b) => a.y - b.y || a.x - b.x);
    const index = ordered.findIndex(node => node.id === cardId);
    const node = ordered[index];
    const target = ordered[index + direction];
    if (!node || !target) return;
    const from = { x: node.x, y: node.y };
    const to = { x: target.x, y: target.y };
    const bottom = Math.max(...ordered.map(item => item.y + item.h));
    grid.batchUpdate();
    try {
        grid.update(node.el, { x: 0, y: bottom });
        grid.update(target.el, from);
        grid.update(node.el, to);
    } finally {
        grid.batchUpdate(false);
    }
    announce(grid, node, 'moved');
}

function announce(grid, node, action) {
    const region = grid.el.closest('.tw-dashboard-root')?.querySelector('[data-dashboard-announcement]');
    const title = node.el.querySelector('h4')?.textContent.trim() || 'Card';
    if (region) region.textContent = `${title} ${action}. Column ${node.x + 1}, row ${node.y + 1}. Width ${node.w}, height ${node.h}.`;
}

function setupDashboardKeyboard(container, grid) {
    const onKeyDown = event => {
        const handle = event.target.closest('.move-handle');
        if (!handle || !container.contains(handle) || grid.opts.staticGrid) return;
        const delta = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[event.key];
        if (!delta) return;
        event.preventDefault();
        const node = handle.closest('.grid-stack-item')?.gridstackNode;
        if (!node) return;
        const before = { x: node.x, y: node.y, w: node.w, h: node.h };
        if (event.shiftKey) {
            grid.update(node.el, { w: Math.max(node.minW || 1, node.w + delta[0]), h: Math.max(node.minH || 1, node.h + delta[1]) });
        } else {
            grid.update(node.el, { x: Math.max(0, node.x + delta[0]), y: Math.max(0, node.y + delta[1]) });
        }
        const changed = node.x !== before.x || node.y !== before.y || node.w !== before.w || node.h !== before.h;
        announce(grid, node, changed ? (event.shiftKey ? 'resized' : 'moved') : (event.shiftKey ? 'could not resize' : 'could not move'));
    };
    container.addEventListener('keydown', onKeyDown);
    const instance = gridInstances.get(`#${container.id}`);
    if (instance) instance.onKeyDown = onKeyDown;
}

export function destroy(containerSelector) {
    teardown(containerSelector);
}

function teardown(containerSelector) {
    const instance = gridInstances.get(containerSelector);
    if (!instance) return;
    window.removeEventListener('resize', instance.onResize);
    cancelAnimationFrame(instance.frame);
    instance.observer.disconnect();
    if (instance.onKeyDown) document.querySelector(containerSelector)?.removeEventListener('keydown', instance.onKeyDown);
    try {
        instance.grid.destroyed = true;
        instance.grid.destroy(false);
    } catch (e) { }
    gridInstances.delete(containerSelector);
}
