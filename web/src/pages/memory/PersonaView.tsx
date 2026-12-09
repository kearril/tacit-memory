import { useState } from "react";
import { ApiError } from "../../api/client";
import { ChevronDoodle, ScreenDoodle, TeacupDoodle } from "../../components/doodles";
import { CardHeading, EmptyState, PaperCard } from "../../components/pen";
import { Prose } from "../../components/prose";
import { copy } from "../../copy";
import { type Domain, parsePersona, type PersonaPart, type Rule, type Scope } from "../../lib/memory";
import { Loaded, Unfold } from "./layout";
import { titlesOf, usePages, usePersona } from "./queries";

const text = copy.memory.persona;

/** Where a rule holds, as small pencilled labels: each AND clause one label, its OR choices joined by "or". */
function ScopeLabels({ scope }: { readonly scope: Scope }) {
  return (
    <span
      className="inline-flex flex-wrap items-center gap-1 align-middle text-[12.5px] text-ink-muted"
      aria-label={text.onlyOn}
    >
      <ScreenDoodle size={13} className="text-ink-muted" />
      <span>{text.onlyOnShort}</span>
      {scope.map((clause) => (
        <span
          key={clause.join("|")}
          className="rounded-sketch-soft border border-dashed border-pencil px-1.5 font-mono text-[11.5px] leading-normal text-ink-muted"
        >
          {clause.join(text.or)}
        </span>
      ))}
    </span>
  );
}

const marks: Record<string, string> = {
  must: "bg-rust",
  defaults: "bg-forest",
  capabilities: "bg-amber",
};

function RuleList({
  part,
  pages,
  compact = false,
}: {
  readonly part: PersonaPart;
  readonly pages: ReadonlyMap<string, string> | undefined;
  readonly compact?: boolean;
}) {
  if (part.rules.length === 0) {
    return <p className="m-0 text-sm text-ink-muted">{text.emptyPart}</p>;
  }
  const mark = marks[part.name.toLowerCase()] ?? "bg-pencil";
  if (compact) {
    return (
      <ul className="m-0 flex list-none flex-col p-0">
        {part.rules.map((rule: Rule, i) => (
          <li
            key={i}
            className="relative border-b border-dashed border-pencil-soft/80 py-2.5 pl-3.5 last:border-b-0 last:pb-0"
          >
            <span
              aria-hidden="true"
              className={`absolute top-3.5 bottom-3 left-0 w-[2.5px] rounded-full opacity-80 ${mark}`}
            />
            {rule.scope && (
              <div className="mb-1">
                <ScopeLabels scope={rule.scope} />
              </div>
            )}
            <Prose text={rule.text} pages={pages} className="text-[14.5px]! leading-[1.7]!" />
          </li>
        ))}
      </ul>
    );
  }
  return (
    <ul className="m-0 flex list-none flex-col gap-3 p-0">
      {part.rules.map((rule: Rule, i) => (
        // Each rule a slip of its own, a stroke of the part's colour down its margin.
        <li
          key={i}
          className="relative rounded-sketch-soft border-pen border-pencil-soft bg-paper/70 py-3 pr-4 pl-5 transition-colors duration-200 hover:border-pencil hover:bg-paper motion-reduce:transition-none"
        >
          <span
            aria-hidden="true"
            className={`absolute top-3.5 bottom-3.5 left-2 w-[3px] rounded-full opacity-80 ${mark}`}
          />
          {rule.scope && (
            <div className="mb-1.5">
              <ScopeLabels scope={rule.scope} />
            </div>
          )}
          <Prose text={rule.text} pages={pages} className="text-[15px]! leading-[1.75]!" />
        </li>
      ))}
    </ul>
  );
}

