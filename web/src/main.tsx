import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MotionConfig } from "motion/react";
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { RouterProvider } from "react-router/dom";
import { worthRetrying } from "./api/client";
import { router } from "./app/router";
// Self-hosted fonts: Latin subsets for UI sans, headings serif and monospace, plus unicode-range sliced Chinese
// typefaces (LXGW WenKai GB Screen for warm body prose, Noto Serif SC for headings, Long Cang for handwritten notes).
import "@fontsource/ibm-plex-sans/latin-400.css";
import "@fontsource/ibm-plex-sans/latin-500.css";
import "@fontsource/ibm-plex-mono/latin-400.css";
import "@fontsource/newsreader/latin-600.css";
import "lxgw-wenkai-screen-webfont/lxgwwenkaigbscreen.css";
import "@fontsource/noto-serif-sc/600.css";
import "@fontsource/long-cang/400.css";
import "./styles/index.css";

const container = document.getElementById("root");
if (!container) {
  throw new Error("The page has no root element.");
}

const queryClient = new QueryClient({ defaultOptions: { queries: { retry: worthRetrying } } });

createRoot(container).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      {/* With reduced motion asked for, Motion keeps fades and drops movement, as the stylesheet's own effects do. */}
      <MotionConfig reducedMotion="user">
        <RouterProvider router={router} />
      </MotionConfig>
    </QueryClientProvider>
  </StrictMode>,
);
