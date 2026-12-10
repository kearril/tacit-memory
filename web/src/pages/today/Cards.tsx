import { Link } from "react-router";
import { ClientSticker } from "../../components/client-icons";
import { WaveDoodle } from "../../components/doodles";
import { CardHeading, PaperCard } from "../../components/pen";
import { copy } from "../../copy";
import { plainExcerpt } from "../../lib/memory";
import { paths, workstreamPath } from "../../lib/routes";
import { isNewer, type Problem, problemOf, type TacitStatus } from "../../lib/today";
import { clientName } from "../../lib/client-name";
import type { components } from "../../api/schema";

type ClientLatest = components["schemas"]["ClientLatest"];
type WorkstreamItem = components["schemas"]["WorkstreamItem"];

const text = copy.status;

function repoName(repo: string): string {
  return text.repoNames[repo] ?? repo;
}

function problemTitle(problem: Problem): string {
  if (problem.kind === "model") {
    return text.modelMissing(text.modelRoles[problem.role]);
  }
  return problem.state === "paused"
    ? text.repoPaused(repoName(problem.repo))
    : text.repoOffline(repoName(problem.repo));
}

function SmallTick() {
  return (
    <svg aria-hidden="true" width="16" height="14" viewBox="0 0 16 14" className="flex-none">
      <path
        className="stroke-forest"
        d="M2 7.5c1.4 1 2.6 2.4 3.6 4 2.2-4 5.2-7.4 8.4-9.5"
        fill="none"
        strokeWidth={1.8}
        strokeLinecap="round"
        strokeLinejoin="round"
      />
    </svg>
  );
}

/** The service's health line by line: a tick for what is fine, a wave for what merely waits. */
function StatusLines({ status, latest }: { readonly status: TacitStatus; readonly latest: string | null }) {
  const lines: { readonly wave: boolean; readonly words: string }[] = [];
  if (problemOf(status)?.kind !== "model") {
    lines.push({ wave: false, words: text.modelsConfigured });
  }
  for (const repo of status.repos) {
    if (repo.state === "synced") {
      lines.push({ wave: false, words: text.repoSynced(repoName(repo.repo)) });
    } else if (repo.state === "local") {
      lines.push({ wave: false, words: text.repoLocal(repoName(repo.repo)) });
    }
    if (repo.ahead > 0) {
      lines.push({ wave: true, words: text.ahead(repoName(repo.repo), repo.ahead) });
    }
  }
  lines.push({ wave: false, words: text.clients(status.clients.filter((client) => client.injected).length) });
  lines.push(
    latest !== null && isNewer(latest, status.version)
      ? { wave: true, words: text.newVersion(latest) }
      : { wave: false, words: text.version(status.version) },
  );
  return (
    <ul className="m-0 flex list-none flex-col gap-3 p-0 text-[15px]">
      {lines.map((line) => (
        <li key={line.words} className="flex items-center gap-2.5">
          {line.wave ? <WaveDoodle /> : <SmallTick />}
          {line.words}
        </li>
      ))}
    </ul>
  );
}

function ProblemDetail({ problem }: { readonly problem: Problem }) {
  return (
    <>
      <p className="m-0 text-[15px] leading-relaxed text-amber-ink">
        {problem.kind === "model"
          ? text.modelMissingWhy
          : problem.state === "paused"
            ? text.repoPausedWhy
            : text.repoOfflineWhy}
      </p>
      {problem.kind === "repo" && (
        <>
          <code className="my-3 block rounded-lg bg-amber-fill/60 px-3 py-2 text-sm text-amber-ink">
            {text.syncCommand}
          </code>
          {problem.message && (
            <p className="m-0 mb-2 text-sm [overflow-wrap:anywhere] text-amber-ink">
              {text.serviceSaid(problem.message)}
            </p>
          )}
        </>
      )}
      <Link
        to={problem.kind === "model" ? paths.settings : `${paths.settings}/logs`}
        className="mb-4 inline-block text-sm text-amber-ink"
      >
        {problem.kind === "model" ? text.openSettings : text.logs}
      </Link>
    </>
  );
}

/** The status section: frameless on paper when all is well; pinned amber warning card only when something needs action. */
export function StatusCard({ status, latest }: { readonly status: TacitStatus; readonly latest: string | null }) {
  const problem = problemOf(status);
  if (problem) {
    return (
      <PaperCard tone="warn" fasten="pin">
        <CardHeading tone="warn">{problemTitle(problem)}</CardHeading>
        <ProblemDetail problem={problem} />
        <StatusLines status={status} latest={latest} />
      </PaperCard>
    );
  }
  return (
    <section>
      <CardHeading>{text.healthy}</CardHeading>
      <StatusLines status={status} latest={latest} />
    </section>
  );
}

