import { type PointerEvent, type ReactNode, useLayoutEffect, useRef, useState } from "react";

interface Thumb {
  readonly top: number;
  readonly height: number;
}

const MIN_THUMB = 36;

/**
 * A scrolling box whose scrollbar is a pencil stroke instead of the platform's. The box still scrolls natively, by
 * wheel, touch and keyboard; the stroke shows where it is and can be dragged. It only appears when there is more to
 * scroll to.
 */
export function PenScroll({
  className = "",
  boxClassName = "",
  children,
}: {
  /** Classes for the frame: placement such as sticky. */
  readonly className?: string;
  /** Classes for the scrolling box itself: its height limit and padding. */
  readonly boxClassName?: string;
  readonly children: ReactNode;
}) {
  const box = useRef<HTMLDivElement>(null);
  const content = useRef<HTMLDivElement>(null);
  const [thumb, setThumb] = useState<Thumb | null>(null);
  const [dragging, setDragging] = useState(false);
  const drag = useRef<{ readonly y: number; readonly scroll: number } | null>(null);

  useLayoutEffect(() => {
    const element = box.current;
    if (element === null || content.current === null) {
      return;
    }
    const measure = () => {
      const { scrollHeight, clientHeight, scrollTop } = element;
      if (scrollHeight <= clientHeight + 1) {
        setThumb(null);
        return;
      }
      const height = Math.max(MIN_THUMB, (clientHeight * clientHeight) / scrollHeight);
      const top = (scrollTop / (scrollHeight - clientHeight)) * (clientHeight - height);
      setThumb({ top, height });
    };
    measure();
    element.addEventListener("scroll", measure, { passive: true });
    const resize = new ResizeObserver(measure);
    // The box changes size with the page, the content with what the list holds.
    resize.observe(element);
    resize.observe(content.current);
    return () => {
      element.removeEventListener("scroll", measure);
      resize.disconnect();
    };
  }, []);

  // Pixels of scrolling per pixel the stroke moves.
  const ratio = () => {
    const element = box.current;
    if (element === null || thumb === null) {
      return 0;
    }
    return (element.scrollHeight - element.clientHeight) / Math.max(1, element.clientHeight - thumb.height);
  };

  const onPointerDown = (event: PointerEvent<HTMLDivElement>) => {
    const element = box.current;
    if (element === null || event.button !== 0) {
      return;
    }
    event.preventDefault();
    event.currentTarget.setPointerCapture(event.pointerId);
    drag.current = { y: event.clientY, scroll: element.scrollTop };
    setDragging(true);
  };

  const onPointerMove = (event: PointerEvent<HTMLDivElement>) => {
    if (drag.current === null || box.current === null) {
      return;
    }
    box.current.scrollTop = drag.current.scroll + (event.clientY - drag.current.y) * ratio();
  };

  const onPointerUp = () => {
    drag.current = null;
    setDragging(false);
  };

  return (
    <div className={`group/scroll relative ${className}`}>
      <div ref={box} className={`[scrollbar-width:none] [&::-webkit-scrollbar]:hidden ${boxClassName}`}>
        <div ref={content}>{children}</div>
      </div>
      {thumb && (
        <div aria-hidden="true" className="absolute top-0 right-0 bottom-0 w-3">
          <svg
            className="absolute inset-y-1 left-1/2 h-[calc(100%-8px)] w-1 -translate-x-1/2"
            preserveAspectRatio="none"
            viewBox="0 0 4 100"
          >
            <path
              className="stroke-pencil-soft"
              d="M2 0V100"
              strokeWidth={1}
              strokeDasharray="3 5"
              vectorEffect="non-scaling-stroke"
            />
          </svg>
          <div
            onPointerDown={onPointerDown}
            onPointerMove={onPointerMove}
            onPointerUp={onPointerUp}
            onPointerCancel={onPointerUp}
            className={`absolute left-0 w-3 cursor-grab touch-none transition-opacity duration-200 motion-reduce:transition-none ${dragging ? "cursor-grabbing opacity-100" : "opacity-60 group-hover/scroll:opacity-90"}`}
            style={{ top: thumb.top, height: thumb.height }}
          >
            <svg className="block size-full" preserveAspectRatio="none" viewBox="0 0 12 100">
              <path
                className={dragging ? "stroke-ink-soft" : "stroke-ink-muted"}
                d="M6.4 3C5.2 20 7.1 34 5.8 50 4.9 66 7.2 80 6 97"
                fill="none"
                strokeWidth={dragging ? 4.5 : 3.5}
                strokeLinecap="round"
                vectorEffect="non-scaling-stroke"
              />
            </svg>
          </div>
        </div>
      )}
    </div>
  );
}
