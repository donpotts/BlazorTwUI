/**
 * BlazorTwUI - Universal Kanban Drag & Drop Engine
 * Pointer-based mouse, pen, and touch drag support for the workflow board.
 */
const instances = new Map();

async function ensureStylesheet() {
    const href = new URL('../css/kanban.css', import.meta.url).href;
    const loaded = Array.from(document.querySelectorAll('link[rel="stylesheet"]'))
        .some(link => link.href === href);
    if (loaded) return;

    await new Promise((resolve, reject) => {
        const link = document.createElement('link');
        link.rel = 'stylesheet';
        link.href = href;
        link.onload = resolve;
        link.onerror = () => reject(new Error(`Kanban stylesheet failed to load: ${href}`));
        document.head.appendChild(link);
    });
}

const api = {
    instances,

    init: async function (boardElement, dotNetHelper) {
        if (!boardElement) return;
        await ensureStylesheet();

        const boardId = boardElement.id || ('kanban-' + Math.random().toString(36).substring(2, 9));
        boardElement.id = boardId;

        let activeGhost = null;
        let draggedCard = null;
        let draggedCardId = null;
        let currentTargetColId = null;
        let isPointerDragging = false;
        let startX = 0;
        let startY = 0;
        let offsetX = 0;
        let offsetY = 0;
        let cardRect = null;
        let handleForDrag = null;
        let activePointerId = null;

        function clearAllColumnHighlights() {
            const cols = boardElement.querySelectorAll('[data-column-id]');
            cols.forEach(col => {
                col.classList.remove('ring-2', 'ring-brand-500', 'bg-brand-50/50', 'dark:bg-brand-950/40', 'border-brand-500');
            });
        }

        // --- POINTER / MOUSE / TOUCH UNIVERSAL DRAG ENGINE ---
        function onPointerDown(e) {
            // Ignore non-primary clicks (right click, middle click)
            if (e.button !== undefined && e.button !== 0) return;
            if (draggedCard) return;

            const handle = e.target.closest('.btui-kanban-handle');
            if (!handle || handle.disabled) return;
            const card = handle.closest('.btui-kanban-card');
            if (!card) return;

            try {
                handle.setPointerCapture(e.pointerId);
            } catch (error) {
                console.warn('Kanban pointer capture could not be set.', error);
                return;
            }
            handleForDrag = handle;
            activePointerId = e.pointerId;
            draggedCard = card;
            draggedCardId = card.getAttribute('data-card-id');
            cardRect = card.getBoundingClientRect();
            startX = e.clientX;
            startY = e.clientY;
            offsetX = startX - cardRect.left;
            offsetY = startY - cardRect.top;
            isPointerDragging = false;
            currentTargetColId = null;

            window.addEventListener('pointermove', onPointerMove, { passive: false });
            window.addEventListener('pointerup', onPointerUp);
            window.addEventListener('pointercancel', onPointerCancel);
        }

        // Keep adjacent lanes reachable when a drag is held at either horizontal edge.
        const scrollContainer = boardElement.querySelector('.btui-kanban-scroll');
        let autoScrollFrame = 0, lastX = 0, lastY = 0;
        function highlightUnder(x, y) {
            if (!activeGhost) return;
            activeGhost.style.display = 'none';
            const elUnder = document.elementFromPoint(x, y);
            activeGhost.style.display = '';
            const colUnder = elUnder ? elUnder.closest('[data-column-id]') : null;
            if (colUnder) {
                const colId = colUnder.getAttribute('data-column-id');
                if (currentTargetColId !== colId) {
                    clearAllColumnHighlights();
                    currentTargetColId = colId;
                    colUnder.classList.add('ring-2', 'ring-brand-500', 'bg-brand-50/50', 'dark:bg-brand-950/40', 'border-brand-500');
                    if (navigator.vibrate) navigator.vibrate(8);
                }
            } else {
                clearAllColumnHighlights();
                currentTargetColId = null;
            }
        }
        function startAutoScroll() {
            if (autoScrollFrame || !scrollContainer) return;
            const step = () => {
                if (!isPointerDragging) {
                    autoScrollFrame = 0;
                    return;
                }
                const bounds = scrollContainer.getBoundingClientRect();
                const edge = Math.min(64, bounds.width / 4), max = 14;
                if (lastX < bounds.left + edge) {
                    scrollContainer.scrollLeft -= Math.ceil(max * Math.min(1, (bounds.left + edge - lastX) / edge));
                } else if (lastX > bounds.right - edge) {
                    scrollContainer.scrollLeft += Math.ceil(max * Math.min(1, (lastX - (bounds.right - edge)) / edge));
                }
                highlightUnder(lastX, lastY);
                autoScrollFrame = requestAnimationFrame(step);
            };
            autoScrollFrame = requestAnimationFrame(step);
        }
        function stopAutoScroll() {
            if (autoScrollFrame) { cancelAnimationFrame(autoScrollFrame); autoScrollFrame = 0; }
        }

        function onPointerMove(e) {
            if (!draggedCard || e.pointerId !== activePointerId) return;

            const dist = Math.hypot(e.clientX - startX, e.clientY - startY);
            if (!isPointerDragging && dist >= 8) {
                isPointerDragging = true;

                // Create floating card ghost
                activeGhost = draggedCard.cloneNode(true);
                activeGhost.id = 'kanban-drag-ghost';
                activeGhost.classList.add(
                    'fixed', 'pointer-events-none', 'z-50', 'shadow-2xl', 
                    'opacity-90', 'scale-105', 'rotate-1', 'ring-2', 'ring-brand-500', 
                    'transition-none', 'bg-white', 'dark:bg-slate-900'
                );
                activeGhost.style.width = cardRect.width + 'px';
                activeGhost.style.left = (e.clientX - offsetX) + 'px';
                activeGhost.style.top = (e.clientY - offsetY) + 'px';
                activeGhost.style.margin = '0';
                document.body.appendChild(activeGhost);

                draggedCard.classList.add('opacity-30', 'scale-95');
                draggedCard.style.pointerEvents = 'none';

                if (navigator.vibrate) {
                    navigator.vibrate(12);
                }
            }

            lastX = e.clientX; lastY = e.clientY;
            if (isPointerDragging) startAutoScroll();
            if (isPointerDragging && activeGhost) {
                e.preventDefault();
                activeGhost.style.left = (e.clientX - offsetX) + 'px';
                activeGhost.style.top = (e.clientY - offsetY) + 'px';

                // Find column underneath current pointer
                activeGhost.style.display = 'none';
                const elUnder = document.elementFromPoint(e.clientX, e.clientY);
                activeGhost.style.display = '';

                const colUnder = elUnder ? elUnder.closest('[data-column-id]') : null;
                if (colUnder) {
                    const colId = colUnder.getAttribute('data-column-id');
                    if (currentTargetColId !== colId) {
                        clearAllColumnHighlights();
                        currentTargetColId = colId;
                        colUnder.classList.add('ring-2', 'ring-brand-500', 'bg-brand-50/50', 'dark:bg-brand-950/40', 'border-brand-500');
                        if (navigator.vibrate) navigator.vibrate(8);
                    }
                } else {
                    clearAllColumnHighlights();
                    currentTargetColId = null;
                }
            }
        }

        function finishPointerDrag(commit) {
            stopAutoScroll();
            window.removeEventListener('pointermove', onPointerMove);
            window.removeEventListener('pointerup', onPointerUp);
            window.removeEventListener('pointercancel', onPointerCancel);

            if (activeGhost) {
                activeGhost.remove();
                activeGhost = null;
            }

            if (draggedCard) {
                draggedCard.classList.remove('opacity-30', 'scale-95');
                draggedCard.style.pointerEvents = '';
            }

            if (commit && isPointerDragging && draggedCardId && currentTargetColId) {
                dotNetHelper.invokeMethodAsync('OnCardDroppedJs', draggedCardId, currentTargetColId)
                    .catch(error => console.error('Kanban pointer move callback failed.', error));
                if (navigator.vibrate) navigator.vibrate([15, 30, 15]);
            }

            if (handleForDrag && handleForDrag.hasPointerCapture?.(activePointerId)) {
                try { handleForDrag.releasePointerCapture(activePointerId); } catch { }
            }
            clearAllColumnHighlights();
            handleForDrag = null;
            activePointerId = null;
            draggedCard = null;
            draggedCardId = null;
            currentTargetColId = null;
            isPointerDragging = false;
        }

        function onPointerUp(e) {
            if (e.pointerId === activePointerId) finishPointerDrag(true);
        }

        function onPointerCancel(e) {
            if (e.pointerId === activePointerId) finishPointerDrag(false);
        }

        // Attach listeners
        boardElement.addEventListener('pointerdown', onPointerDown);

        instances.set(boardId, {
            destroy: function () {
                boardElement.removeEventListener('pointerdown', onPointerDown);
                window.removeEventListener('pointermove', onPointerMove);
                window.removeEventListener('pointerup', onPointerUp);
                window.removeEventListener('pointercancel', onPointerCancel);
                finishPointerDrag(false);
            }
        });
    },

    destroy: function (boardElement) {
        if (!boardElement || !boardElement.id) return;
        const instance = instances.get(boardElement.id);
        if (instance) {
            instance.destroy();
            instances.delete(boardElement.id);
        }
    }
};

export const init = (...args) => api.init(...args);
export const destroy = (...args) => api.destroy(...args);

if (typeof window !== 'undefined') window.BlazorKanban = api;
