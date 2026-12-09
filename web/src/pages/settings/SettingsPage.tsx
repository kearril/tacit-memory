import { useEffect, useState } from "react";
import { NavLink, useBlocker, useLocation } from "react-router";
import { ApiError } from "../../api/client";
import { useStatus } from "../../api/queries";
import { useDocumentTitle } from "../../app/use-document-title";
import { FloatingNote } from "../../components/controls";
import { Dialog } from "../../components/dialog";
import { PencilDoodle, WarningDoodle } from "../../components/doodles";
import { SketchButton, TextButton } from "../../components/pen";
import { copy } from "../../copy";
import { paths } from "../../lib/routes";
import { AboutTab } from "./AboutTab";
import { ConfigTab } from "./ConfigTab";
import {
  changeCount,
  changesOf,
  formOf,
  rebase,
  type Problems,
  problemsOf,
  serverProblems,
  type SettingsDocument,
  type SettingsForm,
} from "./draft";
import { LogsTab } from "./LogsTab";
import { isChangedElsewhere, useSaveSettings, useSettings, useWarnings } from "./queries";
import { RestartNotice } from "./RestartNotice";

const text = copy.settings;

type Tab = "config" | "logs" | "about";

const tabPaths: Record<Tab, string> = {
  config: paths.settings,
  logs: `${paths.settings}/logs`,
  about: `${paths.settings}/about`,
};

function tabOf(pathname: string): Tab {
  return pathname.startsWith(tabPaths.logs) ? "logs" : pathname.startsWith(tabPaths.about) ? "about" : "config";
}

function Tabs({ warningsToday }: { readonly warningsToday: number }) {
  return (
    <nav
      aria-label={text.sections}
      className="slide-mark flex gap-7 [--mark-y:6px] [--mark:--settings-tab] before:top-auto before:h-[3px] before:rounded-full before:bg-forest"
    >
      {(Object.keys(tabPaths) as Tab[]).map((tab) => (
        <NavLink
          key={tab}
          to={tabPaths[tab]}
          end={tab === "config"}
          className="relative py-1.5 text-[17px] text-ink-soft no-underline transition-colors aria-[current=page]:font-medium aria-[current=page]:text-ink not-supports-[anchor-name:--a]:aria-[current=page]:underline motion-reduce:transition-none"
        >
          {text.tabs[tab]}
          {tab === "logs" && warningsToday > 0 && (
            <>
              <span
                aria-hidden
                className="pen-breathe absolute -top-1 -right-4.5 grid h-4.5 min-w-4.5 place-items-center rounded-full bg-amber px-1 text-xs font-semibold text-ink-on-forest"
              >
                {warningsToday}
              </span>
              <span className="sr-only">{text.warningsToday(warningsToday)}</span>
            </>
          )}
        </NavLink>
      ))}
    </nav>
  );
}

/** The problems a refused save named: on their fields where they can be placed, the rest as lines in the save note. */
interface Refusal {
  readonly fields: Problems;
  readonly other: readonly string[];
  readonly changedElsewhere: boolean;
}

const noRefusal: Refusal = { fields: {}, other: [], changedElsewhere: false };

function refusalOf(error: unknown): Refusal {
  if (isChangedElsewhere(error)) {
    return { ...noRefusal, changedElsewhere: true };
  }
  if (error instanceof ApiError && error.error !== null && error.message !== "") {
    return { ...serverProblems(error.message), changedElsewhere: false };
  }
  return { ...noRefusal, other: [error instanceof Error ? error.message : String(error)] };
}

function SaveNote({
  count,
  problems,
  refusal,
  saving,
  onSave,
  onDiscard,
  onReload,
}: {
  readonly count: number;
  readonly problems: boolean;
  readonly refusal: Refusal;
  readonly saving: boolean;
  readonly onSave: () => void;
  readonly onDiscard: () => void;
  readonly onReload: () => void;
}) {
  const t = text.save;
  return (
    <>
      <PencilDoodle className="pen-sway text-amber" />
      <span className="flex-1 text-[15px]">{t.changes(count)}</span>
      <SketchButton variant="secondary" size="sm" onClick={onDiscard}>
        {t.discard}
      </SketchButton>
      <SketchButton size="sm" disabled={problems || saving} onClick={onSave}>
        {saving ? t.saving : t.save}
      </SketchButton>
      {(problems || refusal.changedElsewhere || refusal.other.length > 0) && (
        <div className="w-full text-[13px] text-rust">
          {problems && <p className="m-0">{t.fixFirst}</p>}
          {refusal.changedElsewhere && (
            <p className="m-0 flex flex-wrap items-center gap-x-3">
              {t.changedElsewhere}
              <TextButton onClick={onReload}>{t.reload}</TextButton>
            </p>
          )}
          {refusal.other.map((line) => (
            <p key={line} className="m-0 [overflow-wrap:anywhere]">
              {t.failed(line)}
            </p>
          ))}
        </div>
      )}
    </>
  );
}

