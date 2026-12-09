import { createBrowserRouter, type RouteObject } from "react-router";
import { paths, UI_BASE } from "../lib/routes";
import { NotFound } from "../pages/NotFound";
import { SettingsPage } from "../pages/settings/SettingsPage";
import { TodayPage } from "../pages/today/TodayPage";
import { AppShell } from "./AppShell";

const pages: RouteObject[] = [
  { index: true, element: <TodayPage /> },
  { path: "day/:date", element: <TodayPage /> },
  // Loaded on first visit: the markdown renderer it brings is most of its weight, and the home page has no use for it.
  {
    path: `${paths.memory}/*`,
    lazy: async () => ({ Component: (await import("../pages/memory/MemoryPage")).MemoryPage }),
  },
  { path: `${paths.settings}/*`, element: <SettingsPage /> },
  // The sheet of hand-drawn pieces is for development; a built interface answers it as a missing page.
  ...(import.meta.env.DEV
    ? [{ path: paths.kit, lazy: async () => ({ Component: (await import("../pages/Kit")).Kit }) }]
    : []),
  { path: "*", element: <NotFound /> },
];

export const router = createBrowserRouter([{ element: <AppShell />, children: pages }], { basename: UI_BASE });
