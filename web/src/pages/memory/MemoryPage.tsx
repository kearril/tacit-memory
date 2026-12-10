import { Navigate, Route, Routes, useLocation, useSearchParams } from "react-router";
import { useDocumentTitle } from "../../app/use-document-title";
import { PageTabs } from "../../components/tabs";
import { copy } from "../../copy";
import { memoryPaths } from "../../lib/routes";
import { PagesView } from "./PagesView";
import { PersonaView } from "./PersonaView";
import { RawReader } from "./RawReader";
import { RawView } from "./RawView";
import { SearchView } from "./SearchView";
import { WorkstreamsView } from "./WorkstreamsView";

const text = copy.memory;

const TABS = ["persona", "workstreams", "pages", "raw"] as const;
type Tab = (typeof TABS)[number];

function tabOf(pathname: string): Tab | null {
  return TABS.find((tab) => pathname === memoryPaths[tab] || pathname.startsWith(`${memoryPaths[tab]}/`)) ?? null;
}

/** Memory in its four layers, one tab each, and the answers to a search of it. */
export function MemoryPage() {
  const tab = tabOf(useLocation().pathname);
  const [params] = useSearchParams();
  const query = params.get("q");
  useDocumentTitle(tab !== null ? text.tabs[tab] : query ? text.search.title(query) : text.title);
  return (
    <>
      <div className="flex flex-wrap items-end gap-x-12 gap-y-4">
        <h1 className="m-0 font-serif text-4xl font-semibold desk:text-[44px]">{text.heading}</h1>
        <PageTabs
          label={text.sections}
          mark="--memory-tab"
          items={TABS.map((name) => ({ to: memoryPaths[name], label: text.tabs[name] }))}
        />
      </div>
      <Routes>
        <Route index element={<Navigate to={memoryPaths.persona} replace />} />
        <Route path="persona" element={<PersonaView />} />
        <Route path="workstreams/:name?" element={<WorkstreamsView />} />
        <Route path="pages/:slug?" element={<PagesView />} />
        <Route path="raw" element={<RawView />} />
        <Route path="raw/*" element={<RawReader />} />
        <Route path="search" element={<SearchView />} />
        <Route path="*" element={<Navigate to={memoryPaths.persona} replace />} />
      </Routes>
    </>
  );
}
