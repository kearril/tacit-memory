import { useMutation, useQueryClient } from "@tanstack/react-query";
import {
  Activity,
  Archive,
  ArrowDownUp,
  ArrowUpRight,
  CalendarClock,
  ChevronDown,
  CircleCheck,
  CloudUpload,
  HardDriveDownload,
  RefreshCw,
  CircleDashed,
  Cpu,
  DatabaseZap,
  FolderSync,
  Hourglass,
  Link2,
  type LucideIcon,
  ScrollText,
  Server,
  TriangleAlert,
  Users,
} from "lucide-react";
import { type ReactNode, useEffect, useState } from "react";
import { Link } from "react-router";
import {
  BACKUP_AFFECTS,
  type BackupTarget,
  REINDEX_AFFECTS,
  runBackup,
  runReindex,
  useBackups,
} from "../../api/backups";
import { afterCommand } from "../../api/effects";
import { PROBE_AFFECTS, runProbe } from "../../api/probe";
import { STATUS_QUERY_KEY, type StatusReport } from "../../api/status";
import { CHOOSES_SIDE, runSync, SIDE_COMMANDS, SYNC_AFFECTS, type SyncRecord, type SyncResult } from "../../api/sync";
import { useDictionary } from "../../app/session-context";
import { AgentLogo } from "../../components/agent-logo";
import { Alert, AlertDescription, AlertTitle } from "../../components/ui/alert";
import { ConfirmDialog } from "../../components/ui/alert-dialog";
import { Badge } from "../../components/ui/badge";
import { Button } from "../../components/ui/button";
import { Card, CardTitle } from "../../components/ui/card";
import { CopyButton } from "../../components/ui/copy-button";
import { copyText } from "../../components/ui/copy-text";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "../../components/ui/dropdown-menu";
import { useToast } from "../../components/ui/toast-context";
import { IconTile } from "../../components/ui/icon-tile";
import { type Dictionary, errorTextOf } from "../../i18n/messages";
import { type AgentRow, agentsOf } from "./agents";
import { clockOf, dayText, fileNameOf, remainingOf, sizeOf, timeText, versionText } from "../../lib/format";
import { RELEASES_URL, useUpdateCheck } from "../../lib/update-check";
import { classifyFailure, type TitledFailure } from "../../components/command-failure";
import { QueryResult } from "../../components/query-result";
import { BusyIcon } from "../../components/ui/busy-icon";
import { ProbeLine } from "../../components/probe-line";
import { IconAction, InfoRow } from "./parts";
import { RestoreDialog } from "./RestoreDialog";
import {
  BACKUPS_ANCHOR,
  CANDIDATES_ANCHOR,
  LOGS_PATH,
  logsPathOf,
  personaPathOf,
  settingsPathOf,
} from "../../lib/routes";

interface CardProps {
  readonly report: StatusReport;
  readonly locale: string;
  readonly className: string;
}

function CardHeading({
  id,
  icon: Icon,
  title,
  badge,
  actions,
}: {
  readonly id: string;
  readonly icon: LucideIcon;
  readonly title: string;
  readonly badge?: ReactNode;
  readonly actions?: ReactNode;
}) {
  return (
    <header className="flex items-center gap-sm">
      <IconTile icon={Icon} />
      <CardTitle id={id} className="min-w-0 flex-1 truncate text-base">
        {title}
      </CardTitle>
      {badge}
      {actions === undefined ? null : <div className="flex shrink-0 items-center gap-xs">{actions}</div>}
    </header>
  );
}

function Unreadable() {
  const dictionary = useDictionary();
  return <p className="text-sm text-ink-muted">{dictionary.dashboard.unreadable}</p>;
}

function useNow(running: boolean): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    if (!running) {
      return;
    }
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [running]);
  return now;
}

function useCardFailure() {
  const [failure, setFailure] = useState<TitledFailure | null>(null);
  return {
    failure,
    clear: () => setFailure(null),
    fail: (title: string, error: Error) => setFailure({ title, failure: classifyFailure(error) }),
  };
}

function FailureAlert({ failure }: { readonly failure: TitledFailure | null }) {
  const dictionary = useDictionary();
  return failure === null ? null : (
    <Alert tone="danger">
      <AlertTitle>{failure.title}</AlertTitle>
      <AlertDescription>{errorTextOf(failure.failure.error, dictionary)}</AlertDescription>
    </Alert>
  );
}

