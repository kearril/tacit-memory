import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useEffect, useState } from "react";
import { api, call } from "../../api/client";
import { useStatus } from "../../api/queries";
import { CopyDoodle, LinkDoodle, SpinnerDoodle, TickDoodle, WarningDoodle, WaveDoodle } from "../../components/doodles";
import { IconButton, PaperCard, PathText, SketchButton } from "../../components/pen";
import { copy } from "../../copy";
import { copyText } from "../../lib/clipboard";
import { PROJECT_URL } from "../../lib/routes";
import { isNewer } from "../../lib/today";

const text = copy.settings.about;

function UpdateCheck({ version }: { readonly version: string }) {
  const queries = useQueryClient();
  const check = useMutation({
    mutationFn: () => call(api.GET("/api/update-check", { params: { query: { refresh: true } } })),
    onSuccess: (release) => queries.setQueryData(["update-check"], release),
  });
  return (
    <div aria-live="polite" className="flex min-h-10 flex-wrap items-center gap-3">
      {check.isIdle && (
        <SketchButton variant="secondary" size="sm" onClick={() => check.mutate()}>
          {text.check}
        </SketchButton>
      )}
      {check.isPending && (
        <span className="flex items-center gap-2 text-sm text-ink-muted">
          <SpinnerDoodle />
          {text.checking}
        </span>
      )}
      {check.isError && (
        <span className="text-sm [overflow-wrap:anywhere] text-amber-ink">{text.checkFailed(check.error.message)}</span>
      )}
      {check.isSuccess &&
        (isNewer(check.data.latestVersion, version) ? (
          <span className="pen-enter flex items-center gap-2 text-sm text-amber-ink">
            <WaveDoodle />
            {text.newer(check.data.latestVersion)}
            <a href={check.data.releaseUrl} target="_blank" rel="noreferrer">
              {text.release}
            </a>
          </span>
        ) : (
          <span className="pen-enter flex items-center gap-2 text-sm text-forest">
            <TickDoodle drawn size={18} />
            {text.latest}
          </span>
        ))}
    </div>
  );
}

function PathLine({ label, path }: { readonly label: string; readonly path: string }) {
  const [copied, setCopied] = useState<"no" | "yes" | "refused">("no");
  useEffect(() => {
    if (copied === "no") {
      return;
    }
    const timer = setTimeout(() => setCopied("no"), copied === "yes" ? 1400 : 4000);
    return () => clearTimeout(timer);
  }, [copied]);

  return (
    <li className="flex items-center gap-3 rounded-lg px-2 py-1.5 transition-colors hover:bg-paper motion-reduce:transition-none">
      <span className="w-18 flex-none text-sm text-ink-soft">{label}</span>
      <PathText path={path} className="flex-1" />
      <IconButton
        label={{ no: text.copy(label), yes: text.copied, refused: text.copyFailed }[copied]}
        title={copied === "refused" ? text.copyFailed : undefined}
        onClick={() =>
          void copyText(path).then(
            () => setCopied("yes"),
            () => setCopied("refused"),
          )
        }
        ink="muted"
      >
        {{ no: <CopyDoodle />, yes: <TickDoodle drawn size={16} />, refused: <WarningDoodle size={16} /> }[copied]}
      </IconButton>
    </li>
  );
}

/** What is running and where its files are. */
export function AboutTab() {
  const status = useStatus().data;
  return (
    <div className="pen-enter mt-10 grid grid-cols-[repeat(auto-fit,minmax(min(100%,22rem),1fr))] gap-7">
      <PaperCard
        fasten="tape-left"
        className="flex h-full flex-col [&>.pen-card-body]:flex [&>.pen-card-body]:flex-1 [&>.pen-card-body]:flex-col"
      >
        <h2 className="m-0 font-serif text-[22px] font-semibold">{copy.brand}</h2>
        <p className="m-0 mt-2 mb-3 flex items-center gap-2 text-ink-soft">
          {text.version}
          <span className="font-mono text-[15px] text-ink">{status?.version ?? "…"}</span>
        </p>
        {status && <UpdateCheck version={status.version} />}
        <a
          href={PROJECT_URL}
          target="_blank"
          rel="noreferrer"
          className="mt-auto inline-flex items-center gap-2 self-start pt-5 text-[15px]"
        >
          <LinkDoodle />
          {text.project}
        </a>
      </PaperCard>
      {status && (
        <PaperCard fasten="clip" className="h-full">
          <h2 className="m-0 mb-3 font-serif text-[17px] font-semibold">{text.files}</h2>
          <ul className="m-0 flex list-none flex-col gap-1 p-0">
            <PathLine label={text.home} path={status.files.home} />
            <PathLine label={text.config} path={status.files.config} />
            <PathLine label={text.logs} path={status.files.logs} />
          </ul>
        </PaperCard>
      )}
    </div>
  );
}