function Configure({
  document,
  onReload,
  tab,
}: {
  readonly document: SettingsDocument;
  readonly onReload: () => void;
  readonly tab: Tab;
}) {
  const status = useStatus();
  const save = useSaveSettings();
  // Null until the first edit: the form then is what config.yaml holds. Edits keep the read they were made on, so a
  // newer read carries them over without taking back what changed elsewhere.
  const [edited, setEdited] = useState<{ readonly base: SettingsDocument; readonly form: SettingsForm } | null>(null);
  const [refusal, setRefusal] = useState<Refusal>(noRefusal);
  const form = edited === null ? formOf(document) : rebase(edited.base, edited.form, document);
  const changes = changesOf(document, form);
  const count = changeCount(changes);
  const found = problemsOf(form);
  const problems = { ...refusal.fields, ...found };
  const dirty = count > 0;

  const blocker = useBlocker(({ nextLocation }) => dirty && !nextLocation.pathname.startsWith(paths.settings));
  useEffect(() => {
    if (!dirty) {
      return;
    }
    const warn = (event: BeforeUnloadEvent) => event.preventDefault();
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [dirty]);

  const update = (next: SettingsForm) => {
    setEdited({ base: document, form: next });
    // What the service refused no longer stands once the form changes, except that config.yaml moved underneath.
    setRefusal((now) => ({ ...noRefusal, changedElsewhere: now.changedElsewhere }));
  };
  const discard = () => {
    setEdited(null);
    setRefusal(noRefusal);
  };
  const submit = () =>
    save.mutate(
      { hash: document.hash, changes },
      {
        onSuccess: () => discard(),
        onError: (error) => setRefusal(refusalOf(error)),
      },
    );

  return (
    <>
      {tab === "config" && (
        <ConfigTab document={document} form={form} problems={problems} status={status.data} onChange={update} />
      )}
      <FloatingNote shown={dirty} label={text.save.note}>
        <SaveNote
          count={count}
          problems={Object.keys(found).length > 0}
          refusal={refusal}
          saving={save.isPending}
          onSave={submit}
          onDiscard={discard}
          onReload={() => {
            setRefusal(noRefusal);
            onReload();
          }}
        />
      </FloatingNote>
      <Dialog
        open={blocker.state === "blocked"}
        title={text.save.leaveTitle}
        icon={<WarningDoodle className="text-amber" />}
        onDismiss={() => blocker.reset?.()}
        actions={
          <>
            <SketchButton variant="danger" size="sm" onClick={() => blocker.proceed?.()}>
              {text.save.leaveAnyway}
            </SketchButton>
            <SketchButton size="sm" data-autofocus onClick={() => blocker.reset?.()}>
              {text.save.stay}
            </SketchButton>
          </>
        }
      >
        {text.save.leave(count)}
      </Dialog>
    </>
  );
}

/** The settings page: what config.yaml holds, the service's warnings and errors, and where things are. */
export function SettingsPage() {
  const tab = tabOf(useLocation().pathname);
  useDocumentTitle(text.tabTitles[tab]);
  const settings = useSettings();
  const warnings = useWarnings();
  const today = warnings.data?.days.find((day) => day.date === warnings.data?.today)?.entries.length ?? 0;

  return (
    <>
      <div className="flex flex-wrap items-end gap-x-12 gap-y-4">
        <h1 className="m-0 font-serif text-4xl font-semibold desk:text-[44px]">{text.heading}</h1>
        <Tabs warningsToday={today} />
      </div>
      <RestartNotice />
      {settings.isError && tab === "config" && (
        <div className="mt-10 flex flex-wrap items-center gap-4">
          <p className="m-0 [overflow-wrap:anywhere] text-amber-ink">{text.loadFailed(settings.error.message)}</p>
          <SketchButton variant="secondary" onClick={() => void settings.refetch()}>
            {text.retry}
          </SketchButton>
        </div>
      )}
      {/* A read that fails after one that worked leaves the form, and the edits in it, as they were. */}
      {settings.data ? (
        <Configure document={settings.data} tab={tab} onReload={() => void settings.refetch()} />
      ) : (
        settings.isPending && tab === "config" && <p className="mt-10 text-ink-muted">{text.loading}</p>
      )}
      {tab === "logs" && <LogsTab warnings={warnings} />}
      {tab === "about" && <AboutTab />}
    </>
  );
}