export function ModelsCard({
  report,
  fetchedAt,
  className,
}: Omit<CardProps, "locale"> & { readonly fetchedAt: number }) {
  const dictionary = useDictionary();
  const text = dictionary.dashboard.modelStates;
  const queryClient = useQueryClient();
  const items = report.models?.items;
  const cooling = items?.some((model) => model.state === "coolingDown") ?? false;
  const now = Math.max(useNow(cooling), fetchedAt);
  const failed = useCardFailure();
  const probe = useMutation({
    mutationFn: runProbe,
    onMutate: failed.clear,
    onSuccess: () => afterCommand(queryClient, PROBE_AFFECTS),
    onError: (error) => failed.fail(dictionary.probe.failedTitle, error),
  });

  const remaining = (items ?? []).map((model) =>
    model.state === "coolingDown" && model.coolingSeconds !== null
      ? remainingOf(model.coolingSeconds, fetchedAt, now)
      : null,
  );
  const expired = remaining.some((seconds) => seconds === 0);
  useEffect(() => {
    if (expired) {
      void queryClient.invalidateQueries({ queryKey: STATUS_QUERY_KEY });
    }
  }, [expired, fetchedAt, queryClient]);

  return (
    <Card
      variant="flat"
      aria-labelledby="models-title"
      className={`${cooling ? "ring-(length:--tk-border-thin) ring-warning" : ""} ${className}`}
    >
      <CardHeading
        id="models-title"
        icon={Cpu}
        title={dictionary.dashboard.cards.models}
        badge={
          cooling ? (
            <Badge tone="warning">
              <Hourglass aria-hidden />
              {text.cooling}
            </Badge>
          ) : null
        }
        actions={
          <IconAction
            type="button"
            label={dictionary.probe.button}
            disabled={probe.isPending}
            onClick={() => probe.mutate()}
          >
            <BusyIcon busy={probe.isPending} icon={Activity} />
          </IconAction>
        }
      />
      {items === undefined ? (
        <Unreadable />
      ) : (
        <ul className="grid gap-sm">
          {items.map((model, index) => {
            const result = probe.data?.results.find((candidate) => candidate.role === model.role);
            return (
              <li key={model.role} className="grid min-w-0">
                <span className="flex items-center justify-between gap-md text-sm">
                  <span className="truncate">{dictionary.dashboard.models[model.role] ?? model.role}</span>
                  {model.state === "available" ? (
                    <Badge tone="success">
                      <CircleCheck aria-hidden />
                      {text.available}
                    </Badge>
                  ) : model.state === "coolingDown" ? (
                    <Badge tone="warning" className="tabular-nums">
                      <Hourglass aria-hidden />
                      {text.coolingDown(clockOf(remaining[index] ?? 0))}
                    </Badge>
                  ) : (
                    <Badge>
                      <CircleDashed aria-hidden />
                      {text.unconfigured}
                    </Badge>
                  )}
                </span>
                {result === undefined ? null : <ProbeLine result={result} />}
              </li>
            );
          })}
        </ul>
      )}
      <FailureAlert failure={failed.failure} />
    </Card>
  );
}

