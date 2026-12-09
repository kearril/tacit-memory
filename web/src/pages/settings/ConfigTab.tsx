import { AnimatePresence, motion } from "motion/react";
import { type ReactNode, useState } from "react";
import type { components } from "../../api/schema";
import { fieldLook } from "../../components/field-look";
import { FieldProblem, Slider, Stepper, Switch, TextField } from "../../components/controls";
import {
  ChevronDoodle,
  ClockDoodle,
  CrossDoodle,
  InfoDoodle,
  LockDoodle,
  PullDoodle,
  ArchiveDoodle,
  ScreenDoodle,
  WaveDoodle,
} from "../../components/doodles";
import { IconButton, PaperCard, PathText, TextButton } from "../../components/pen";
import { Tip } from "../../components/popover";
import { copy } from "../../copy";
import { ClientsSection } from "./ClientsSection";
import { isHostName, type MinutesKey, type Problems, type SettingsDocument, type SettingsForm, TOP_K } from "./draft";
import { ModelCard } from "./ModelCard";
import { problemAt } from "./problem-text";
import { SectionHeading } from "./SectionHeading";

const text = copy.settings;

type TacitStatus = components["schemas"]["TacitStatus"];

type Edit = (form: SettingsForm) => void;

/** A way back to the default, shown beside a setting while it differs from it. */
function ResetLink({
  shown,
  value,
  onReset,
}: {
  readonly shown: boolean;
  readonly value: string;
  readonly onReset: () => void;
}) {
  return shown ? (
    <TextButton onClick={onReset} className="pen-enter text-[13px]">
      {text.resetTo(value)}
    </TextButton>
  ) : null;
}

/** A setting only config.yaml can change, shown with a lock. */
function Fixed({
  label,
  icon,
  children,
}: {
  readonly label: string;
  readonly icon?: ReactNode;
  readonly children: ReactNode;
}) {
  return (
    <div className="flex min-w-0 flex-col gap-1.5 text-sm text-ink-soft">
      {label}
      <div className="flex min-h-10.5 min-w-0 items-center gap-2.5 text-[15px] text-ink">
        {icon}
        <span className="min-w-0 truncate">{children}</span>
        <Tip text={text.readOnly} name={label} className="text-pencil">
          <LockDoodle />
        </Tip>
      </div>
    </div>
  );
}

function ModelsSection({
  document,
  form,
  problems,
  onChange,
}: {
  readonly document: SettingsDocument;
  readonly form: SettingsForm;
  readonly problems: Problems;
  readonly onChange: Edit;
}) {
  const missing = document.embedding.url === null || document.decision.url === null;
  return (
    <section aria-labelledby="settings-models">
      <SectionHeading
        id="settings-models"
        aside={
          missing && (
            <span className="pen-enter flex items-center gap-1.5 text-sm text-amber-ink">
              <WaveDoodle className="pen-sway text-amber" />
              {text.models.missing}
            </span>
          )
        }
      >
        {text.models.heading}
      </SectionHeading>
      <div className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,24rem),1fr))] gap-7">
        {(["embedding", "decision"] as const).map((role) => (
          <ModelCard
            key={role}
            role={role}
            saved={document[role]}
            form={form[role]}
            problems={problems}
            onChange={(model) => onChange({ ...form, [role]: model })}
          />
        ))}
      </div>
    </section>
  );
}

