import { useMutation, useQueryClient } from "@tanstack/react-query";
import {
  ChevronDown,
  FileText,
  LayoutDashboard,
  Library,
  LogOut,
  type LucideIcon,
  Menu,
  Monitor,
  MonitorSmartphone,
  PencilLine,
  ScrollText,
  Settings,
  TriangleAlert,
  X,
} from "lucide-react";
import { type ReactNode, useState } from "react";
import { Link, NavLink, Outlet, useLocation, useNavigate } from "react-router";
import { usePrompts } from "../api/prompts";
import { logout, SESSION_QUERY_KEY } from "../api/session";
import { AppIcon } from "../components/app-icon";
import { Button } from "../components/ui/button";
import { Sheet, SheetClose, SheetContent, SheetTitle, SheetTrigger } from "../components/ui/sheet";
import { Tooltip, TooltipContent, TooltipTrigger } from "../components/ui/tooltip";
import { useSectionNav } from "../pages/settings/section-nav";
import { scrollBehavior } from "../lib/motion";
import { AppearanceControls } from "./AppearanceControls";
import { useDictionary, useSessionStatus } from "./session-context";
import {
  DASHBOARD_PATH,
  LOGIN_PATH,
  LOGS_PATH,
  MEMORY_PATH,
  MEMORY_VIEWS,
  memoryPathOf,
  PROMPT_NAMES,
  promptPathOf,
  PROMPTS_PATH,
  sectionIdOf,
  SECTIONS,
  SETTINGS_PATH,
  settingsPathOf,
} from "../lib/routes";

const navItems: readonly {
  to: string;
  key: "dashboard" | "settings" | "prompts" | "logs" | "memory";
  icon: LucideIcon;
}[] = [
  { to: DASHBOARD_PATH, key: "dashboard", icon: LayoutDashboard },
  { to: SETTINGS_PATH, key: "settings", icon: Settings },
  { to: PROMPTS_PATH, key: "prompts", icon: FileText },
  { to: LOGS_PATH, key: "logs", icon: ScrollText },
  { to: MEMORY_PATH, key: "memory", icon: Library },
];

export function AppShell() {
  const dictionary = useDictionary();
  const [menuOpen, setMenuOpen] = useState(false);

  return (
    <div className="min-h-dvh bg-canvas text-ink lg:grid lg:grid-cols-[var(--tk-size-sidebar)_minmax(0,1fr)]">
      <a
        href="#main-content"
        className="sr-only focus:not-sr-only focus:fixed focus:top-sm focus:left-sm focus:z-(--tk-layer-toast) focus:rounded-md focus:bg-accent focus:px-md focus:py-sm focus:text-sm focus:font-medium focus:text-on-accent focus:shadow-raised focus:outline-none focus-visible:ring-(length:--tk-border-thick) focus-visible:ring-accent focus-visible:ring-offset-(length:--tk-border-thick) focus-visible:ring-offset-surface"
      >
        {dictionary.skipToContent}
      </a>
      <aside className="sticky top-0 hidden h-dvh border-r-(length:--tk-border-thin) border-line bg-surface lg:flex lg:flex-col">
        <SidebarBody onNavigate={() => undefined} />
      </aside>

      <header className="sticky top-0 z-(--tk-layer-nav) flex items-center justify-between gap-md border-b-(length:--tk-border-thin) border-line bg-surface px-md py-sm lg:hidden">
        <Brand />
        <Sheet open={menuOpen} onOpenChange={setMenuOpen}>
          <SheetTrigger asChild>
            <Button variant="ghost" size="icon" aria-label={dictionary.menuOpen}>
              <Menu aria-hidden />
            </Button>
          </SheetTrigger>
          <SheetContent aria-describedby={undefined}>
            <SheetTitle>{dictionary.mainNav}</SheetTitle>
            <div className="absolute top-md right-sm">
              <SheetClose asChild>
                <Button variant="ghost" size="icon" aria-label={dictionary.menuClose}>
                  <X aria-hidden />
                </Button>
              </SheetClose>
            </div>
            <SidebarBody onNavigate={() => setMenuOpen(false)} />
          </SheetContent>
        </Sheet>
      </header>

      <main
        id="main-content"
        tabIndex={-1}
        className="mx-auto w-full max-w-page px-md py-lg outline-none md:px-xl md:py-xl"
      >
        <Outlet />
      </main>
    </div>
  );
}

