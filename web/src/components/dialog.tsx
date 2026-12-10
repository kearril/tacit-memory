import { type ReactNode, useEffect, useId, useRef } from "react";

/**
 * A note that stops the page until it is answered: the browser's own modal dialog, so the page behind is inert, focus
 * stays inside, and Escape closes it. `open` decides whether it shows; Escape asks `onDismiss`, which should answer
 * the way the safe button does. On opening, focus goes to the element marked `data-autofocus`, the safe choice.
 */
export function Dialog({
  open,
  title,
  icon,
  children,
  actions,
  onDismiss,
}: {
  readonly open: boolean;
  readonly title: string;
  readonly icon?: ReactNode;
  readonly children: ReactNode;
  readonly actions: ReactNode;
  readonly onDismiss: () => void;
}) {
  const id = useId();
  const dialog = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    const element = dialog.current;
    if (!element) {
      return;
    }
    if (open && !element.open) {
      element.showModal();
      element.querySelector<HTMLElement>("[data-autofocus]")?.focus();
    } else if (!open && element.open) {
      element.close();
    }
  }, [open]);

  return (
    <dialog
      ref={dialog}
      aria-labelledby={`${id}-title`}
      aria-describedby={`${id}-body`}
      // Closed by Escape or the back gesture while still meant to be open: that is a dismissal. Closed because `open`
      // turned false, this render's `open` is already false and nothing is asked.
      onClose={() => open && onDismiss()}
      className="pen-dialog m-auto w-[min(26rem,calc(100%-2rem))] rounded-sketch-soft border-pen border-ink-muted bg-note p-0 text-ink shadow-[4px_6px_0_var(--color-pencil-soft)]"
    >
      <div className="flex flex-col gap-4 px-6 pt-5.5 pb-5">
        <div className="flex items-center gap-3">
          {icon}
          <h1 id={`${id}-title`} className="m-0 font-serif text-xl font-semibold">
            {title}
          </h1>
        </div>
        <div id={`${id}-body`} className="text-[15px] leading-relaxed text-ink-soft">
          {children}
        </div>
        <div className="flex flex-wrap justify-end gap-3">{actions}</div>
      </div>
    </dialog>
  );
}