export function IndexCard({ report, locale, className }: CardProps) {
  const dictionary = useDictionary();
  const text = dictionary.dashboard.index;
  const consolidation = report.consolidation;
  const pending = report.pending;
  const showToast = useToast();
  const queryClient = useQueryClient();
  const failed = useCardFailure();
  const reindex = useMutation({
    mutationFn: runReindex,
    onMutate: failed.clear,
    onSuccess: (result) => {
      showToast(dictionary.dashboard.reindex.done(result.files, result.units));
      void afterCommand(queryClient, REINDEX_AFFECTS);
    },
    onError: (error) => failed.fail(dictionary.dashboard.reindex.failed, error),
  });

  return (
    <Card variant="flat" aria-labelledby="index-title" className={className}>
      <CardHeading
        id="index-title"
        icon={DatabaseZap}
        title={dictionary.dashboard.cards.index}
        actions={
          <>
            {report.service == null ? null : <ScheduleButton webAddress={report.service.webAddress} />}
            <ReindexButton busy={reindex.isPending} onConfirm={() => reindex.mutate()} />
          </>
        }
      />
      {consolidation == null ? (
        <Unreadable />
      ) : consolidation.lastConsolidationDay === null || consolidation.daysSince === null ? (
        <span className="text-lg font-semibold">{text.never}</span>
      ) : (
        <div className="grid gap-xs">
          <span className="text-xs text-ink-muted">{text.lastConsolidation}</span>
          <span className="text-lg leading-(--tk-line-height-tight) font-semibold">
            {text.daysAgo(consolidation.daysSince)}
            {consolidation.daysSince > 1 ? (
              <span className="ml-sm text-sm font-regular text-ink-muted">
                {dayText(consolidation.lastConsolidationDay, locale, { dateStyle: "medium" })}
              </span>
            ) : null}
          </span>
        </div>
      )}
      {pending == null ? null : <Waiting pending={pending} />}
      <FailureAlert failure={failed.failure} />
    </Card>
  );
}

// Written in English for the local agent regardless of UI language.
function scheduleInstruction(consolidationUrl: string): string {
  return [
    "Set up a scheduled task in your environment that checks whether my TacitMemory memory needs consolidating:",
    "",
    "1. The task must run on this computer: the TacitMemory service accepts only local connections, so a task that runs in the cloud cannot reach it. If you have no way to schedule a task that runs on this computer, tell me so and do not set one up another way.",
    "2. Ask me what time of day it should run, and run it once a day at that time. Do not pick a time yourself.",
    `3. Each run: send \`GET ${consolidationUrl}\`. If the JSON response has \`"due": true\`, remind me to run the tacit-consolidate skill. If it has \`"due": false\`, do nothing. Never start a consolidation yourself.`,
    "4. When it is set up, tell me the task's name, when it runs, and how to see and remove it.",
  ].join("\n");
}

// Always uses the service's loopback `webAddress`, never `location.origin`, since a remote device's URL requires auth.
function ScheduleButton({ webAddress }: { readonly webAddress: string }) {
  const dictionary = useDictionary();
  const text = dictionary.dashboard.index;
  const showToast = useToast();
  return (
    <IconAction
      type="button"
      label={text.copySchedule}
      onClick={async () => {
        if (await copyText(scheduleInstruction(new URL("/api/consolidation", webAddress).href))) {
          showToast(text.scheduleCopied);
        }
      }}
    >
      <CalendarClock aria-hidden />
    </IconAction>
  );
}

export function LogsCard({ report, className }: Omit<CardProps, "locale">) {
  const dictionary = useDictionary();
  const text = dictionary.dashboard.logs;
  const logs =
    report.logs?.warnings == null || report.logs.errors == null
      ? undefined
      : { warnings: report.logs.warnings, errors: report.logs.errors };
  const notable = logs === undefined ? 0 : logs.warnings + logs.errors;

  return (
    <Card variant="flat" aria-labelledby="logs-title" className={className}>
      <CardHeading
        id="logs-title"
        icon={ScrollText}
        title={dictionary.dashboard.cards.logs}
        actions={
          <IconAction asChild label={text.view}>
            <Link to={notable === 0 ? LOGS_PATH : logsPathOf({ levels: new Set(["warning", "error"]), query: "" })}>
              <ScrollText aria-hidden />
            </Link>
          </IconAction>
        }
      />
      {logs === undefined ? (
        <Unreadable />
      ) : (
        <div className="grid gap-xs">
          <span className="text-xs text-ink-muted">{text.today}</span>
          {notable === 0 ? (
            <span className="text-lg leading-(--tk-line-height-tight) font-semibold">{text.quiet}</span>
          ) : (
            <span className="flex flex-wrap gap-x-md text-lg leading-(--tk-line-height-tight) font-semibold">
              <span className={logs.warnings > 0 ? "text-warning" : "text-ink-muted"}>
                {text.warnings(logs.warnings)}
              </span>
              <span className={logs.errors > 0 ? "text-danger" : "text-ink-muted"}>{text.errors(logs.errors)}</span>
            </span>
          )}
        </div>
      )}
    </Card>
  );
}

const CANDIDATES_PATH = personaPathOf(CANDIDATES_ANCHOR);

