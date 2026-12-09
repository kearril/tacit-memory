import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MotionConfig } from "motion/react";
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { RouterProvider } from "react-router/dom";
import { ApiError } from "./api/client";
import { router } from "./app/router";
// Headings and the few handwritten lines. Both packages split the Chinese glyphs into unicode-range slices, so a page
// downloads only the slices its text uses. Body text uses the system's own Chinese sans-serif.
import "@fontsource/noto-serif-sc/600.css";
import "@fontsource/long-cang/400.css";
import "./styles/index.css";

const container = document.getElementById("root");
if (!container) {
  throw new Error("The page has no root element.");
}

// A request the service turned down (a missing page, a bad query) gets the same answer when asked again; only a failure
// on the way, or of the service itself, is worth retrying.
const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      retry: (failures, error) => !(error instanceof ApiError && error.status < 500) && failures < 3,
    },
  },
});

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
