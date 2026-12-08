/**
 * Puts text on the clipboard. The clipboard API exists only in a secure context, and the interface is often opened over
 * plain http on the local network, so there a hidden field is selected and copied instead.
 */
export async function copyText(text: string): Promise<void> {
  if (window.isSecureContext && navigator.clipboard) {
    await navigator.clipboard.writeText(text);
    return;
  }
  const field = document.createElement("textarea");
  field.value = text;
  field.setAttribute("readonly", "");
  field.style.position = "fixed";
  field.style.opacity = "0";
  document.body.append(field);
  field.select();
  try {
    if (!document.execCommand("copy")) {
      throw new Error("The browser refused to copy.");
    }
  } finally {
    field.remove();
  }
}
