const handles = new WeakMap();

export function open(dialog, receiver) {
  const previous = document.activeElement;
  const cancel = event => {
    event.preventDefault();
    receiver.invokeMethodAsync('CloseFromBrowser').catch(() => {});
  };
  const keydown = event => {
    if (event.key !== 'Tab') return;
    const items = [...dialog.querySelectorAll('a[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])')]
      .filter(el => el.tabIndex >= 0 && el.getClientRects().length && getComputedStyle(el).visibility !== 'hidden' && !el.closest('[inert]'));
    if (!items.length) {
      event.preventDefault();
      dialog.focus();
      return;
    }
    const index = items.indexOf(document.activeElement);
    if ((event.shiftKey && index <= 0) || (!event.shiftKey && (index < 0 || index === items.length - 1))) {
      event.preventDefault();
      (event.shiftKey ? items[items.length - 1] : items[0]).focus();
    }
  };
  const observer = new MutationObserver(() => {
    if (!dialog.isConnected) close(dialog);
  });
  handles.set(dialog, () => {
    observer.disconnect();
    dialog.removeEventListener('cancel', cancel);
    dialog.removeEventListener('keydown', keydown);
    if (dialog.open) dialog.close();
    if (previous?.isConnected && typeof previous.focus === 'function') previous.focus();
  });
  dialog.addEventListener('cancel', cancel);
  dialog.addEventListener('keydown', keydown);
  observer.observe(document, { childList: true, subtree: true });
  try {
    dialog.showModal();
  } catch (error) {
    close(dialog);
    throw error;
  }
}

export function close(dialog) {
  const dispose = handles.get(dialog);
  if (!dispose) return;
  handles.delete(dialog);
  dispose();
}
