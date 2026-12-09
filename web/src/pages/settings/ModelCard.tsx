import { type ReactNode, useState } from "react";
import { Segmented, TextField } from "../../components/controls";
import { fieldLook } from "../../components/field-look";
import {
  BinDoodle,
  DoneDoodle,
  InfoDoodle,
  KeyDoodle,
  LockDoodle,
  MissingDoodle,
  PulseDoodle,
  SpinnerDoodle,
  TickDoodle,
  WarningDoodle,
} from "../../components/doodles";
import { PaperCard, SketchButton, TextButton } from "../../components/pen";
import { Bubble, MoreMenu, Tip } from "../../components/popover";
import { copy } from "../../copy";
import type { components } from "../../api/schema";
import type { ModelForm, ModelRole, Problems } from "./draft";
import { problemAt } from "./problem-text";
import { type ProbeResult, useProbe } from "./queries";

const text = copy.settings.models;

type ModelSetting = components["schemas"]["ModelSetting"];

function failureOf(result: ProbeResult): string {
  switch (result.failure) {
    case "httpStatus":
      return text.failures.httpStatus(result.statusCode);
    case "wrongFormat":
      return text.failures.wrongFormat;
    case "network":
      return text.failures.network;
    case "timeout":
      return text.failures.timeout;
    default:
      return text.failures.notConfigured;
  }
}

const chip = "flex items-center gap-2 rounded-sketch border-pen px-3 py-1.5 text-sm";

/** The key, which the page never sees: set or not, from where, and what a save will do to it. */
function KeyField({
  saved,
  form,
  onChange,
}: {
  readonly saved: ModelSetting["apiKey"];
  readonly form: ModelForm;
  readonly onChange: (form: ModelForm) => void;
}) {
  const [typed, setTyped] = useState("");
  const keep = () => onChange({ ...form, key: { kind: "keep" } });

  let body: ReactNode;
  if (saved.source === "environment") {
    body = (
      <>
        <span className={`${chip} border-dashed border-pencil text-ink-soft`}>
          <LockDoodle />
          {text.keyFromEnvironment}
          <code className="text-[13px]">{saved.variable}</code>
        </span>
        <Tip text={text.keyEnvironmentWhy} name={text.key} />
      </>
    );
  } else if (form.key.kind === "clear") {
    body = (
      <>
        <span className={`${chip} border-amber-line bg-amber-wash text-amber-ink line-through`}>
          <KeyDoodle />
          {text.keyCleared}
        </span>
        <TextButton onClick={keep}>{text.undo}</TextButton>
      </>
    );
  } else if (saved.source === "configFile") {
    body = (
      <>
        <span
          className={`${chip} ${form.key.kind === "replace" ? "border-amber-line bg-amber-wash text-amber-ink" : "border-pencil bg-forest-wash text-forest-deep"}`}
        >
          <KeyDoodle />
          {form.key.kind === "replace" ? text.keyNew : text.keySet}
          {form.key.kind === "keep" && <span aria-hidden="true">••••••</span>}
        </span>
        <Bubble
          label={text.replaceKey}
          buttonClassName="cursor-pointer rounded-sketch border-pen border-ink-muted bg-sheet px-3 py-1 text-sm"
          className="w-72"
        >
          {(close) => (
            <form
              className="flex flex-col gap-3"
              onSubmit={(event) => {
                event.preventDefault();
                if (typed.trim() !== "") {
                  onChange({ ...form, key: { kind: "replace", value: typed } });
                }
                setTyped("");
                close();
              }}
            >
              <input
                type="password"
                autoComplete="off"
                aria-label={text.newKey}
                placeholder={text.newKey}
                value={typed}
                onChange={(event) => setTyped(event.currentTarget.value)}
                className={fieldLook(false)}
              />
              <div className="flex items-center gap-2">
                <TextButton
                  tone="danger"
                  onClick={() => {
                    onChange({ ...form, key: { kind: "clear" } });
                    close();
                  }}
                  className="mr-auto"
                >
                  {text.clearKey}
                </TextButton>
                <SketchButton type="submit" size="sm">
                  {text.done}
                </SketchButton>
              </div>
            </form>
          )}
        </Bubble>
        {form.key.kind === "replace" && <TextButton onClick={keep}>{text.undo}</TextButton>}
      </>
    );
  } else {
    body = (
      <input
        type="password"
        autoComplete="off"
        aria-label={text.key}
        placeholder={text.keyNone}
        value={form.key.kind === "replace" ? form.key.value : ""}
        onChange={(event) => onChange({ ...form, key: { kind: "replace", value: event.currentTarget.value } })}
        className={`${fieldLook(false)} flex-1`}
      />
    );
  }

  return (
    <div className="flex flex-col gap-1.5 text-sm text-ink-soft">
      <span>{text.key}</span>
      <div className="flex min-h-10.5 flex-wrap items-center gap-2.5">{body}</div>
    </div>
  );
}