/** On a phone the status is one line, opened for the details. */
export function StatusLine({ status, latest }: { readonly status: TacitStatus; readonly latest: string | null }) {
  const problem = problemOf(status);
  return (
    <details
      className={`mb-6 rounded-sketch border-pen px-4 py-2.5 ${problem ? "border-amber-line bg-amber-wash" : "border-pencil bg-sheet"}`}
    >
      <summary
        className={`flex min-h-6 cursor-pointer items-center gap-2 font-medium ${problem ? "text-amber-ink" : "text-forest"}`}
      >
        {problem ? <WaveDoodle /> : <SmallTick />}
        {problem ? problemTitle(problem) : text.healthy}
        <span className="sr-only">{text.details}</span>
      </summary>
      <div className="mt-3">
        {problem && <ProblemDetail problem={problem} />}
        <StatusLines status={status} latest={latest} />
      </div>
    </details>
  );
}

export function ActiveCard({ workstreams }: { readonly workstreams: readonly WorkstreamItem[] }) {
  return (
    <PaperCard fasten="clip">
      <CardHeading>{copy.active.heading}</CardHeading>
      {workstreams.length === 0 ? (
        <p className="m-0 text-[15px] text-ink-muted">{copy.active.none}</p>
      ) : (
        <ul className="m-0 flex list-none flex-col gap-3 p-0">
          {workstreams.map((workstream) => {
            const summary = workstream.summary ? plainExcerpt(workstream.summary) : null;
            return (
              <li key={workstream.name}>
                <Link
                  to={workstreamPath(workstream.name)}
                  title={summary ?? undefined}
                  className="group -mx-2 block rounded-sketch-soft px-2 py-1.5 text-ink no-underline transition-colors hover:bg-paper/80 motion-reduce:transition-none"
                >
                  <span className="flex items-center gap-2 font-serif text-[17px] font-semibold">
                    <span aria-hidden="true" className="size-2 flex-none rounded-full bg-forest" />
                    <span className="decoration-forest-mist decoration-2 underline-offset-4 group-hover:underline">
                      {workstream.name}
                    </span>
                  </span>
                  {summary && (
                    <span className="mt-1 line-clamp-2 pl-4 text-[13.5px] leading-relaxed text-ink-muted">
                      {summary}
                    </span>
                  )}
                </Link>
              </li>
            );
          })}
        </ul>
      )}
    </PaperCard>
  );
}

function lastSeen(started: string, now: Date): string {
  const at = new Date(started);
  const minutes = Math.floor((now.getTime() - at.getTime()) / 60_000);
  if (minutes < 5) {
    return copy.clients.justNow;
  }
  if (minutes < 60) {
    return copy.clients.minutesAgo(minutes);
  }
  if (minutes < 24 * 60) {
    return copy.clients.hoursAgo(Math.floor(minutes / 60));
  }
  if (minutes < 48 * 60) {
    return copy.clients.yesterday;
  }
  return copy.clients.on(at);
}

export function ClientsCard({
  clients,
  latest,
  now,
}: {
  readonly clients: readonly string[];
  readonly latest: readonly ClientLatest[];
  readonly now: Date;
}) {
  return (
    <section>
      <CardHeading>{copy.clients.heading}</CardHeading>
      {clients.length === 0 ? (
        <p className="m-0 text-[15px] text-ink-muted">{copy.clients.none}</p>
      ) : (
        <ul className="m-0 flex list-none flex-col gap-3.5 p-0">
          {clients.map((client) => {
            const seen = latest.find((item) => item.client === client);
            const when = seen ? lastSeen(seen.started, now) : null;
            const fullLine = seen && when ? copy.clients.lastSeen(seen.machine, when) : copy.clients.never;
            return (
              <li key={client} className="flex min-w-0 items-center gap-3">
                <ClientSticker client={client} />
                <span className="min-w-0 flex-1">
                  <span className="block text-[15px] font-medium">{clientName(client)}</span>
                  {seen && when ? (
                    <span title={fullLine} className="flex min-w-0 items-baseline text-[13px] text-ink-muted">
                      <span className="min-w-0 truncate">{seen.machine}</span>
                      <span className="flex-none whitespace-nowrap">
                        {copy.clients.seenSeparator}
                        {when}
                      </span>
                    </span>
                  ) : (
                    <span className="block text-[13px] text-ink-muted">{copy.clients.never}</span>
                  )}
                </span>
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
}