function Waiting({ pending }: { readonly pending: NonNullable<StatusReport["pending"]> }) {
  const dictionary = useDictionary();
  const text = dictionary.dashboard.index;
  const lines = [
    { count: pending.candidates ?? 0, words: text.candidates, warn: false, to: CANDIDATES_PATH },
    { count: pending.formatProblems ?? 0, words: text.formatProblems, warn: true, to: null },
    { count: pending.unsummarizedWeeks ?? 0, words: text.unsummarizedWeeks, warn: false, to: null },
  ].filter((line) => line.count > 0);

  return lines.length === 0 ? (
    <p className="flex items-center gap-xs text-sm text-ink-muted">
      <CircleCheck aria-hidden className="size-(--tk-font-size-sm) text-success" />
      {text.clear}
    </p>
  ) : (
    <ul className="grid gap-xs text-sm">
      {lines.map((line) => (
        <li key={line.words(0)} className={line.warn ? "text-warning" : undefined}>
          {line.to === null ? (
            line.words(line.count)
          ) : (
            <Link to={line.to} className="text-accent underline-offset-2 hover:underline">
              {line.words(line.count)}
            </Link>
          )}
        </li>
      ))}
    </ul>
  );
}

function ReindexButton({ busy, onConfirm }: { readonly busy: boolean; readonly onConfirm: () => void }) {
  const dictionary = useDictionary();
  const text = dictionary.dashboard.reindex;
  return (
    <ConfirmDialog
      trigger={
        <IconAction type="button" label={text.button} disabled={busy}>
          <BusyIcon busy={busy} icon={RefreshCw} />
        </IconAction>
      }
      title={text.title}
      body={text.body}
      cancel={text.cancel}
      confirm={text.confirm}
      onConfirm={onConfirm}
    />
  );
}

export function BackupsCard({ locale, className }: { readonly locale: string; readonly className: string }) {
  const dictionary = useDictionary();
  const text = dictionary.dashboard.backups;
  const backups = useBackups();
  const showToast = useToast();
  const queryClient = useQueryClient();
  const failed = useCardFailure();
  const backup = useMutation({
    mutationFn: (target: BackupTarget) => runBackup(target),
    onMutate: failed.clear,
    onSuccess: (result, target) => {
      showToast(target === "remote" ? text.cloudBackedUp : text.backedUp(fileNameOf(result.location)));
    },
    onError: (error, target) => failed.fail(target === "remote" ? text.cloudFailedTitle : text.failed, error),
    onSettled: () => afterCommand(queryClient, BACKUP_AFFECTS),
  });
  const list = backups.data;
  const latest = list?.local[0];
  const lastRemote = list?.lastRemote ?? null;

  return (
    <Card variant="flat" id={BACKUPS_ANCHOR} aria-labelledby="backups-title" className={className}>
      <CardHeading
        id="backups-title"
        icon={Archive}
        title={dictionary.dashboard.cards.backups}
        actions={
          list === undefined ? undefined : (
            <>
              <RestoreDialog list={list} locale={locale} />
              <DropdownMenu>
                <DropdownMenuTrigger asChild>
                  <IconAction
                    type="button"
                    label={text.backUpNow}
                    variant="default"
                    size="default"
                    className="gap-xs px-sm"
                    disabled={backup.isPending}
                  >
                    <BusyIcon busy={backup.isPending} icon={HardDriveDownload} />
                    <ChevronDown aria-hidden />
                  </IconAction>
                </DropdownMenuTrigger>
                <DropdownMenuContent>
                  <DropdownMenuItem onSelect={() => backup.mutate("local")}>
                    <HardDriveDownload aria-hidden />
                    {text.backUpLocal}
                  </DropdownMenuItem>
                  <DropdownMenuItem
                    disabled={!list.remoteConfigured}
                    hint={list.remoteConfigured ? undefined : text.cloudNotConfigured}
                    onSelect={() => backup.mutate("remote")}
                  >
                    <CloudUpload aria-hidden />
                    {text.backUpCloud}
                  </DropdownMenuItem>
                </DropdownMenuContent>
              </DropdownMenu>
            </>
          )
        }
      />
      <QueryResult
        query={backups}
        title={dictionary.dashboard.unreadable}
        skeleton={<div aria-busy="true" className="py-lg" />}
        failure={(error) => (
          <FailureAlert failure={{ title: dictionary.dashboard.unreadable, failure: classifyFailure(error) }} />
        )}
      >
        {(loaded) => (
          <>
            {latest === undefined ? (
              <span className="text-lg font-semibold">{text.none}</span>
            ) : (
              <div className="grid gap-xs">
                <span className="text-lg leading-(--tk-line-height-tight) font-semibold">
                  {timeText(latest.at, locale)}
                </span>
                <span className="text-xs text-ink-muted">
                  {text.latest(text.kinds[latest.kind], sizeOf(latest.bytes, locale))}
                </span>
                <span className="text-xs text-ink-muted">{text.count(loaded.local.length)}</span>
              </div>
            )}
            <div className="flex items-center justify-between gap-md text-sm">
              <span className="text-ink-muted">{text.cloud}</span>
              {!loaded.remoteConfigured ? (
                <span className="flex items-center gap-sm">
                  <span className="text-ink-muted">{text.cloudNotConfigured}</span>
                  <Link to={settingsPathOf("backup")} className="text-accent underline-offset-2 hover:underline">
                    {text.configure}
                  </Link>
                </span>
              ) : lastRemote === null ? (
                <span className="text-ink-muted">{text.cloudNever}</span>
              ) : (
                <span className="flex min-w-0 items-center gap-sm">
                  <span className="truncate text-xs text-ink-muted">{timeText(lastRemote.at, locale)}</span>
                  {lastRemote.succeeded ? (
                    <Badge tone="success">
                      <CircleCheck aria-hidden />
                      {text.cloudSucceeded}
                    </Badge>
                  ) : (
                    <Badge tone="danger" title={lastRemote.error ?? undefined}>
                      <TriangleAlert aria-hidden />
                      {text.cloudFailed}
                    </Badge>
                  )}
                </span>
              )}
            </div>
            <FailureAlert failure={failed.failure} />
          </>
        )}
      </QueryResult>
    </Card>
  );
}

