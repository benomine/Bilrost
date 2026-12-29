import React, { useEffect, useRef } from "react";
import OriginalRoot from "@theme-original/Root";

function ReadingProgress() {
  const progressRef = useRef(null);

  useEffect(() => {
    let frame = 0;
    const updateProgress = (event) => {
      if (frame !== 0) {
        return;
      }

      frame = window.requestAnimationFrame(() => {
        frame = 0;
        const documentScroller =
          document.scrollingElement ?? document.documentElement;
        const target = event?.target;
        const elementScroller =
          target instanceof HTMLElement &&
          target !== document.body &&
          target !== document.documentElement &&
          !target.closest(".theme-doc-sidebar-container, .table-of-contents") &&
          target.scrollHeight > target.clientHeight
            ? target
            : null;
        const scroller = elementScroller ?? documentScroller;
        const scrollableHeight = scroller.scrollHeight - scroller.clientHeight;
        const scrollTop =
          scroller === documentScroller
            ? window.scrollY || documentScroller.scrollTop
            : scroller.scrollTop;
        const progress =
          scrollableHeight > 0
            ? Math.min(Math.max(scrollTop / scrollableHeight, 0), 1)
            : 0;

        if (progressRef.current) {
          progressRef.current.style.transform = `scaleX(${progress})`;
        }
      });
    };

    const resizeObserver = new ResizeObserver(updateProgress);
    resizeObserver.observe(document.documentElement);
    window.addEventListener("scroll", updateProgress, { passive: true });
    document.addEventListener("scroll", updateProgress, {
      capture: true,
      passive: true,
    });
    window.addEventListener("resize", updateProgress);
    updateProgress();

    return () => {
      resizeObserver.disconnect();
      window.removeEventListener("scroll", updateProgress);
      document.removeEventListener("scroll", updateProgress, true);
      window.removeEventListener("resize", updateProgress);
      if (frame !== 0) {
        window.cancelAnimationFrame(frame);
      }
    };
  }, []);

  return <div aria-hidden="true" className="bifrostReadingProgress" ref={progressRef} />;
}

export default function Root({ children }) {
  return (
    <OriginalRoot>
      {children}
      <ReadingProgress />
    </OriginalRoot>
  );
}