function SidebarBody({ onNavigate }: { readonly onNavigate: () => void }) {
  const dictionary = useDictionary();
  return (
    <div className="flex h-full flex-col gap-lg p-md">
      <div className="px-sm pt-sm">
        <Brand />
      </div>
      <nav aria-label={dictionary.mainNav} className="flex-1">
        <ul className="grid gap-xs">
          {navItems.map((item) => (
            <li key={item.to} className="relative">
              <NavLink
                to={item.to}
                onClick={onNavigate}
                className={({ isActive }) =>
                  `flex min-h-control items-center gap-sm rounded-md px-md py-xs text-sm font-medium transition-colors outline-none focus-visible:ring-(length:--tk-border-thick) focus-visible:ring-accent ${
                    isActive ? "bg-accent-soft text-accent" : "text-ink-muted hover:bg-surface-raised hover:text-ink"
                  }`
                }
              >
                <item.icon aria-hidden className="size-(--tk-font-size-lg) shrink-0" />
                {dictionary.nav[item.key]}
              </NavLink>
              {item.key === "settings" ? <SettingsSections onNavigate={onNavigate} /> : null}
              {item.key === "prompts" ? <PromptDocuments onNavigate={onNavigate} /> : null}
              {item.key === "memory" ? <MemoryViews onNavigate={onNavigate} /> : null}
            </li>
          ))}
        </ul>
      </nav>
      <div className="grid gap-xs">
        <AppearanceControls />
        <Connection />
      </div>
    </div>
  );
}

interface SubNavItem {
  readonly key: string;
  readonly to: string;
  readonly label: string;
  readonly active: boolean;
  readonly onClick: () => void;
  readonly trailing?: ReactNode;
}

function SidebarSubNav({
  id,
  label,
  current = "page",
  items,
}: {
  readonly id?: string;
  readonly label: string;
  readonly current?: "page" | "location";
  readonly items: readonly SubNavItem[];
}) {
  return (
    <ul id={id} aria-label={label} className="mt-xs ml-lg grid gap-xs border-l-(length:--tk-border-thin) border-line">
      {items.map((item) => (
        <li key={item.key}>
          <Link
            to={item.to}
            aria-current={item.active ? current : undefined}
            onClick={item.onClick}
            className={`-ml-(--tk-border-thin) flex items-center justify-between gap-sm border-l-(length:--tk-border-thick) py-xs pr-sm pl-md text-sm transition-colors outline-none focus-visible:ring-(length:--tk-border-thick) focus-visible:ring-accent ${
              item.active ? "border-accent font-medium text-accent" : "border-transparent text-ink-muted hover:text-ink"
            }`}
          >
            {item.label}
            {item.trailing}
          </Link>
        </li>
      ))}
    </ul>
  );
}

function MemoryViews({ onNavigate }: { readonly onNavigate: () => void }) {
  const dictionary = useDictionary();
  const { pathname } = useLocation();
  if (!pathname.startsWith(MEMORY_PATH)) {
    return null;
  }

  return (
    <SidebarSubNav
      label={dictionary.memory.viewsNav}
      items={MEMORY_VIEWS.map((view) => {
        const path = memoryPathOf(view);
        return {
          key: view,
          to: path,
          label: dictionary.memory.views[view],
          active: pathname === path || pathname.startsWith(`${path}/`),
          onClick: onNavigate,
        };
      })}
    />
  );
}

const SECTIONS_OPEN_KEY = "tacit.settingsSectionsOpen";

