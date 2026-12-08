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

afterEach(cleanup);