/** About me, written out by hand across ruled lines: the one place the page speaks in a person's voice. */
function AboutMe({ part }: { readonly part: PersonaPart }) {
  return (
    <section aria-labelledby="persona-about" className="relative">
      <h2 id="persona-about" className="m-0 flex items-baseline gap-3">
        <span className="font-serif text-lg font-semibold text-ink">{part.name}</span>
        <span className="text-sm font-normal text-ink-muted">{text.parts[part.name]}</span>
      </h2>
      {part.rules.length === 0 ? (
        <p className="mt-4 mb-0 text-sm text-ink-muted">{text.emptyPart}</p>
      ) : (
        <ul className="pen-ruled mt-3 mb-0 list-none p-0 font-hand text-[26px] leading-[52px] text-ink desk:text-[30px]">
          {part.rules.map((rule, i) => (
            <li
              key={i}
              className="pen-enter [overflow-wrap:anywhere]"
              style={{ animationDelay: `${0.12 + i * 0.08}s` }}
            >
              {rule.text}
              {rule.scope && (
                <span className="ml-2 font-sans text-base">
                  <ScopeLabels scope={rule.scope} />
                </span>
              )}
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

const cardOf: Record<string, { fasten: "tape" | "tape-left" | "tape-right" | "clip" | "pin"; lined: boolean }> = {
  must: { fasten: "pin", lined: true },
  defaults: { fasten: "tape-left", lined: false },
  capabilities: { fasten: "clip", lined: false },
};

function PartCard({
  part,
  pages,
  className = "",
}: {
  readonly part: PersonaPart;
  readonly pages: ReadonlyMap<string, string> | undefined;
  readonly className?: string;
}) {
  const look = cardOf[part.name.toLowerCase()] ?? { fasten: "tape-right" as const, lined: false };
  const hint = text.parts[part.name];
  return (
    <PaperCard fasten={look.fasten} lined={look.lined} className={`${look.lined ? "pl-9!" : ""} ${className}`}>
      <CardHeading>{part.name}</CardHeading>
      {hint && <p className="-mt-1.5 mb-4 text-[13px] text-ink-muted">{hint}</p>}
      <RuleList part={part} pages={pages} />
    </PaperCard>
  );
}

/** A domain as an index card: its name and when it applies; opened, the rules it holds. */
function DomainCard({
  domain,
  index,
  pages,
}: {
  readonly domain: Domain;
  readonly index: number;
  readonly pages: ReadonlyMap<string, string> | undefined;
}) {
  const [open, setOpen] = useState(false);
  const count = domain.parts.reduce((sum, part) => sum + part.rules.length, 0);
  const tilt = ["rotate-[-0.6deg]", "rotate-[0.5deg]", "rotate-[-0.2deg]"][index % 3];
  return (
    <li
      className={`pen-enter rounded-sketch-soft border-pen border-pencil bg-sheet shadow-[2px_3px_0_var(--color-pencil-soft)] transition-[rotate,translate,box-shadow] duration-300 hover:-translate-y-0.5 hover:rotate-0 hover:shadow-[4px_6px_0_var(--color-pencil-soft)] motion-reduce:transition-none motion-reduce:hover:translate-y-0 ${open ? "rotate-0 shadow-[3px_5px_0_var(--color-pencil-soft)]" : tilt}`}
      style={{ animationDelay: `${0.1 + Math.min(index, 8) * 0.05}s` }}
    >
      {/* The red line every index card has under its title. */}
      <button
        type="button"
        aria-expanded={open}
        onClick={() => setOpen(!open)}
        className="flex w-full cursor-pointer flex-col gap-1 border-0 border-b border-solid border-b-rust-line/50 bg-transparent px-4 pt-3 pb-2.5 text-left"
      >
        <span className="flex w-full items-center gap-2.5">
          <span className="min-w-0 flex-1 font-serif text-base font-semibold [overflow-wrap:anywhere] text-ink">
            {domain.name}
          </span>
          <span className="text-[13px] text-ink-muted">{text.rules(count)}</span>
          <ChevronDoodle
            className={`text-ink-muted transition-transform duration-200 motion-reduce:transition-none ${open ? "rotate-180" : ""}`}
          />
        </span>
        {domain.trigger && (
          <span className="text-sm leading-snug text-ink-soft">
            <span className="mr-1.5 font-mono text-[11.5px] text-ink-muted">{text.trigger}</span>
            {domain.trigger}
          </span>
        )}
      </button>
      <Unfold open={open}>
        <div className="flex flex-col gap-4 px-4 pt-3 pb-4">
          {domain.parts.map((part) => (
            <div key={part.name}>
              <p className="m-0 mb-1 flex items-center gap-2 text-xs font-semibold tracking-wide text-ink-muted">
                <span>{part.name}</span>
                <span aria-hidden="true" className="h-px flex-1 bg-pencil-soft/70" />
              </p>
              <RuleList part={part} pages={pages} compact />
            </div>
          ))}
        </div>
      </Unfold>
    </li>
  );
}

function count(parts: readonly PersonaPart[], name: string) {
  return parts.find((part) => part.name.toLowerCase() === name)?.rules.length ?? 0;
}

/** The persona: what every agent reads first, with the domain rules an agent looks up when a situation calls for them. */
export function PersonaView() {
  const persona = usePersona();
  const pages = usePages();
  const known = pages.data ? titlesOf(pages.data.pages) : undefined;
  if (persona.error instanceof ApiError && persona.error.status === 404) {
    return <EmptyState picture={<TeacupDoodle />} message={text.missing} />;
  }
  return (
    <Loaded query={persona}>
      {(reply) => {
        const { parts, domains } = parsePersona(reply.text);
        const about = parts.find((part) => part.name.toLowerCase() === "about me");
        const rest = parts.filter((part) => part !== about);
        if (parts.every((part) => part.rules.length === 0) && domains.length === 0) {
          return <EmptyState picture={<TeacupDoodle />} message={text.empty} />;
        }
        return (
          <div className="mt-8 grid items-start gap-x-14 gap-y-12 xl:grid-cols-[minmax(0,1fr)_22rem]">
            <div className="flex min-w-0 flex-col gap-11">
              <div>
                <p className="m-0 text-[15px] text-ink-soft">{text.lead}</p>
                <p className="mt-1 mb-0 text-[13px] text-ink-muted">
                  {text.counts(count(parts, "must"), count(parts, "defaults"), domains.length)}
                </p>
              </div>
              {about && <AboutMe part={about} />}
              <div className="grid items-start gap-x-8 gap-y-10 desk:grid-cols-2">
                {rest.map((part) => (
                  <PartCard
                    key={part.name}
                    part={part}
                    pages={known}
                    className={part.name.toLowerCase() === "must" ? "desk:col-span-2" : ""}
                  />
                ))}
              </div>
            </div>
            {domains.length > 0 && (
              <section aria-labelledby="persona-domains" className="xl:sticky xl:top-4">
                <h2
                  id="persona-domains"
                  className="m-0 flex items-center gap-2 font-serif text-lg font-semibold text-ink"
                >
                  <span aria-hidden="true" className="size-2 flex-none rounded-full bg-forest" />
                  {text.domains}
                </h2>
                <p className="mt-1.5 mb-4 text-sm text-ink-muted">{text.domainsLead}</p>
                <ul className="m-0 flex list-none flex-col gap-3.5 p-0">
                  {domains.map((domain, i) => (
                    <DomainCard key={domain.name} domain={domain} index={i} pages={known} />
                  ))}
                </ul>
              </section>
            )}
          </div>
        );
      }}
    </Loaded>
  );
}