/** Tries the model as the form has it; the answer stands until the form changes. */
function useModelTest(role: ModelRole, form: ModelForm, ready: boolean) {
  const probe = useProbe();
  const draft = {
    role,
    url: form.url.trim(),
    model: form.model.trim(),
    provider: form.provider,
    apiKey: form.key.kind === "replace" && form.key.value.trim() !== "" ? form.key.value.trim() : null,
    clearApiKey: form.key.kind === "clear",
  };
  const current = probe.variables !== undefined && JSON.stringify(probe.variables) === JSON.stringify(draft);
  const result = current ? probe.data : undefined;

  let answer: ReactNode = null;
  if (current && probe.isPending) {
    answer = (
      <span className="pen-enter flex items-center gap-2 text-sm text-ink-muted">
        <SpinnerDoodle />
        {text.testing}
      </span>
    );
  } else if (current && probe.isError) {
    answer = (
      <span className="pen-enter flex items-center gap-2 text-sm [overflow-wrap:anywhere] text-rust">
        <WarningDoodle size={16} />
        {copy.settings.serviceSaid(probe.error.message)}
      </span>
    );
  } else if (result?.outcome === "succeeded") {
    answer = (
      <span className="pen-enter flex items-center gap-2 text-sm text-forest">
        <TickDoodle drawn size={18} />
        {text.passed(result.elapsedMilliseconds ?? 0)}
      </span>
    );
  } else if (result) {
    answer = (
      <span className="pen-enter flex min-w-0 flex-col gap-1 text-sm text-rust">
        <span className="flex items-center gap-2">
          <WarningDoodle size={16} />
          {failureOf(result)}
        </span>
        {result.responseBody && (
          <code className="line-clamp-2 text-xs [overflow-wrap:anywhere] text-ink-muted">{result.responseBody}</code>
        )}
      </span>
    );
  }

  const canTest = ready && !(current && probe.isPending);
  const test = () => probe.mutate(draft);
  return {
    test,
    canTest,
    line: (
      <div className="flex min-h-10 flex-wrap items-center gap-3">
        <SketchButton
          variant="secondary"
          size="sm"
          disabled={!canTest}
          onClick={test}
          className="flex items-center gap-2"
        >
          <PulseDoodle className="text-forest" />
          {text.test}
        </SketchButton>
        <span aria-live="polite" className="contents">
          {answer}
        </span>
      </div>
    ),
  };
}

/** One model: where it answers, its name, its key, and a way to try it before saving. */
export function ModelCard({
  role,
  saved,
  form,
  problems,
  onChange,
}: {
  readonly role: ModelRole;
  readonly saved: ModelSetting;
  readonly form: ModelForm;
  readonly problems: Problems;
  readonly onChange: (form: ModelForm) => void;
}) {
  const configured = saved.url !== null && saved.model !== null;
  const urlProblem = problemAt(problems, `${role}.url`);
  const modelProblem = problemAt(problems, `${role}.model`);
  const filled = form.url.trim() !== "" && form.model.trim() !== "";
  const { test, canTest, line } = useModelTest(role, form, filled && !urlProblem && !modelProblem);
  const protocol = role === "embedding" ? "embedding" : form.provider;

  return (
    <PaperCard
      tone={configured ? "plain" : "warn"}
      fasten={role === "embedding" ? "tape-left" : "tape-right"}
      className="flex h-full flex-col [&>.pen-card-body]:flex [&>.pen-card-body]:flex-1 [&>.pen-card-body]:flex-col"
    >
      <div className="flex items-center gap-2.5">
        <Tip text={configured ? text.configured : text.notConfigured}>
          {configured ? <DoneDoodle /> : <MissingDoodle className="pen-sway text-amber" />}
        </Tip>
        <h3 className="m-0 text-lg font-semibold">{text.roles[role]}</h3>
        <Tip text={text.about[role]} name={text.roles[role]} />
        <span className="ml-auto">
          <MoreMenu
            label={copy.settings.more}
            items={[
              {
                label: text.test,
                icon: <PulseDoodle className="text-forest" />,
                onSelect: test,
                disabled: !canTest,
              },
              {
                label: text.clear,
                icon: <BinDoodle />,
                tone: "danger",
                onSelect: () => onChange({ ...form, url: "", model: "", key: { kind: "keep" } }),
              },
            ]}
          />
        </span>
      </div>
      <div className="mt-4.5 flex flex-1 flex-col gap-3.5">
        {role === "decision" && (
          <Segmented
            label={text.provider}
            value={form.provider}
            options={[
              { value: "generic", label: text.providers.generic },
              { value: "cloudflare", label: text.providers.cloudflare },
            ]}
            onChange={(provider) => onChange({ ...form, provider })}
          />
        )}
        {protocol === "cloudflare" && (
          <p className="pen-enter m-0 flex items-start gap-2 text-[13px] text-amber-ink">
            <InfoDoodle size={16} className="mt-0.5 flex-none text-amber" />
            {text.thresholdCheck}
          </p>
        )}
        <TextField
          label={text.url}
          value={form.url}
          placeholder={text.urlHint[protocol]}
          inputMode="url"
          spellCheck={false}
          problem={urlProblem}
          onChange={(event) => onChange({ ...form, url: event.currentTarget.value })}
        />
        <TextField
          label={text.model}
          value={form.model}
          placeholder={text.modelHint[protocol]}
          spellCheck={false}
          problem={modelProblem}
          onChange={(event) => onChange({ ...form, model: event.currentTarget.value })}
        />
        <KeyField saved={saved.apiKey} form={form} onChange={onChange} />
        <div className="mt-auto pt-1">{line}</div>
      </div>
    </PaperCard>
  );
}
