export function followTail(element) {
    if (element?.isConnected) element.scrollTop = element.scrollHeight;
}