function SettingsSections({ onNavigate }: { readonly onNavigate: () => void }) {
  const dictionary = useDictionary();
  const text = dictionary.settings;
  const { pathname } = useLocation();
  const nav = useSectionNav();
  const [open, setOpen] = useState(() => {
    try {
      return window.localStorage.getItem(SECTIONS_OPEN_KEY) !== "false";
    } catch {
      return true;
    }
  });
  if (pathname !== SETTINGS_PATH) {
    return null;
  }

  const toggle = () => {
    setOpen(!open);
    try {
      window.localStorage.setItem(SECTIONS_OPEN_KEY, String(!open));
    } catch {
      // Storage may be disabled; the list simply reopens on the next visit.
    }
  };

  return (
    <>
      <Button
        variant="ghost"
        size="icon"
        aria-expanded={open}
        aria-controls="settings-sections"
        aria-label={text.sectionsNav}
        title={text.sectionsNav}
        className="absolute top-0 right-0 text-accent"
        onClick={toggle}
      >
        <ChevronDown aria-hidden className={`transition-transform ${open ? "" : "-rotate-90"}`} />
      </Button>
      {open ? (
        <SidebarSubNav
          id="settings-sections"
          label={text.sectionsNav}
          current="location"
          items={SECTIONS.map((section) => {
            const problems = nav.problems[section] ?? 0;
            return {
              key: section,
              to: settingsPathOf(section),
              label: text.sections[section],
              active: nav.active === section,
              onClick: () => {
                document
                  .getElementById(sectionIdOf(section))
                  ?.scrollIntoView({ behavior: scrollBehavior(), block: "start" });
                onNavigate();
              },
              trailing:
                problems > 0 ? (
                  <span
                    aria-label={text.problemsIn(problems)}
                    className="rounded-full bg-danger-soft px-sm text-xs text-danger"
                  >
                    {problems}
                  </span>
                ) : null,
            };
          })}
        />
      ) : null}
    </>
  );
}

function PromptDocuments({ onNavigate }: { readonly onNavigate: () => void }) {
  const dictionary = useDictionary();
  const text = dictionary.prompts;
  const { pathname } = useLocation();
  const prompts = usePrompts();
  if (!pathname.startsWith(PROMPTS_PATH)) {
    return null;
  }

  return (
    <SidebarSubNav
      label={text.documentsNav}
      items={PROMPT_NAMES.map((name) => {
        const path = promptPathOf(name);
        const document = prompts.data?.documents.find((candidate) => candidate.name === name);
        const customized = document?.builtIn === false;
        const invalid = document?.problem != null;
        return {
          key: name,
          to: path,
          label: text.documents[name].title,
          active: pathname === path,
          onClick: onNavigate,
          trailing: invalid ? (
            <TriangleAlert
              role="img"
              aria-label={text.invalid}
              className="size-(--tk-font-size-sm) shrink-0 text-danger"
            >
              <title>{text.invalid}</title>
            </TriangleAlert>
          ) : customized ? (
            <PencilLine role="img" aria-label={text.customized} className="size-(--tk-font-size-sm) shrink-0">
              <title>{text.customized}</title>
            </PencilLine>
          ) : null,
        };
      })}
    />
  );
}

function Brand() {
  const dictionary = useDictionary();
  return (
    <span className="flex items-center gap-sm text-base font-semibold">
      <AppIcon />
      {dictionary.appName}
    </span>
  );
}

function Connection() {
  const dictionary = useDictionary();
  const session = useSessionStatus();
  const queryClient = useQueryClient();
  const navigate = useNavigate();

  const leave = useMutation({
    mutationFn: logout,
    onSettled: () => {
      queryClient.setQueryData(SESSION_QUERY_KEY, { ...session, loggedIn: false });
      navigate(LOGIN_PATH, { replace: true });
    },
  });

  const Icon = session.local ? Monitor : MonitorSmartphone;
  const nameClass = "truncate font-mono text-sm font-medium";
  return (
    <div className="flex items-center gap-sm rounded-md bg-surface-raised p-sm">
      <span className="grid size-(--tk-size-control) shrink-0 place-items-center rounded-sm bg-surface text-ink-muted">
        <Icon aria-hidden className="size-(--tk-font-size-base)" />
      </span>
      <span className="grid min-w-0 flex-1 leading-(--tk-line-height-tight)">
        {session.machineDescription == null ? (
          <span className={nameClass}>{session.machineName}</span>
        ) : (
          // A button, so the description can be reached from the keyboard as well as by hovering.
          <Tooltip>
            <TooltipTrigger asChild>
              <button
                type="button"
                className={`${nameClass} rounded-sm text-left outline-none focus-visible:ring-(length:--tk-border-thick) focus-visible:ring-accent`}
              >
                {session.machineName}
              </button>
            </TooltipTrigger>
            <TooltipContent side="top">{session.machineDescription}</TooltipContent>
          </Tooltip>
        )}
        <span className="truncate text-xs text-ink-muted">
          {session.local ? dictionary.connection.local : dictionary.connection.remote}
        </span>
      </span>
      {session.local ? null : (
        <Button
          variant="ghost"
          size="icon"
          aria-label={dictionary.logout}
          title={dictionary.logout}
          disabled={leave.isPending}
          onClick={() => leave.mutate()}
        >
          <LogOut aria-hidden />
        </Button>
      )}
    </div>
  );
}