const SYNC_SETTINGS_PATH = settingsPathOf("sync");

const OUTCOME_TONES: Readonly<Record<SyncRecord["outcome"], "success" | "warning" | "danger">> = {
  synced: "success",
  failed: "danger",
  handEdits: "warning",
  conflict: "warning",
  unrelated: "warning",
  restorePaused: "warning",
};

export function SyncCard({ report, locale, className }: CardProps) {
  const dictionary = useDictionary();
  const text = dictionary.dashboard.sync;
  const sync = report.sync;
  const showToast = useToast();
  const queryClient = useQueryClient();
  const failed = useCardFailure();
  const [result, setResult] = useState<SyncResult | null>(null);
  const run = useMutation({
    mutationFn: runSync,
    onMutate: () => {
      failed.clear();
      setResult(null);
    },
    onSuccess: (answer) => {
      if (answer.record?.outcome === "synced") {
        showToast(answer.report);
      } else {
        setResult(answer);
      }
    },
    onError: (error) => failed.fail(text.runFailed, error),
    onSettled: () => afterCommand(queryClient, SYNC_AFFECTS),
  });

  const last = sync?.last ?? null;
  // The sync run from here stands for the last one until the status reports a later one.
  const ran =
    result?.record != null && (last === null || Date.parse(last.at) <= Date.parse(result.record.at))
      ? { record: result.record, report: result.report }
      : null;
  const record = ran?.record ?? last;
  const notice = ran?.report ?? (record === null ? null : explanationOf(record, text));

  return (
    <Card variant="flat" aria-labelledby="sync-title" className={className}>
      <CardHeading
        id="sync-title"
        icon={FolderSync}
        title={dictionary.dashboard.cards.sync}
        actions={
          sync?.remote == null ? undefined : (
            <IconAction type="button" label={text.syncNow} disabled={run.isPending} onClick={() => run.mutate()}>
              <BusyIcon busy={run.isPending} icon={ArrowDownUp} />
            </IconAction>
          )
        }
      />
      {sync == null ? (
        <Unreadable />
      ) : sync.remote === null ? (
        <div className="grid gap-xs">
          <span className="text-lg leading-(--tk-line-height-tight) font-semibold">{text.off}</span>
          <span className="text-sm text-ink-muted">
            {text.offNote}{" "}
            <Link to={SYNC_SETTINGS_PATH} className="text-accent underline-offset-2 hover:underline">
              {text.configure}
            </Link>
          </span>
        </div>
      ) : (
        <>
          {record === null ? (
            // No sync yet, or its record cannot be read: the service's line says which.
            <span className="text-sm text-ink-muted">{sync.lines.at(1)}</span>
          ) : (
            <div className="grid gap-xs">
              <span className="text-xs text-ink-muted">{text.lastSync}</span>
              <span className="flex flex-wrap items-center gap-sm text-lg leading-(--tk-line-height-tight) font-semibold">
                {timeText(record.at, locale)}
                <Badge tone={OUTCOME_TONES[record.outcome]}>
                  {record.outcome === "synced" ? <CircleCheck aria-hidden /> : <TriangleAlert aria-hidden />}
                  {text.outcomes[record.outcome]}
                </Badge>
              </span>
            </div>
          )}
          <dl className="grid grid-cols-[auto_minmax(0,1fr)] content-start items-center gap-x-lg gap-y-xs text-sm">
            <InfoRow label={text.remote}>
              <Address value={sync.remote} label={text.remote} />
            </InfoRow>
            <InfoRow label={text.unpushed}>
              {sync.unpushed === null ? (
                // The service's line gives the reason the count cannot be read.
                <span title={sync.lines.at(2)} className="text-ink-muted">
                  {text.unpushedUnknown}
                </span>
              ) : (
                <span>{text.unpushedCount(sync.unpushed)}</span>
              )}
            </InfoRow>
          </dl>
          {record === null || notice === null ? null : (
            <Alert tone={OUTCOME_TONES[record.outcome] === "danger" ? "danger" : "warning"}>
              <AlertDescription className="break-words">{notice}</AlertDescription>
            </Alert>
          )}
          {record !== null && CHOOSES_SIDE[record.outcome] ? <SideCommands /> : null}
        </>
      )}
      <FailureAlert failure={failed.failure} />
    </Card>
  );
}