function HostsField({
  hosts,
  problem,
  onChange,
}: {
  readonly hosts: readonly string[];
  readonly problem: string | null;
  readonly onChange: (hosts: readonly string[]) => void;
}) {
  const [typed, setTyped] = useState("");
  const name = typed.trim().toLowerCase();
  const typedProblem =
    name === "" ? null : !isHostName(name) ? text.problems.host : hosts.includes(name) ? text.problems.hostTaken : null;
  const add = () => {
    if (name !== "" && !typedProblem) {
      onChange([...hosts, name]);
      setTyped("");
    }
  };
  return (
    <div className="flex min-w-0 flex-col gap-1.5 text-sm text-ink-soft">
      <span className="flex items-center gap-1.5">
        {text.host.hosts}
        <Tip text={text.host.hostsAbout} name={text.host.hosts} />
      </span>
      <ul className="m-0 flex list-none flex-wrap items-center gap-2 p-0">
        <AnimatePresence initial={false}>
          {hosts.map((host) => (
            <motion.li
              key={host}
              layout
              initial={{ opacity: 0, scale: 0.85 }}
              animate={{ opacity: 1, scale: 1 }}
              exit={{ opacity: 0, scale: 0.85 }}
              className="flex items-center gap-1 rounded-sketch border-pen border-pencil bg-sheet py-0.5 pr-1 pl-3 text-sm text-ink"
            >
              {host}
              <IconButton
                size="sm"
                label={text.host.removeHost(host)}
                onClick={() => onChange(hosts.filter((item) => item !== host))}
                className="text-ink-muted"
              >
                <CrossDoodle size={10} />
              </IconButton>
            </motion.li>
          ))}
        </AnimatePresence>
        <li className="flex items-center gap-2">
          <input
            value={typed}
            aria-label={text.host.hosts}
            placeholder={text.host.hostHint}
            spellCheck={false}
            aria-invalid={typedProblem ? true : undefined}
            aria-describedby={(typedProblem ?? problem) ? "settings-hosts-problem" : undefined}
            onChange={(event) => setTyped(event.currentTarget.value)}
            onKeyDown={(event) => {
              if (event.key === "Enter") {
                event.preventDefault();
                add();
              }
            }}
            className={`${fieldLook(Boolean(typedProblem))} min-h-9 w-48`}
          />
          <button
            type="button"
            disabled={name === "" || Boolean(typedProblem)}
            onClick={add}
            className="cursor-pointer rounded-sketch border-[1.5px] border-dashed border-pencil px-3 py-1 text-sm text-forest disabled:cursor-default disabled:opacity-50"
          >
            {text.host.addHost}
          </button>
        </li>
      </ul>
      {(typedProblem ?? problem) && <FieldProblem id="settings-hosts-problem">{typedProblem ?? problem}</FieldProblem>}
    </div>
  );
}

function HostSection({
  document,
  form,
  problems,
  onChange,
}: {
  readonly document: SettingsDocument;
  readonly form: SettingsForm;
  readonly problems: Problems;
  readonly onChange: Edit;
}) {
  return (
    <section aria-labelledby="settings-host">
      <SectionHeading id="settings-host">{text.host.heading}</SectionHeading>
      <PaperCard fasten="tape-left">
        <div className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,20rem),1fr))] gap-x-9 gap-y-5">
          <Fixed label={text.host.machine} icon={<ScreenDoodle className="flex-none text-forest" />}>
            {document.machineName.value}
          </Fixed>
          <TextField
            label={text.host.description}
            value={form.description}
            placeholder={text.host.descriptionHint}
            problem={problemAt(problems, "description")}
            onChange={(event) => onChange({ ...form, description: event.currentTarget.value })}
          />
          <Fixed label={text.host.port}>
            <span className="font-mono">{document.port.value}</span>
          </Fixed>
          <HostsField
            hosts={form.allowedHosts}
            problem={problemAt(problems, "allowedHosts")}
            onChange={(allowedHosts) => onChange({ ...form, allowedHosts })}
          />
        </div>
      </PaperCard>
    </section>
  );
}

