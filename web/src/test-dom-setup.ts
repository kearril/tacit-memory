// Component tests render into one shared document; each test starts from an empty page.
import { cleanup } from "@testing-library/react";
import { afterEach } from "vitest";
// jsdom has no popover API; the polyfill gives it popover, popovertarget, light dismiss and Escape as browsers do.
import "@oddbird/popover-polyfill";

// The polyfill shows an open popover with a selector on an escaped class (.\:popover-open) that jsdom's selector engine
// does not match, so every popover would count as hidden. The same rule, as attribute selectors jsdom does match:
const popovers = document.createElement("style");
popovers.textContent =
  '[popover]:not([class~=":popover-open"]) { display: none; } [popover][class~=":popover-open"] { display: block; }';
document.head.append(popovers);

// jsdom has no modal dialogs. Just enough of one for the components: open and close, with a close event (fired at
// once, where browsers queue it). No top layer, no inert page behind, no Escape; tests close the dialog themselves.
Object.assign(HTMLDialogElement.prototype, {
  showModal(this: HTMLDialogElement) {
    this.open = true;
  },
  close(this: HTMLDialogElement) {
    if (this.open) {
      this.open = false;
      this.dispatchEvent(new Event("close"));
    }
  },
});

// jsdom has no layout, so nothing ever resizes; an observer that never reports is all it needs.
globalThis.ResizeObserver ??= class {
  observe() {}
  unobserve() {}
  disconnect() {}
};

afterEach(cleanup);