function explanationOf(record: SyncRecord, text: Dictionary["dashboard"]["sync"]): string | null {
  switch (record.outcome) {
    case "synced":
      return null;
    case "failed":
      return text.failed(record.detail);
    case "handEdits":
      return text.handEdits(record.detail);
    case "conflict":
      return text.conflict(record.detail);
    case "unrelated":
      return text.unrelated;
    case "restorePaused":
      return text.restorePaused;
  }
}

function SideCommands() {
  const text = useDictionary().dashboard.sync;
  const commands = [
    [text.useLocal, SIDE_COMMANDS.local],
    [text.useRemote, SIDE_COMMANDS.remote],
  ] as const;
  return (
    <div className="grid gap-xs text-sm">
      <p className="text-ink-muted">{text.chooseSide}</p>
      <dl className="grid grid-cols-[auto_minmax(0,1fr)] items-center gap-x-lg gap-y-xs">
        {commands.map(([label, command]) => (
          <InfoRow key={command} label={label}>
            {/* The two commands differ only in their flag, so a narrow card wraps before it rather than truncating it. */}
            <code className="min-w-0 flex-1 font-mono select-all">
              {command.slice(0, command.lastIndexOf(" ") + 1)}
              <span className="whitespace-nowrap">{command.slice(command.lastIndexOf(" ") + 1)}</span>
            </code>
            <CopyButton value={command} label={text.copyCommand} copiedMessage={text.commandCopied} />
          </InfoRow>
        ))}
      </dl>
    </div>
  );
}

function Address({
  value,
  label,
  children,
}: {
  readonly value: string;
  readonly label: string;
  readonly children?: ReactNode;
}) {
  const dictionary = useDictionary();
  return (
    <>
      <span title={value} className="min-w-0 flex-1 truncate select-all">
        {value}
      </span>
      {children}
      <CopyButton
        value={value}
        label={dictionary.dashboard.copy(label)}
        copiedMessage={dictionary.dashboard.copied(label)}
      />
    </>
  );
}