function MinutesRow({
  icon,
  label,
  about,
  field,
  switchable,
  document,
  form,
  problems,
  onChange,
}: {
  readonly icon: ReactNode;
  readonly label: string;
  readonly about?: string;
  readonly field: MinutesKey;
  readonly switchable: boolean;
  readonly document: SettingsDocument;
  readonly form: SettingsForm;
  readonly problems: Problems;
  readonly onChange: Edit;
}) {
  const setting = document[field];
  const on = !switchable || form[field].trim() !== "0";
  const problem = problemAt(problems, field);
  const set = (value: string) => onChange({ ...form, [field]: value });
  // Switched back on, a timer runs as often as config.yaml had it, or as often as by default.
  const turnOn = () => set(String(setting.value > 0 ? setting.value : setting.default));
  return (
    <div className="flex flex-col gap-1.5 border-b border-dashed border-dot py-3.5 last:border-b-0">
      <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
        <span
          className={`flex-none transition-opacity motion-reduce:transition-none ${on ? "text-ink-soft" : "text-pencil opacity-60"}`}
        >
          {icon}
        </span>
        <span className="text-base">{label}</span>
        {about && <Tip text={about} name={label} />}
        <div className="ml-auto flex items-center gap-3.5">
          <ResetLink
            shown={on && Number(form[field]) !== setting.default}
            value={String(setting.default)}
            onReset={() => set(String(setting.default))}
          />
          <AnimatePresence initial={false} mode="popLayout">
            {on ? (
              <motion.label
                key="on"
                initial={{ opacity: 0, x: 8 }}
                animate={{ opacity: 1, x: 0 }}
                exit={{ opacity: 0, x: 8 }}
                className="flex items-center gap-2 text-[15px] text-ink-soft"
              >
                {switchable && text.capture.every}
                <input
                  value={form[field]}
                  inputMode="numeric"
                  aria-label={text.capture.minutesOf(label)}
                  aria-invalid={problem ? true : undefined}
                  aria-describedby={problem ? `settings-${field}-problem` : undefined}
                  onChange={(event) => set(event.currentTarget.value)}
                  className={`${fieldLook(Boolean(problem))} min-h-9 w-16 text-center`}
                />
                {text.capture.minutes}
              </motion.label>
            ) : (
              <motion.span
                key="off"
                initial={{ opacity: 0, x: 8 }}
                animate={{ opacity: 1, x: 0 }}
                exit={{ opacity: 0, x: 8 }}
                className="text-[15px] text-ink-muted"
              >
                {text.capture.off}
              </motion.span>
            )}
          </AnimatePresence>
          {switchable && <Switch checked={on} label={label} onChange={(next) => (next ? turnOn() : set("0"))} />}
        </div>
      </div>
      {problem && (
        <span className="self-end">
          <FieldProblem id={`settings-${field}-problem`}>{problem}</FieldProblem>
        </span>
      )}
    </div>
  );
}

function CaptureSection(props: {
  readonly document: SettingsDocument;
  readonly form: SettingsForm;
  readonly problems: Problems;
  readonly onChange: Edit;
}) {
  const t = text.capture;
  return (
    <section aria-labelledby="settings-capture">
      <SectionHeading id="settings-capture">{t.heading}</SectionHeading>
      <PaperCard fasten="tape-right" className="py-2!">
        <MinutesRow {...props} field="scanMinutes" switchable label={t.scan} icon={<ArchiveDoodle />} />
        <MinutesRow
          {...props}
          field="idleMinutes"
          switchable={false}
          label={t.idle}
          about={t.idleAbout}
          icon={<ClockDoodle />}
        />
        <MinutesRow
          {...props}
          field="pullMinutes"
          switchable
          label={t.pull}
          about={t.pullAbout}
          icon={<PullDoodle />}
        />
      </PaperCard>
    </section>
  );
}

