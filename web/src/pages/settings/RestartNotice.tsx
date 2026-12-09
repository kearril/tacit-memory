import { AnimatePresence, motion } from "motion/react";
import type { ReactNode } from "react";
import { useStatus } from "../../api/queries";
import { DoneDoodle, ErrorDoodle, RestartDoodle, SpinnerDoodle, WarningDoodle } from "../../components/doodles";
import { PaperCard, SketchButton } from "../../components/pen";
import { type Tone, titleInk } from "../../components/tone";
import { copy } from "../../copy";
import { useRestart } from "./queries";

const text = copy.settings.restart;

const detailInk: Record<Tone, string> = {
  plain: "text-ink-muted",
  warn: "text-amber-ink/85",
  danger: "text-rust/85",
  ok: "text-forest-deep/85",
};

function Notice({
  tone,
  icon,
  title,
  detail,
  action,
}: {
  readonly tone: Tone;
  readonly icon: ReactNode;
  readonly title: string;
  readonly detail: ReactNode;
  readonly action?: ReactNode;
}) {
  return (
    <PaperCard tone={tone} fasten="pin">
      <div role="status" className="flex flex-wrap items-center gap-x-4 gap-y-3">
        {icon}
        <div className="min-w-56 flex-1">
          <p className={`m-0 font-medium ${titleInk[tone]}`}>{title}</p>
          <p className={`m-0 mt-0.5 text-sm [overflow-wrap:anywhere] whitespace-pre-line ${detailInk[tone]}`}>
            {detail}
          </p>
        </div>
        {action}
      </div>
    </PaperCard>
  );
}

/**
 * Settings that wait for a restart, from the service's own status, so a hand edit of config.yaml shows here too: the
 * button restarts it, and the notice follows it down and back up.
 */
export function RestartNotice() {
  const status = useStatus().data;
  const { state, busy, restart, error } = useRestart();

  let notice: { readonly key: string; readonly node: ReactNode } | null = null;
  if (state.kind === "done" && !status?.restartNeeded && !status?.restartProblem) {
    notice = {
      key: "done",
      node: <Notice tone="ok" icon={<DoneDoodle drawn size={28} />} title={text.done} detail={text.doneWhy} />,
    };
  } else if (state.kind === "restarting") {
    notice = {
      key: "restarting",
      node: (
        <Notice tone="plain" icon={<SpinnerDoodle size={26} />} title={text.restarting} detail={text.restartingWhy} />
      ),
    };
  } else if (state.kind === "late") {
    notice = {
      key: "late",
      node: (
        <Notice
          tone="danger"
          icon={<WarningDoodle size={28} />}
          title={text.late}
          detail={error ? text.refused(error.message) : text.lateWhy}
          action={
            <SketchButton disabled={busy} onClick={restart}>
              {text.again}
            </SketchButton>
          }
        />
      ),
    };
  } else if (status?.restartProblem) {
    notice = {
      key: "failed",
      node: (
        <Notice
          tone="danger"
          icon={<ErrorDoodle size={28} />}
          title={text.failed}
          detail={error ? text.refused(error.message) : copy.settings.serviceSaid(status.restartProblem)}
          action={
            <SketchButton disabled={busy} onClick={restart}>
              {text.again}
            </SketchButton>
          }
        />
      ),
    };
  } else if (status?.restartNeeded) {
    notice = {
      key: "pending",
      node: (
        <Notice
          tone="warn"
          icon={<RestartDoodle className="pen-sway text-amber" />}
          title={text.pending}
          detail={error ? text.refused(error.message) : text.pendingWhy}
          action={
            <SketchButton disabled={busy} onClick={restart}>
              {text.now}
            </SketchButton>
          }
        />
      ),
    };
  }

  return (
    <AnimatePresence mode="wait" initial={false}>
      {notice && (
        <motion.div
          key={notice.key}
          initial={{ opacity: 0, y: -12, rotate: -1.2 }}
          animate={{ opacity: 1, y: 0, rotate: 0 }}
          exit={{ opacity: 0, y: -8 }}
          transition={{ type: "spring", stiffness: 380, damping: 26 }}
          className="mt-8"
        >
          {notice.node}
        </motion.div>
      )}
    </AnimatePresence>
  );
}