const SERVICE_PILL_BASE =
  "inline-flex shrink-0 items-center gap-xs rounded-full px-sm py-xs text-xs leading-(--tk-line-height-tight) font-medium whitespace-nowrap [&_svg]:size-(--tk-font-size-sm) [&_svg]:shrink-0";

export function ServiceCard({ report, className }: Omit<CardProps, "locale">) {
  const dictionary = useDictionary();
  const text = dictionary.dashboard.service;
  const service = report.service;
  const showToast = useToast();
  const failed = useCardFailure();
  const { available, checking, checkNow } = useUpdateCheck(service?.version);

  function handleCheckUpdate() {
    failed.clear();
    checkNow(undefined, {
      onSuccess: (found) => showToast(found === null ? text.upToDate : text.updateFound(found.version)),
      onError: (error) => failed.fail(text.checkUpdateFailed, error),
    });
  }

  return (
    <Card aria-labelledby="service-title" className={className}>
      <CardHeading
        id="service-title"
        icon={Server}
        title={dictionary.dashboard.cards.service}
        badge={
          service?.version == null ? null : (
            <span className="flex shrink-0 flex-wrap items-center gap-xs">
              <a
                href={RELEASES_URL}
                target="_blank"
                rel="noopener noreferrer"
                title={service.version}
                className={`${SERVICE_PILL_BASE} bg-surface-raised text-ink-muted transition-colors hover:bg-accent-soft hover:text-accent`}
              >
                {text.version(versionText(service.version))}
                <ArrowUpRight aria-hidden />
              </a>
              {available === null ? null : (
                <a
                  href={available.url}
                  target="_blank"
                  rel="noopener noreferrer"
                  className={`${SERVICE_PILL_BASE} bg-accent-soft text-accent transition-opacity hover:opacity-85`}
                >
                  {text.updateAvailable(available.version)}
                  <ArrowUpRight aria-hidden />
                </a>
              )}
              <button
                type="button"
                disabled={checking}
                onClick={handleCheckUpdate}
                className={`${SERVICE_PILL_BASE} cursor-pointer bg-surface-raised text-ink-muted transition-colors hover:bg-accent-soft hover:text-accent disabled:pointer-events-none disabled:opacity-50`}
              >
                <BusyIcon busy={checking} icon={RefreshCw} />
                {text.checkUpdate}
              </button>
            </span>
          )
        }
      />
      {service == null ? (
        <Unreadable />
      ) : (
        <dl className="grid grid-cols-[auto_minmax(0,1fr)] content-start items-center gap-x-lg gap-y-xs text-sm">
          {service.endpoint === null ? null : (
            <InfoRow label={text.mcp}>
              <Address value={service.endpoint} label={text.mcp} />
            </InfoRow>
          )}
          <InfoRow label={text.web}>
            <Address value={service.webAddress} label={text.web} />
          </InfoRow>
          <InfoRow label={text.extraListener}>
            {service.extraListener === null ? (
              <span className="text-ink-muted">{text.noExtraListener}</span>
            ) : (
              <Address value={service.extraListener.address} label={text.extraListener}>
                {!service.running ? (
                  <Badge>
                    <CircleDashed aria-hidden />
                    {text.serviceNotRunning}
                  </Badge>
                ) : service.extraListener.failureReason === null ? (
                  <Badge tone="success">
                    <CircleCheck aria-hidden />
                    {text.listening}
                  </Badge>
                ) : (
                  <Badge tone="danger" title={service.extraListener.failureReason}>
                    <TriangleAlert aria-hidden />
                    {text.listenFailed}
                  </Badge>
                )}
              </Address>
            )}
          </InfoRow>
        </dl>
      )}
      <FailureAlert failure={failed.failure} />
    </Card>
  );
}

const BINDINGS_PATH = settingsPathOf("bindings");
const SHOWN_CLIENTS = 12;
const CLIENT_STATES = ["bound", "broken", "unbound"] as const;
type ClientState = (typeof CLIENT_STATES)[number];

function stateOf(row: AgentRow): ClientState {
  return row.binding === null ? "unbound" : row.binding.problem === null ? "bound" : "broken";
}

const STATE_DOTS: Record<ClientState, string> = {
  bound: "bg-success",
  broken: "bg-danger",
  unbound: "bg-ink-muted",
};

