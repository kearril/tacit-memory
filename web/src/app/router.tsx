import { createBrowserRouter, type RouteObject } from "react-router";
import { copy } from "../copy";
import { paths, UI_BASE } from "../lib/routes";
import { Kit } from "../pages/Kit";
import { NotFound } from "../pages/NotFound";
import { Placeholder } from "../pages/Placeholder";
import { TodayPage } from "../pages/today/TodayPage";
import { AppShell } from "./AppShell";

const pages: RouteObject[] = [
  { index: true, element: <TodayPage /> },
  { path: "day/:date", element: <TodayPage /> },
  {
    path: `${paths.memory}/*`,
    element: <Placeholder title={copy.memory.title} heading={copy.memory.heading} message={copy.memory.placeholder} />,
  },
  {
    path: `${paths.settings}/*`,
    element: (
      <Placeholder title={copy.settings.title} heading={copy.settings.heading} message={copy.settings.placeholder} />
    ),
  },
  // The sheet of hand-drawn pieces is for development; a built interface answers it as a missing page.
  ...(import.meta.env.DEV ? [{ path: paths.kit, element: <Kit /> }] : []),
  { path: "*", element: <NotFound /> },
];

export const router = createBrowserRouter([{ element: <AppShell />, children: pages }], { basename: UI_BASE });
