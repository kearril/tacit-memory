/** Whether a key press is the bare `/` that should move to the search box: not while typing, composing or chording. */
export function isSearchShortcut(event: KeyboardEvent): boolean {
  if (event.key !== "/" || event.isComposing || event.ctrlKey || event.metaKey || event.altKey) {
    return false;
  }
  const target = event.target;
  if (!(target instanceof HTMLElement)) {
    return true;
  }
  return !(target.isContentEditable || target.closest("input, textarea, select, [contenteditable]"));
}