function StateDot({ state }: { readonly state: ClientState }) {
  return <span aria-hidden className={`size-(--tk-space-sm) shrink-0 rounded-full ${STATE_DOTS[state]}`} />;
}

export function ClientsCard({ report, locale, className }: CardProps) {
  const dictionary = useDictionary();
  const text = dictionary.dashboard.agents;
  const bindings = report.bindings?.items;
  const rows = agentsOf(bindings ?? [], report.clients?.items ?? []);
  const shown = rows.length > SHOWN_CLIENTS ? rows.slice(0, SHOWN_CLIENTS - 1) : rows;
  const known = bindings !== undefined;
  const states = known ? CLIENT_STATES.filter((state) => rows.some((row) => stateOf(row) === state)) : [];
  const stateText: Record<ClientState, string> = { bound: text.bound, broken: text.broken, unbound: text.seenOnly };

  return (
    <Card variant="flat" aria-labelledby="clients-title" className={className}>
      <CardHeading
        id="clients-title"
        icon={Users}
        title={text.title}
        badge={
          states.length === 0 ? null : (
            <ul
              aria-label={text.legend}
              className="flex flex-wrap items-center gap-x-md gap-y-xs text-xs text-ink-muted"
            >
              {states.map((state) => (
                <li key={state} className="flex items-center gap-xs">
                  <StateDot state={state} />
                  {stateText[state]}
                </li>
              ))}
            </ul>
          )
        }
        actions={
          rows.length === 0 ? undefined : (
            <IconAction asChild label={text.manage}>
              <Link to={BINDINGS_PATH}>
                <Link2 aria-hidden />
              </Link>
            </IconAction>
          )
        }
      />
      {bindings === undefined && report.clients == null ? (
        <Unreadable />
      ) : (
        <>
          {rows.length === 0 ? null : (
            <ul className="flex flex-wrap gap-sm">
              {shown.map((row) => {
                const state = stateOf(row);
                const problem = row.binding?.problem ?? null;
                const seen = seenText(row.lastSeen, locale, text);
                const detail = !known
                  ? seen
                  : `${problem === null ? stateText[state] : dictionary.dashboard.bindingProblems[problem]} · ${seen}`;
                return (
                  <li
                    key={row.key}
                    title={`${row.label}\n${detail}`}
                    className="flex min-w-0 items-center gap-sm rounded-full bg-surface-raised py-xs pr-md pl-xs text-sm"
                  >
                    <AgentLogo icon={row.icon} />
                    <span className="truncate">{row.label}</span>
                    {known ? <StateDot state={state} /> : null}
                    <span className="sr-only">{detail}</span>
                  </li>
                );
              })}
              {rows.length > shown.length ? (
                <li>
                  <Link
                    to={BINDINGS_PATH}
                    aria-label={text.moreLabel(rows.length - shown.length)}
                    className="flex h-full items-center rounded-full bg-surface-raised px-md text-sm text-accent hover:bg-accent-soft"
                  >
                    {text.more(rows.length - shown.length)}
                  </Link>
                </li>
              ) : null}
            </ul>
          )}
          {known ? null : <p className="text-sm text-ink-muted">{text.bindingsUnreadable}</p>}
          {bindings !== undefined && bindings.length === 0 ? (
            <div className="flex flex-wrap items-center justify-between gap-sm">
              <p className="text-sm text-ink-muted">{rows.length === 0 ? text.empty : text.noBindings}</p>
              <Button asChild variant="outline">
                <Link to={BINDINGS_PATH}>
                  <Link2 aria-hidden />
                  {text.addBinding}
                </Link>
              </Button>
            </div>
          ) : null}
        </>
      )}
    </Card>
  );
}

function seenText(
  day: string | null,
  locale: string,
  text: ReturnType<typeof useDictionary>["dashboard"]["agents"],
): string {
  if (day === null) {
    return text.neverSeen;
  }
  const dayOf = (offset: number) => {
    const date = new Date();
    date.setDate(date.getDate() - offset);
    return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, "0")}-${String(date.getDate()).padStart(2, "0")}`;
  };
  if (day === dayOf(0)) {
    return text.today;
  }
  if (day === dayOf(1)) {
    return text.yesterday;
  }
  return text.lastSeen(dayText(day, locale, { month: "short", day: "numeric" }));
}
