import { useEffect, useRef, useState } from "react";
import { useToast } from "./toast-context";

const COPIED_MILLISECONDS = 1500;

// navigator.clipboard requires a secure context, which a plain-HTTP LAN connection is not; fall back to a hidden textarea.
export async function copyText(text: string): Promise<boolean> {
  if (window.isSecureContext && navigator.clipboard !== undefined) {
    try {
      await navigator.clipboard.writeText(text);
      return true;
    } catch {
      // Fall through to the textarea fallback.
    }
  }
  const field = document.createElement("textarea");
  field.value = text;
  field.setAttribute("readonly", "");
  field.style.position = "fixed";
  field.style.opacity = "0";
  document.body.append(field);
  field.select();
  try {
    return document.execCommand("copy");
  } finally {
    field.remove();
  }
}

export function useCopy() {
  const showToast = useToast();
  const [copied, setCopied] = useState(false);
  const timerRef = useRef<number | null>(null);

  useEffect(
    () => () => {
      if (timerRef.current !== null) {
        window.clearTimeout(timerRef.current);
      }
    },
    [],
  );

  async function copy(text: string, copiedMessage: string) {
    if (await copyText(text)) {
      if (timerRef.current !== null) {
        window.clearTimeout(timerRef.current);
      }
      setCopied(true);
      timerRef.current = window.setTimeout(() => {
        timerRef.current = null;
        setCopied(false);
      }, COPIED_MILLISECONDS);
      showToast(copiedMessage);
    }
  }

  return { copied, copy };
}