function AdvancedSection({
  document,
  form,
  onChange,
}: {
  readonly document: SettingsDocument;
  readonly form: SettingsForm;
  readonly onChange: Edit;
}) {
  const t = text.advanced;
  const [open, setOpen] = useState(false);
  const topKDefault = document.topK.default;
  const abstainDefault = document.abstainThreshold.default;
  return (
    <section aria-labelledby="settings-advanced">
      <button
        type="button"
        aria-expanded={open}
        aria-controls="settings-advanced-body"
        onClick={() => setOpen(!open)}
        className="flex cursor-pointer items-center gap-2.5"
      >
        <h2 id="settings-advanced" className="m-0 font-serif text-2xl font-semibold">
          {t.heading}
        </h2>
        <ChevronDoodle
          className={`text-ink-muted transition-transform duration-300 motion-reduce:transition-none ${open ? "rotate-180" : ""}`}
        />
      </button>
      <AnimatePresence initial={false}>
        {open && (
          <motion.div
            id="settings-advanced-body"
            initial={{ opacity: 0, height: 0 }}
            animate={{ opacity: 1, height: "auto" }}
            exit={{ opacity: 0, height: 0 }}
            transition={{ duration: 0.28, ease: "easeOut" }}
            className="overflow-hidden px-1 pt-5 pb-2"
          >
            <PaperCard>
              <div className="flex flex-col gap-7">
                <div className="flex flex-wrap items-center gap-4">
                  <span className="text-base">{t.topK}</span>
                  <span className="ml-auto flex items-center gap-3.5">
                    <ResetLink
                      shown={form.topK !== topKDefault}
                      value={String(topKDefault)}
                      onReset={() => onChange({ ...form, topK: topKDefault })}
                    />
                    <Stepper
                      value={form.topK}
                      min={TOP_K.min}
                      max={TOP_K.max}
                      label={t.topK}
                      less={t.fewer}
                      more={t.more}
                      onChange={(topK) => onChange({ ...form, topK })}
                    />
                  </span>
                </div>
                <div className="flex flex-col gap-2.5">
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="text-base">{t.abstain}</span>
                    <Tip text={t.abstainAbout} name={t.abstain} />
                    <span className="ml-auto flex items-center gap-3.5">
                      <ResetLink
                        shown={form.abstainThreshold !== abstainDefault}
                        value={abstainDefault.toFixed(2)}
                        onReset={() => onChange({ ...form, abstainThreshold: abstainDefault })}
                      />
                      <span className="text-[17px] font-semibold tabular-nums">{form.abstainThreshold.toFixed(2)}</span>
                    </span>
                  </div>
                  <Slider
                    value={form.abstainThreshold}
                    label={t.abstain}
                    low={t.abstainLow}
                    high={t.abstainHigh}
                    mark={{ value: abstainDefault, label: t.abstainDefault }}
                    onChange={(abstainThreshold) => onChange({ ...form, abstainThreshold })}
                  />
                  <p className="m-0 flex items-start gap-2 text-[13px] text-ink-muted">
                    <InfoDoodle size={16} className="mt-0.5 flex-none text-pencil" />
                    {t.abstainCalibrated(abstainDefault.toFixed(2))}
                  </p>
                </div>
              </div>
            </PaperCard>
          </motion.div>
        )}
      </AnimatePresence>
    </section>
  );
}

function PathsSection({ document }: { readonly document: SettingsDocument }) {
  const t = text.paths;
  return (
    <section aria-labelledby="settings-paths">
      <h2 id="settings-paths" className="m-0 mb-3 font-serif text-xl font-semibold text-ink-soft">
        {t.heading}
      </h2>
      <dl className="m-0 grid grid-cols-[auto_1fr] items-center gap-x-4 gap-y-2 text-ink-soft">
        {(
          [
            [t.memory, document.memoryPath.value],
            [t.raw, document.rawPath.value],
          ] as const
        ).map(([label, path]) => (
          <div key={label} className="contents">
            <dt className="flex items-center gap-2">
              <Tip text={text.readOnly} name={label} className="text-pencil">
                <LockDoodle />
              </Tip>
              {label}
            </dt>
            <dd className="m-0 flex min-w-0">
              <PathText path={path ?? ""} />
            </dd>
          </div>
        ))}
      </dl>
    </section>
  );
}

/** The settings config.yaml holds, in the order they matter: without the models nothing else works. */
export function ConfigTab({
  document,
  form,
  problems,
  status,
  onChange,
}: {
  readonly document: SettingsDocument;
  readonly form: SettingsForm;
  readonly problems: Problems;
  readonly status: TacitStatus | undefined;
  readonly onChange: Edit;
}) {
  return (
    <div className="pen-enter mt-10 flex flex-col gap-12">
      <ModelsSection document={document} form={form} problems={problems} onChange={onChange} />
      <ClientsSection
        clients={form.clients}
        saved={(document.clients.value ?? []).map((client) => client.name)}
        presets={document.presets}
        running={status?.clients}
        problems={problems}
        onChange={(clients) => onChange({ ...form, clients })}
      />
      <HostSection document={document} form={form} problems={problems} onChange={onChange} />
      <CaptureSection document={document} form={form} problems={problems} onChange={onChange} />
      <AdvancedSection document={document} form={form} onChange={onChange} />
      <PathsSection document={document} />
    </div>
  );
}
